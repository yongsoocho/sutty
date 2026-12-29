using System.Buffers;
using System.Net;
using System.Net.Sockets;

namespace sutty.Core.Terminal;

/// <summary>
/// Plaintext Telnet terminal over one TCP connection to one endpoint. It creates no
/// SSH session, sends nothing the user did not type apart from option replies, and
/// never reconnects. Received and sent bytes are not logged or kept.
/// </summary>
public sealed class TelnetTerminal : IInteractiveTerminal, IAsyncDisposable
{
    public const int DefaultPort = 23;

    private static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly Func<CancellationToken, ValueTask<Stream>> _connect;
    private readonly TimeSpan _connectTimeout;
    private Connection? _connection;

    public TelnetTerminal(string host, int port = DefaultPort, TimeSpan? connectTimeout = null)
        : this(ConnectTcp(ValidateHost(host), ValidatePort(port)), connectTimeout)
    {
        Host = ValidateHost(host);
        Port = port;
    }

    /// <summary>Uses a caller-supplied byte stream. The terminal owns and disposes it.</summary>
    public TelnetTerminal(Func<CancellationToken, ValueTask<Stream>> connect, TimeSpan? connectTimeout = null)
    {
        _connect = connect ?? throw new ArgumentNullException(nameof(connect));
        _connectTimeout = connectTimeout ?? DefaultConnectTimeout;
        if (_connectTimeout <= TimeSpan.Zero || _connectTimeout > TimeSpan.FromMinutes(2))
            throw new ArgumentOutOfRangeException(nameof(connectTimeout));
    }

    public string Host { get; } = "";
    public int Port { get; }
    public TerminalState TerminalState { get; private set; } = TerminalState.Closed;
    public string? LastTerminalError { get; private set; }
    public bool SupportsTerminalResize => true;

    public event EventHandler<TerminalState>? TerminalStateChanged;
    public event EventHandler<TerminalDataReceivedEventArgs>? TerminalDataReceived;

    public async Task OpenTerminalAsync(TerminalSize size, CancellationToken ct = default)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            if (_connection is not null && TerminalState == TerminalState.Open) return;
            await CloseCoreAsync();
            LastTerminalError = null;
            SetState(TerminalState.Opening);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(_connectTimeout);
            Stream stream;
            try
            {
                // Bound the wait even if the connector ignores cancellation, and
                // close a stream that arrives after the attempt was abandoned.
                var pending = _connect(timeout.Token).AsTask();
                try { stream = await pending.WaitAsync(timeout.Token); }
                catch (OperationCanceledException)
                {
                    _ = pending.ContinueWith(static task => task.Result.Dispose(),
                        CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                    _ = pending.ContinueWith(static task => _ = task.Exception,
                        CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
                    throw;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                SetState(TerminalState.Closed);
                throw;
            }
            catch (OperationCanceledException)
            {
                Fail("Telnet connection timed out.");
                return;
            }
            catch (Exception error) when (error is SocketException or IOException or
                UnauthorizedAccessException or ObjectDisposedException)
            {
                // A fixed message. Resolver and socket text can name other endpoints.
                Fail("Telnet connection failed.");
                return;
            }

            var connection = new Connection(stream);
            connection.Protocol.SetWindowSize(size, connection.Pending);
            Volatile.Write(ref _connection, connection);
            SetState(TerminalState.Open);
            // Start reading only after Open is published, so the remote side's first
            // bytes are never raised before subscribers see the terminal open.
            connection.Reader = Task.Run(() => ReadAsync(connection));
        }
        finally { _lifecycleGate.Release(); }
    }

    public async Task SendTerminalInputAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (data.IsEmpty) return;
        var connection = Volatile.Read(ref _connection);
        if (connection is null || TerminalState != TerminalState.Open)
            throw new InvalidOperationException("Telnet terminal is not open.");

        var wire = new ArrayBufferWriter<byte>(data.Length + 8);
        TelnetProtocol.EncodeInput(data.Span, wire);
        await WriteAsync(connection, wire.WrittenMemory, ct);
    }

    public async Task<bool> ResizeTerminalAsync(TerminalSize size, CancellationToken ct = default)
    {
        var connection = Volatile.Read(ref _connection);
        if (connection is null || TerminalState != TerminalState.Open) return false;

        var wire = new ArrayBufferWriter<byte>(16);
        // The protocol state belongs to the reader. Take the same lock it uses.
        lock (connection.Protocol) connection.Protocol.SetWindowSize(size, wire);
        if (wire.WrittenCount != 0) await WriteAsync(connection, wire.WrittenMemory, ct);
        return true;
    }

