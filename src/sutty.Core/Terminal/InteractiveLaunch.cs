using sutty.Core.Sessions;

namespace sutty.Core.Terminal;

public enum InteractiveLaunchResult
{
    Ready,
    Cancelled,
    ConnectionFailed,
    TerminalFailed,
}

/// <summary>
/// First interactive shell only. SFTP can still be negotiating when the shell exits.
/// Capture the first outcome synchronously, before dispatching any UI cleanup.
/// </summary>
public sealed class InteractiveLaunch
{
    private readonly TaskCompletionSource<InteractiveLaunchResult> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _connected =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object _gate = new();
    private bool _rendererReady;
    private bool _terminalOpen;

    public Task<InteractiveLaunchResult> Completion => _result.Task;

    public void ObserveSession(SessionState state)
    {
        if (state == SessionState.Connected)
        {
            lock (_gate)
            {
                _connected.TrySetResult();
                CheckReady();
            }
        }
        if (state is SessionState.Disconnected or SessionState.Failed)
            _result.TrySetResult(_connected.Task.IsCompleted
                ? InteractiveLaunchResult.TerminalFailed : InteractiveLaunchResult.ConnectionFailed);
    }

    public void RendererReady()
    {
        lock (_gate)
        {
            _rendererReady = true;
            CheckReady();
        }
    }

    public void ObserveTerminal(TerminalState state)
    {
        if (state == TerminalState.Failed) FailTerminal();
        if (state != TerminalState.Open) return;
        lock (_gate)
        {
            _terminalOpen = true;
            CheckReady();
        }
    }

    private void CheckReady()
    {
        if (_rendererReady && _terminalOpen && _connected.Task.IsCompleted)
            _result.TrySetResult(InteractiveLaunchResult.Ready);
    }

    public void FailConnection() => _result.TrySetResult(InteractiveLaunchResult.ConnectionFailed);
    public void FailTerminal() => _result.TrySetResult(InteractiveLaunchResult.TerminalFailed);
    public void Cancel() => _result.TrySetResult(InteractiveLaunchResult.Cancelled);

    public async Task<InteractiveLaunchResult> WaitAsync(TimeSpan terminalTimeout)
    {
        // Do not charge time spent reviewing a host key or entering an OTP to the PTY.
        await Task.WhenAny(_connected.Task, Completion).ConfigureAwait(false);
        try { return await Completion.WaitAsync(terminalTimeout).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            FailTerminal();
            return await Completion.ConfigureAwait(false);
        }
    }
}
