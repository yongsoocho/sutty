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
}
