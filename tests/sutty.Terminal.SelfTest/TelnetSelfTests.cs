using sutty.Core.Terminal;
using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;

/// <summary>
/// Synthetic data only: byte sequences built from the public Telnet RFCs and a
/// loopback listener on an ephemeral port. No real host, command or credential.
/// </summary>
internal static class TelnetSelfTests
{
    private const byte Iac = 255, Dont = 254, Do = 253, Wont = 252, Will = 251, Sb = 250, Se = 240;
    private const byte Echo = 1, Sga = 3, TerminalType = 24, Naws = 31;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    public static async Task RunAsync()
    {
        Console.WriteLine("Verifying Telnet framing and transport...");
        VerifyProtocol();
        VerifyColorSequencesPassThrough();
        await VerifyBannerNegotiationAndInputAsync();
        await VerifySilentServerAndRemoteCloseAsync();
        await VerifyFailuresAsync();
        await VerifyIndependentTerminalsAsync();
        await VerifyReconnectDuringSlowCloseAsync();
        Console.WriteLine("Telnet framing and transport self-tests passed.");
    }

    private static void VerifyProtocol()
    {
        // One exchange covering every supported rule, decoded whole and one byte at a time.
        byte[] wire =
        [
            Iac, Will, Echo, Iac, Will, Sga, Iac, Do, TerminalType, Iac, Do, Naws,
            (byte)'l', (byte)'o', Iac, 241, (byte)'g', Iac, 249,
            Iac, Sb, TerminalType, 1, Iac, Se,
            13, 0, (byte)'a', 13, 10, Iac, Iac,
            Iac, Will, Echo, Iac, Do, Naws,
            Iac, Will, 200, Iac, Do, 201, Iac, Do, Echo, Iac, Wont, 202, Iac, Dont, 203,
            Iac, Sb, Naws, 1, 2, 3, Iac, Se, Iac, Sb, 99, Iac, Iac, 7, Iac, Se,
            (byte)'z',
        ];
        byte[] expectedData = [(byte)'l', (byte)'o', (byte)'g', 13, (byte)'a', 13, 10, 255, (byte)'z'];
        byte[] expectedReplies =
        [
            Iac, Do, Echo, Iac, Do, Sga, Iac, Will, TerminalType,
            Iac, Will, Naws, Iac, Sb, Naws, 0, 120, 0, 40, Iac, Se,
            Iac, Sb, TerminalType, 0, .. Encoding.ASCII.GetBytes("XTERM-256COLOR"), Iac, Se,
            Iac, Dont, 200, Iac, Wont, 201, Iac, Wont, Echo,
        ];
        foreach (var chunk in new[] { wire.Length, 1, 2, 3, 7 })
        {
            var protocol = new TelnetProtocol();
            var data = new ArrayBufferWriter<byte>();
            var replies = new ArrayBufferWriter<byte>();
            protocol.SetWindowSize(new TerminalSize(120, 40), replies);
            Check(replies.WrittenCount == 0, "no size report before the remote side asks");
            for (int i = 0; i < wire.Length; i += chunk)
                protocol.Receive(wire.AsSpan(i, Math.Min(chunk, wire.Length - i)), data, replies);
            Check(data.WrittenSpan.SequenceEqual(expectedData), $"terminal data with {chunk}-byte reads");
            Check(replies.WrittenSpan.SequenceEqual(expectedReplies),
                $"each option answered once with {chunk}-byte reads");
            Check(protocol.RemoteEcho && protocol.ReportsWindowSize, "agreed options are tracked");
        }

        var sized = new TelnetProtocol();
        var output = new ArrayBufferWriter<byte>();
        sized.Receive([Iac, Sb, TerminalType, 1, Iac, Se], output, output);
        Check(output.WrittenCount == 0, "terminal type is not disclosed before it is agreed");
        sized.Receive([Iac, Do, Naws], output, output);
        output.ResetWrittenCount();
        Check(!sized.SetWindowSize(new TerminalSize(80, 24), output) && output.WrittenCount == 0,
            "unchanged size sends nothing");
        Check(sized.SetWindowSize(new TerminalSize(255, 24), output) &&
            output.WrittenSpan.SequenceEqual((byte[])[Iac, Sb, Naws, 0, 255, 255, 0, 24, Iac, Se]),
            "size report doubles a 255 byte");
        output.ResetWrittenCount();
        sized.Receive([Iac, Dont, Naws, Iac, Dont, Naws, Iac, Wont, Echo], output, output);
        Check(output.WrittenSpan.SequenceEqual((byte[])[Iac, Wont, Naws]) &&
            !sized.SetWindowSize(new TerminalSize(100, 30), output),
            "withdrawn option is acknowledged once and stops reports");

        // A block far beyond the limit is dropped without an answer and without losing later data.
        var bounded = new TelnetProtocol();
        output.ResetWrittenCount();
        bounded.Receive([Iac, Do, TerminalType], output, output);
        output.ResetWrittenCount();
        var oversized = new byte[100_000];
        Array.Fill(oversized, (byte)1);
        bounded.Receive([Iac, Sb, TerminalType], output, output);
        bounded.Receive(oversized, output, output);
        bounded.Receive([Iac, Se, (byte)'k', Iac, Sb, TerminalType, 1, Iac, Do, Echo, (byte)'!'], output, output);
        Check(output.WrittenSpan.SequenceEqual((byte[])[(byte)'k', Iac, Wont, Echo, (byte)'!']),
            "oversized and unterminated subnegotiations are discarded");

        var input = new ArrayBufferWriter<byte>();
        TelnetProtocol.EncodeInput([(byte)'a', 13, (byte)'b', 13, 10, 255, 13], input);
        Check(input.WrittenSpan.SequenceEqual((byte[])[(byte)'a', 13, 0, (byte)'b', 13, 10, 255, 255, 13, 0]),
            "input follows NVT carriage return and IAC rules");

        foreach (var name in new[] { "", "x term", "xÿterm", new string('x', 41) })
            Check(Throws<ArgumentException>(() => new TelnetProtocol(name)), "terminal type name is restricted");
        foreach (var host in new[] { "", "user@host", "host/path", "host name", "127.1", "[host]", "-host",
                     "fe80::1%eth0", "host\r\n" })
            Check(Throws<ArgumentException>(() => new TelnetTerminal(host)), "ambiguous host is rejected");
        foreach (var port in new[] { 0, -1, 65536 })
            Check(Throws<ArgumentOutOfRangeException>(() => new TelnetTerminal("localhost", port)),
                "port outside 1-65535 is rejected");
        Check(new TelnetTerminal("[::1]", 2323) is { Host: "::1", Port: 2323 } &&
            new TelnetTerminal("device.example").Port == 23, "bracketed IPv6 and default port");
    }

