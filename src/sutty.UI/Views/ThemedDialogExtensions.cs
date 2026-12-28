using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Setting;
using sutty.UI.Helpers;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

internal static class ThemedDialogExtensions
{
    // The dialog on screen. WinUI shows one at a time and throws for a second one.
    private static Task _open = Task.CompletedTask;

    /// <summary>
    /// Shows a dialog in the selected theme, after the one that is open now. A failed connection or
    /// a server prompt can need a dialog at any moment, also while the user reads another.
    /// </summary>
    public static async Task<ContentDialogResult> ShowThemedAsync(
        this ContentDialog dialog, CancellationToken ct = default)
    {
        while (!_open.IsCompleted)
            await Task.WhenAny(_open).WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        return await dialog.ShowThemedNowAsync();
    }

    /// <summary>
    /// Shows a dialog in the selected theme, or throws while another one is open. For a question
    /// that must not come up later, when the user has moved on. A dialog lives in its own popup, outside the element whose
    /// RequestedTheme <see cref="ThemeManager"/> sets, so it would otherwise use the system's light or dark
    /// colors and accent.
    /// </summary>
    public static Task<ContentDialogResult> ShowThemedNowAsync(this ContentDialog dialog)
    {
        dialog.RequestedTheme = ThemeManager.IsDark(SettingsService.Current.Theme)
            ? ElementTheme.Dark : ElementTheme.Light;
        var shown = dialog.ShowAsync().AsTask();
        if (_open.IsCompleted) _open = shown;
        return shown;
    }
}
