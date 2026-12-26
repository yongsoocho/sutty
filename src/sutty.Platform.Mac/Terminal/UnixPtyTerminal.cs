using sutty.Core.Terminal;

namespace sutty.Platform.Mac.Terminal;

/// <summary>
/// A local zsh or bash behind the same terminal contract as SSH, Telnet and, on Windows, ConPTY.
/// </summary>
public sealed class UnixPtyTerminal : IInteractiveTerminal
{
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly MacShell _shell;
    private PtyProcess? _process;

    public UnixPtyTerminal(MacShell shell) =>
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));

    public TerminalState TerminalState { get; private set; } = TerminalState.Closed;
    public string? LastTerminalError { get; private set; }
    public bool SupportsTerminalResize => true;

    /// <summary>The running shell, or null. For diagnostics and tests.</summary>
    public int? ProcessId => Volatile.Read(ref _process)?.ProcessId;

    public event EventHandler<TerminalState>? TerminalStateChanged;

    /// <summary>
    /// Raised on the reader thread. The shell is not read while a handler runs, so a slow
    /// handler slows a noisy program down instead of growing a queue.
    /// </summary>
    public event EventHandler<TerminalDataReceivedEventArgs>? TerminalDataReceived;

    public async Task OpenTerminalAsync(TerminalSize size, CancellationToken ct = default)
    {
        await _lifecycleGate.WaitAsync(ct);
        try
        {
            if (_process is not null && TerminalState == TerminalState.Open)
                return;

            await CloseCoreAsync();
            LastTerminalError = null;
            SetState(TerminalState.Opening);
            try
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var process = await Task.Run(() => PtyProcess.Start(_shell, size.Clamp(), home), CancellationToken.None);
                process.DataReceived += data =>
                {
                    if (ReferenceEquals(Volatile.Read(ref _process), process))
                        TerminalDataReceived?.Invoke(this, new TerminalDataReceivedEventArgs(data));
                };
                process.Ended += error => _ = RetireAsync(process, error);
                Volatile.Write(ref _process, process);
                process.Start();
                if (ct.IsCancellationRequested)
                {
                    await CloseCoreAsync();
                    SetState(TerminalState.Closed);
                    ct.ThrowIfCancellationRequested();
                }
                SetState(TerminalState.Open);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                await CloseCoreAsync();
                LastTerminalError = error.Message;
                SetState(TerminalState.Failed);
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task SendTerminalInputAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        if (data.IsEmpty)
            return;

        var process = Volatile.Read(ref _process);
        if (process is null || TerminalState != TerminalState.Open)
            throw new InvalidOperationException("Local terminal is not open.");

        await _writeGate.WaitAsync(ct);
        try
        {
            // Input typed for one shell must never reach the shell that replaced it.
            if (!ReferenceEquals(process, Volatile.Read(ref _process)))
                throw new OperationCanceledException("Local terminal was replaced.", ct);
            await Task.Run(() => process.Write(data.Span, ct), ct);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public Task<bool> ResizeTerminalAsync(TerminalSize size, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var process = Volatile.Read(ref _process);
        if (process is null || TerminalState != TerminalState.Open)
            return Task.FromResult(false);
        try
        {
            process.Resize(size.Clamp());
            return Task.FromResult(true);
        }
        catch (ObjectDisposedException)
        {
            return Task.FromResult(false);
        }
    }

    public async Task CloseTerminalAsync()
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            await CloseCoreAsync();
            SetState(TerminalState.Closed);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task RetireAsync(PtyProcess process, Exception? error)
    {
        await _lifecycleGate.WaitAsync();
        try
        {
            if (!ReferenceEquals(process, Volatile.Read(ref _process)))
                return;

            await CloseCoreAsync();
            LastTerminalError = error?.Message;
            SetState(error is null ? TerminalState.Closed : TerminalState.Failed);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task CloseCoreAsync()
    {
        if (Interlocked.Exchange(ref _process, null) is { } process)
            await process.DisposeAsync();
    }

    private void SetState(TerminalState state)
    {
        if (TerminalState == state)
            return;
        TerminalState = state;
        TerminalStateChanged?.Invoke(this, state);
    }
}