    private static async Task VerifyBannerNegotiationAndInputAsync()
    {
        using var listener = Listen();
        await using var terminal = new TelnetTerminal("127.0.0.1", Port(listener));
        var received = new List<byte>();
        var states = new List<TerminalState>();
        var banner = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.TerminalStateChanged += (_, state) => { lock (states) states.Add(state); };
        terminal.TerminalDataReceived += (_, e) =>
        {
            lock (received)
            {
                // The first remote bytes must not arrive before the terminal reports Open.
                lock (states) Check(states.Contains(TerminalState.Open), "data follows the Open state");
                received.AddRange(e.Data.Span);
                if (received.Count >= 7) banner.TrySetResult();
            }
        };

        // The remote side speaks first, before the client has sent anything.
        var accept = listener.AcceptTcpClientAsync();
        await terminal.OpenTerminalAsync(new TerminalSize(132, 43));
        using var server = await accept.WaitAsync(Wait);
        var stream = server.GetStream();
        await stream.WriteAsync((byte[])[Iac, Will, Echo, Iac, Do, Naws, .. "login: "u8]);
        await banner.Task.WaitAsync(Wait);
        lock (received) Check(Encoding.ASCII.GetString(received.ToArray()) == "login: ", "first output is complete");
        Check(await ReadAsync(stream, 15) is var reply && reply.AsSpan().SequenceEqual(
            (byte[])[Iac, Do, Echo, Iac, Will, Naws, Iac, Sb, Naws, 0, 132, 0, 43, Iac, Se]),
            "negotiation replies carry the opening size");

        await terminal.SendTerminalInputAsync("a\r"u8.ToArray());
        Check((await ReadAsync(stream, 3)).AsSpan().SequenceEqual((byte[])[(byte)'a', 13, 0]),
            "first key arrives once");
        Check(await terminal.ResizeTerminalAsync(new TerminalSize(100, 30)) &&
            (await ReadAsync(stream, 9)).AsSpan().SequenceEqual((byte[])[Iac, Sb, Naws, 0, 100, 0, 30, Iac, Se]),
            "resize reaches the remote side");

        await terminal.CloseTerminalAsync();
        Check(await stream.ReadAsync(new byte[1]).AsTask().WaitAsync(Wait) == 0, "close ends the connection");
        Check(terminal.TerminalState == TerminalState.Closed && terminal.LastTerminalError == null,
            "local close is not a failure");
        Check(await ThrowsAsync<InvalidOperationException>(() => terminal.SendTerminalInputAsync(new byte[] { 1 })) &&
            !await terminal.ResizeTerminalAsync(new TerminalSize(90, 30)), "closed terminal accepts no input");
    }

