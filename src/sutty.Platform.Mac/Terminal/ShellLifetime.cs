namespace sutty.Platform.Mac.Terminal;

/// <summary>
/// Opens, restarts and closes the one shell of a window, one step at a time. A second restart
/// during a restart joins it, so no shell is replaced without being closed. After
/// <see cref="CloseAsync"/> nothing opens again. Use it on one thread, such as the UI thread.
/// </summary>
/// <param name="open">Opens a shell.</param>
/// <param name="close">Ends the open shell, if there is one, and completes when it is gone.</param>
public sealed class ShellLifetime(Action open, Func<Task> close)
{
    private Task? _restart;
    private Task? _close;

    public Task RestartAsync()
    {
        if (_close is not null)
            return _close;
        if (_restart is not { IsCompleted: false })
            _restart = RestartCoreAsync();
        return _restart;
    }

    public Task CloseAsync() => _close ??= CloseCoreAsync();

    private async Task RestartCoreAsync()
    {
        await close();
        if (_close is null)
            open();
    }

    private async Task CloseCoreAsync()
    {
        try
        {
            if (_restart is { } restart)
                await restart;
        }
        catch (Exception)
        {
            // Whoever asked for the restart gets its error. The window still has to close.
        }
        await close();
    }
}
