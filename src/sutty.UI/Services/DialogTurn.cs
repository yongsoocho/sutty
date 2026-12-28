using System;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Services;

/// <summary>
/// WinUI shows one dialog at a time and throws for a second one. A dialog the user asks for opens
/// at once. What a connection has to report or ask can come up at any moment, so it waits for its
/// turn here, and gives it up when its tab or window is gone. UI thread only.
/// </summary>
internal sealed class DialogTurn
{
    private Task _open = Task.CompletedTask;

    /// <summary>Notes a dialog that is on screen until its task ends.</summary>
    public Task<T> Track<T>(Task<T> shown)
    {
        if (_open.IsCompleted) _open = shown;
        return shown;
    }

    /// <summary>
    /// Waits until no dialog is open. False when the wait was cancelled or, asked right before
    /// the dialog would open, it is not wanted any more.
    /// </summary>
    public async Task<bool> WaitAsync(Func<bool> stillWanted, CancellationToken ct)
    {
        try
        {
            while (!_open.IsCompleted) await Task.WhenAny(_open).WaitAsync(ct);
        }
        catch (OperationCanceledException) { return false; }
        return !ct.IsCancellationRequested && stillWanted();
    }

    /// <summary>
    /// Shows a dialog in its turn and takes it off the screen when its tab or window goes away
    /// while it is open. False then and when it never opened: an answer that came at the same
    /// moment is for a connection that is gone. <paramref name="hide"/> can be called from any
    /// thread and also after the dialog has closed.
    /// </summary>
    public async Task<(bool Answered, T? Result)> ShowAsync<T>(
        Func<Task<T>> show, Action hide, Func<bool> stillWanted, CancellationToken ct)
    {
        if (!await WaitAsync(stillWanted, ct)) return default;
        var shown = show();
        using var closing = ct.Register(hide);
        var result = await shown;
        return ct.IsCancellationRequested ? default : (true, result);
    }
}