    private static async Task VerifySilentServerAndRemoteCloseAsync()
    {
        using var listener = Listen();
        await using var terminal = new TelnetTerminal("127.0.0.1", Port(listener));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        terminal.TerminalStateChanged += (_, state) => { if (state == TerminalState.Closed) closed.TrySetResult(); };
        var accept = listener.AcceptTcpClientAsync();
        await terminal.OpenTerminalAsync(new TerminalSize(80, 24));
        using (var server = await accept.WaitAsync(Wait))
        {
            // Nothing is requested, so the client must stay silent: no option
            // requests, no newline and no login text.
            var unsolicited = server.GetStream().ReadAsync(new byte[1]).AsTask();
            Check(await Task.WhenAny(unsolicited, Task.Delay(300)) != unsolicited, "client sends nothing unasked");
            Check(await terminal.ResizeTerminalAsync(new TerminalSize(90, 30)) &&
                await Task.WhenAny(unsolicited, Task.Delay(200)) != unsolicited,
                "size is not reported unless requested");
        }
        await closed.Task.WaitAsync(Wait);
        Check(terminal.LastTerminalError == null, "remote close is an ordinary end");
        // A second connection would complete this accept.
        var second = listener.AcceptTcpClientAsync();
        Check(await Task.WhenAny(second, Task.Delay(400)) != second, "ended session is not reconnected");
        listener.Stop();
        _ = second.ContinueWith(static task => _ = task.Exception, TaskScheduler.Default);
    }

