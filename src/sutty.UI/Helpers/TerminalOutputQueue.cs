using System;
using System.Collections.Generic;
using System.Threading;

namespace sutty.UI.Helpers;

/// <summary>
/// Output on its way from one shell to its terminal page, which confirms every write. While the page
/// is behind, the reader waits in <see cref="WaitForRoom"/>, so the program on the other side slows
/// down as it does in any terminal. Output is dropped only when no page confirms anything.
/// </summary>
internal sealed class TerminalOutputQueue(TimeSpan? stallLimit = null)
{
    /// <summary>Unconfirmed bytes above which the reader waits.</summary>
    internal const int WaitAbove = 1024 * 1024;
    /// <summary>The most that is kept for a page that is not ready yet or does not answer.</summary>
    internal const int MaxBytes = 4 * 1024 * 1024;
    /// <summary>Small reads are joined up to this size: the page confirms one write at a time.</summary>
    internal const int MaxWriteBytes = 256 * 1024;

    private readonly TimeSpan _stallLimit = stallLimit ?? TimeSpan.FromSeconds(5);
    private readonly object _gate = new();
    private readonly Queue<byte[]> _pending = new();
    private int _pendingBytes;
    private int _inFlightBytes;
    private long _droppedBytes;
    private long _confirmed;
    private bool _answering;
    private bool _closed;

    /// <summary>The page is loaded and confirms what it gets from now on.</summary>
    public void PageReady()
    {
        lock (_gate) _answering = true;
    }

    /// <summary>
    /// For the thread that reads the shell, before it hands over more. Never for the UI thread, which
    /// moves the output on, and never under a lock that typing, resizing or closing needs.
    /// </summary>
    public void WaitForRoom()
    {
        lock (_gate)
        {
            while (_answering && !_closed && _pendingBytes + _inFlightBytes > WaitAbove)
            {
                var confirmed = _confirmed;
                if (Monitor.Wait(_gate, _stallLimit) || confirmed != _confirmed) continue;
                // A page that hangs must not hold the connection. MaxBytes applies until it answers.
                _answering = false;
            }
        }
    }

    public void Add(byte[] data)
    {
        lock (_gate)
        {
            if (_closed || data.Length == 0) return;
            if (_pendingBytes + _inFlightBytes + data.Length > MaxBytes)
            {
                // Cutting a VT stream anywhere can split UTF-8 or an escape sequence. Drop all of it;
                // the page is reset before it gets the rest.
                _droppedBytes += _pendingBytes;
                _pending.Clear();
                _pendingBytes = 0;
            }
            _pending.Enqueue(data);
            _pendingBytes += data.Length;
        }
    }

    /// <summary>
    /// The next write for the page, or null when there is nothing. Call it only after the last write
    /// was confirmed. A count in <paramref name="dropped"/> means the page has to be reset first.
    /// </summary>
    public byte[]? Take(out long dropped)
    {
        lock (_gate)
        {
            dropped = _droppedBytes;
            _droppedBytes = 0;
            if (!_pending.TryDequeue(out var data)) return null;
            var length = data.Length;
            List<byte[]>? more = null;
            while (_pending.TryPeek(out var next) && length + next.Length <= MaxWriteBytes)
            {
                (more ??= []).Add(_pending.Dequeue());
                length += next.Length;
            }
            _pendingBytes -= length;
            _inFlightBytes = length;
            if (more is null) return data;

            var joined = new byte[length];
            data.CopyTo(joined, 0);
            var offset = data.Length;
            foreach (var part in more)
            {
                part.CopyTo(joined, offset);
                offset += part.Length;
            }
            return joined;
        }
    }

    /// <summary>The page has drawn the last write.</summary>
    public void Confirm()
    {
        lock (_gate)
        {
            _inFlightBytes = 0;
            _confirmed++;
            _answering = true;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Forgets output that no longer belongs on the screen, as when a new shell starts.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _pending.Clear();
            _pendingBytes = 0;
            _droppedBytes = 0;
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Nothing is shown any more. Lets a waiting reader go at once.</summary>
    public void Close()
    {
        lock (_gate) _closed = true;
        Clear();
    }
}
