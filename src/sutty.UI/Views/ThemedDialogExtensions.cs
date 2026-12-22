using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Setting;
using sutty.UI.Helpers;
using System;
using System.Threading.Tasks;

namespace sutty.UI.Views;

internal static class ThemedDialogExtensions
{
    /// <summary>
    /// Shows a dialog in the selected theme. A dialog lives in its own popup, outside the element whose
    /// RequestedTheme <see cref="ThemeManager"/> sets, so it would otherwise use the system's light or dark
    /// colors and accent.
    /// </summary>
    public static Task<ContentDialogResult> ShowThemedAsync(this ContentDialog dialog)
    {
        dialog.RequestedTheme = ThemeManager.IsDark(SettingsService.Current.Theme)
            ? ElementTheme.Dark : ElementTheme.Light;
        return dialog.ShowAsync().AsTask();
    }
}