    private static async Task VerifyFailuresAsync()
    {
        int unused;
        using (var probe = Listen()) unused = Port(probe);
        await using (var refused = new TelnetTerminal("127.0.0.1", unused))
        {
            await refused.OpenTerminalAsync(new TerminalSize(80, 24));
            Check(refused.TerminalState == TerminalState.Failed &&
                refused.LastTerminalError == "Telnet connection failed.", "refused connection fails with a fixed message");
        }

        var never = new TaskCompletionSource<Stream>();
        await using (var slow = new TelnetTerminal(_ => new ValueTask<Stream>(never.Task), TimeSpan.FromMilliseconds(200)))
        {
            await slow.OpenTerminalAsync(new TerminalSize(80, 24)).WaitAsync(Wait);
            Check(slow.TerminalState == TerminalState.Failed &&
                slow.LastTerminalError == "Telnet connection timed out.", "connection wait is bounded");
        }
        var late = new MemoryStream();
        never.SetResult(late);
        await Task.Delay(100);
        Check(!late.CanRead, "a stream arriving after the timeout is closed");

        await using (var cancelled = new TelnetTerminal(
            _ => new ValueTask<Stream>(new TaskCompletionSource<Stream>().Task)))
        {
            using var cancel = new CancellationTokenSource(100);
            Check(await ThrowsAsync<OperationCanceledException>(
                () => cancelled.OpenTerminalAsync(new TerminalSize(80, 24), cancel.Token)) &&
                cancelled.TerminalState == TerminalState.Closed && cancelled.LastTerminalError == null,
                "cancelled connection closes without an error");
        }

        await using var lost = new TelnetTerminal(_ => new ValueTask<Stream>(new FailingStream()));
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lost.TerminalStateChanged += (_, state) => { if (state == TerminalState.Failed) failed.TrySetResult(); };
        await lost.OpenTerminalAsync(new TerminalSize(80, 24));
        await failed.Task.WaitAsync(Wait);
        Check(lost.LastTerminalError == "Telnet connection was lost.", "read error text is not surfaced");
    }

    private static async Task VerifyIndependentTerminalsAsync()
    {
        using var listener = Listen();
        await using var first = new TelnetTerminal("127.0.0.1", Port(listener));
        await using var second = new TelnetTerminal("127.0.0.1", Port(listener));
        var accept = listener.AcceptTcpClientAsync();
        await first.OpenTerminalAsync(new TerminalSize(80, 24));
        using var firstServer = await accept.WaitAsync(Wait);
        accept = listener.AcceptTcpClientAsync();
        await second.OpenTerminalAsync(new TerminalSize(80, 24));
        using var secondServer = await accept.WaitAsync(Wait);

        await first.CloseTerminalAsync();
        await second.SendTerminalInputAsync("ok"u8.ToArray());
        Check(Encoding.ASCII.GetString(await ReadAsync(secondServer.GetStream(), 2)) == "ok" &&
            second.TerminalState == TerminalState.Open, "closing one terminal leaves the other running");
    }

    // The previous connection's stream is still closing while a new one opens.
    // Nothing the old generation does afterwards may change the new session.
    private static async Task VerifyReconnectDuringSlowCloseAsync()
    {
        foreach (var lost in new[] { false, true })
        {
            var old = new ScriptedStream();
            var current = new ScriptedStream();
            var streams = new Queue<Stream>([old, current]);
            await using var terminal = new TelnetTerminal(_ => new ValueTask<Stream>(streams.Dequeue()));
            var states = new List<TerminalState>();
            var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            terminal.TerminalStateChanged += (_, state) =>
            {
                lock (states) states.Add(state);
                if (state is TerminalState.Closed or TerminalState.Failed) ended.TrySetResult();
            };

            await terminal.OpenTerminalAsync(new TerminalSize(80, 24));
            old.HoldDispose();
            if (lost) old.FailRead(); else old.EndRead();
            await ended.Task.WaitAsync(Wait);
            await old.DisposeStarted.WaitAsync(Wait);

            await terminal.OpenTerminalAsync(new TerminalSize(80, 24)).WaitAsync(Wait);
            Check(terminal.TerminalState == TerminalState.Open, "reopen does not wait for the old stream");
            old.ReleaseDispose();
            await old.Disposed.WaitAsync(Wait);
            await Task.Delay(150);

            Check(terminal.TerminalState == TerminalState.Open && terminal.LastTerminalError == null,
                "old generation cannot end the new session");
            await terminal.SendTerminalInputAsync("ok"u8.ToArray());
            Check(current.Written.SequenceEqual("ok"u8.ToArray()) && old.Written.Length == 0,
                "input reaches only the new connection");
            lock (states)
                Check(states.SequenceEqual((TerminalState[])[TerminalState.Opening, TerminalState.Open,
                    lost ? TerminalState.Failed : TerminalState.Closed, TerminalState.Opening, TerminalState.Open]),
                    "each generation reports its own states in order");

            await terminal.CloseTerminalAsync();
            await current.Disposed.WaitAsync(Wait);
            Check(terminal.TerminalState == TerminalState.Closed, "new session closes normally");
        }

        // A local close must not wait indefinitely for a stream that closes slowly.
        var slow = new ScriptedStream();
        await using var closing = new TelnetTerminal(_ => new ValueTask<Stream>(slow));
        await closing.OpenTerminalAsync(new TerminalSize(80, 24));
        slow.HoldDispose();
        await closing.CloseTerminalAsync().WaitAsync(Wait);
        Check(closing.TerminalState == TerminalState.Closed, "close is bounded while the stream is closing");
        slow.ReleaseDispose();
        await slow.Disposed.WaitAsync(Wait);
    }

