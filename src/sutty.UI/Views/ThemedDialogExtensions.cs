using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Setting;
using sutty.UI.Helpers;
using sutty.UI.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

internal static class ThemedDialogExtensions
{
    private static readonly DialogTurn Turn = new();

    /// <summary>
    /// Shows a dialog in the selected theme. A dialog lives in its own popup, outside the element whose
    /// RequestedTheme <see cref="ThemeManager"/> sets, so it would otherwise use the system's light or dark
    /// colors and accent.
    /// </summary>
    public static Task<ContentDialogResult> ShowThemedAsync(this ContentDialog dialog)
    {
        dialog.RequestedTheme = ThemeManager.IsDark(SettingsService.Current.Theme)
            ? ElementTheme.Dark : ElementTheme.Light;
        return Turn.Track(dialog.ShowAsync().AsTask());
    }

    /// <summary>
    /// Shows a dialog that no click asked for, after the one that is open now. Returns None, like
    /// a dismissed dialog, when it is no longer wanted by then or is cancelled, which also closes
    /// it when it is already open.
    /// </summary>
    public static async Task<ContentDialogResult> ShowThemedInTurnAsync(
        this ContentDialog dialog, Func<bool> stillWanted, CancellationToken ct) =>
        // Not TryEnqueue(dialog.Hide): a delegate made straight from a WinRT object cannot be passed
        // back to WinRT, and what it throws would end the app while the window is closing.
        (await Turn.ShowAsync(dialog.ShowThemedAsync, () => dialog.DispatcherQueue.TryEnqueue(() => dialog.Hide()),
            stillWanted, ct)).Result;
}