    public async Task CloseTerminalAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            await CloseCoreAsync();
            if (TerminalState != TerminalState.Failed) SetState(TerminalState.Closed);
        }
        finally { _lifecycleGate.Release(); }
    }

    public async ValueTask DisposeAsync() => await CloseTerminalAsync();

    private async Task WriteAsync(Connection connection, ReadOnlyMemory<byte> wire, CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct);
        try
        {
            if (!ReferenceEquals(connection, Volatile.Read(ref _connection)))
                throw new InvalidOperationException("Telnet terminal is not open.");
            await connection.Stream.WriteAsync(wire, ct);
            await connection.Stream.FlushAsync(ct);
        }
        catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException)
        {
            throw new InvalidOperationException("Telnet terminal is not open.");
        }
        finally { _writeGate.Release(); }
    }

    private async Task ReadAsync(Connection connection)
    {
        var buffer = new byte[8192];
        var data = new ArrayBufferWriter<byte>(buffer.Length);
        var lost = false;
        try
        {
            while (true)
            {
                int count = await connection.Stream.ReadAsync(buffer, connection.Closing.Token);
                if (count == 0) break;
                data.ResetWrittenCount();
                connection.Pending.ResetWrittenCount();
                lock (connection.Protocol)
                    connection.Protocol.Receive(buffer.AsSpan(0, count), data, connection.Pending);
                if (connection.Pending.WrittenCount != 0)
                    await WriteAsync(connection, connection.Pending.WrittenMemory, connection.Closing.Token);
                if (data.WrittenCount != 0 && ReferenceEquals(connection, Volatile.Read(ref _connection)))
                    TerminalDataReceived?.Invoke(this, new TerminalDataReceivedEventArgs(data.WrittenSpan.ToArray()));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or SocketException or
            ObjectDisposedException or InvalidOperationException)
        {
            lost = !connection.Closing.IsCancellationRequested;
        }

        // The remote side ended the session. Publish the end state under the same
        // gate that publishes a new connection, and only while this connection is
        // still the current one. A close or reopen cancels Closing first, so this
        // wait never holds up the caller that is waiting for the reader.
        try
        {
            await _lifecycleGate.WaitAsync(connection.Closing.Token);
            try
            {
                if (ReferenceEquals(connection, Volatile.Read(ref _connection)))
                {
                    Volatile.Write(ref _connection, null);
                    if (lost) Fail("Telnet connection was lost.");
                    else SetState(TerminalState.Closed);
                }
            }
            finally { _lifecycleGate.Release(); }
        }
        catch (Exception error) when (error is OperationCanceledException or ObjectDisposedException) { }
        finally
        {
            // Release this generation's resources last. However long the stream takes
            // to close, a newer connection's state is no longer reachable from here.
            await connection.DisposeAsync();
        }
    }

    private async Task CloseCoreAsync()
    {
        var connection = Volatile.Read(ref _connection);
        if (connection is null) return;
        Volatile.Write(ref _connection, null);
        connection.Cancel();
        // The reader releases the stream and the token source when it ends. Bounded:
        // a stream that ignores cancellation or closes slowly must not block the tab
        // closing, so after the wait the stream is closed from here instead.
        if (connection.Reader is { } reader)
            await Task.WhenAny(reader, Task.Delay(TimeSpan.FromSeconds(2)));
        _ = connection.DisposeAsync().AsTask();
    }

    private void Fail(string message)
    {
        LastTerminalError = message;
        SetState(TerminalState.Failed);
    }

    private void SetState(TerminalState state)
    {
        if (TerminalState == state) return;
        TerminalState = state;
        TerminalStateChanged?.Invoke(this, state);
    }

    private static Func<CancellationToken, ValueTask<Stream>> ConnectTcp(string host, int port) => async ct =>
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            // Telnet has no keepalive of its own. Without one a firewall forgets an idle connection, and
            // a peer that vanished is noticed only at the next key. 30 seconds, as for SSH.
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 30);
            client.Client.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
            await client.ConnectAsync(host, port, ct);
            return client.GetStream();
        }
        catch
        {
            client.Dispose();
            throw;
        }
    };

    private static int ValidatePort(int port) => port is > 0 and <= 65535
        ? port : throw new ArgumentOutOfRangeException(nameof(port));

    // DNS name, IPv4 or IPv6 literal, optionally bracketed. No credentials, paths,
    // zone identifiers or shortened numeric forms that resolve to another address.
    private static string ValidateHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (host.StartsWith('[') && host.EndsWith(']') && host.Contains(':')) host = host[1..^1];
        if (host.Length is < 1 or > 253 || host.StartsWith('-') ||
            host.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '[' or ']' or '%' or '/' or '@') ||
            Uri.CheckHostName(host) == UriHostNameType.Unknown ||
            (IPAddress.TryParse(host, out var ip) && !host.Contains(':') && host != ip.ToString()))
            throw new ArgumentException("Unsupported Telnet host.", nameof(host));
        return host;
    }

    private sealed class Connection(Stream stream)
    {
        private int _disposed;

        public Stream Stream { get; } = stream;
        public TelnetProtocol Protocol { get; } = new();
        public ArrayBufferWriter<byte> Pending { get; } = new(64);
        public CancellationTokenSource Closing { get; } = new();
        public Task? Reader { get; set; }

        public void Cancel()
        {
            try { Closing.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { await Stream.DisposeAsync(); }
            catch (Exception error) when (error is IOException or SocketException or ObjectDisposedException) { }
            finally { Closing.Dispose(); }
        }
    }
}