    private static TcpListener Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private static int Port(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    private static async Task<byte[]> ReadAsync(Stream stream, int count)
    {
        var buffer = new byte[count];
        using var timeout = new CancellationTokenSource(Wait);
        await stream.ReadExactlyAsync(buffer, timeout.Token);
        return buffer;
    }

    private static bool Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return true; }
        return false;
    }

    private static async Task<bool> ThrowsAsync<T>(Func<Task> action) where T : Exception
    {
        try { await action(); }
        catch (T) { return true; }
        return false;
    }

    private static void VerifyColorSequencesPassThrough()
    {
        // SGR colours are ordinary terminal data to Telnet. They must reach the renderer
        // byte for byte, whatever the TCP read boundary and with commands in between.
        var colors = Encoding.ASCII.GetBytes(
            "\u001b[92;44m16 colors\u001b[0m plain\r\n" +
            "\u001b[38;5;208;48;5;17m256 colors\u001b[0m plain\r\n" +
            "\u001b[38;2;12;200;156;48;2;42;32;66mRGB\u001b[39m fg reset\u001b[49m plain\r\n" +
            "no color codes\r\n$ ");
        var wire = new List<byte>();
        for (int i = 0; i < colors.Length; i++)
        {
            // A NOP or GA command after every byte also lands inside each escape sequence.
            wire.Add(colors[i]);
            wire.AddRange((byte[])[Iac, (byte)(i % 2 == 0 ? 241 : 249)]);
        }

        foreach (var chunk in new[] { wire.Count, 1, 2, 3, 5, 7 })
        {
            var protocol = new TelnetProtocol();
            var data = new ArrayBufferWriter<byte>();
            var replies = new ArrayBufferWriter<byte>();
            var bytes = wire.ToArray();
            for (int i = 0; i < bytes.Length; i += chunk)
                protocol.Receive(bytes.AsSpan(i, Math.Min(chunk, bytes.Length - i)), data, replies);
            Check(data.WrittenSpan.SequenceEqual(colors), $"colour sequences unchanged with {chunk}-byte reads");
            Check(replies.WrittenCount == 0, $"colour output needs no reply with {chunk}-byte reads");
        }
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("Telnet self-test failed: " + description);
    }

    /// <summary>In-memory stream whose read result and close timing are driven by the test.</summary>
    private sealed class ScriptedStream : Stream
    {
        private readonly TaskCompletionSource<int> _read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _disposeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly MemoryStream _written = new();
        private TaskCompletionSource? _hold;

        public Task DisposeStarted => _disposeStarted.Task;
        public Task Disposed => _disposed.Task;
        public byte[] Written { get { lock (_written) return _written.ToArray(); } }

        public void EndRead() => _read.TrySetResult(0);
        public void FailRead() => _read.TrySetException(new IOException("synthetic read failure"));
        public void HoldDispose() => _hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void ReleaseDispose() => _hold?.TrySetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            await _read.Task.WaitAsync(ct);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            lock (_written) _written.Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override async ValueTask DisposeAsync()
        {
            _disposeStarted.TrySetResult();
            if (_hold is { } hold) await hold.Task;
            _disposed.TrySetResult();
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FailingStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            ValueTask.FromException<int>(new IOException("synthetic read failure"));
    }
}
