using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using sutty.Setting;

namespace sutty.UI.Mac;

internal sealed class App : Application
{
    public override void Initialize()
    {
        Name = "Sutty";
        Styles.Add(new SimpleTheme());
        RequestedThemeVariant = ThemeCatalog.FindApplication(SettingsService.Current.Theme).IsDark
            ? ThemeVariant.Dark
            : ThemeVariant.Light;
        // Without a menu of its own the app would show a framework "About" item.
        NativeMenu.SetMenu(this, new NativeMenu());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            if (SmokeTest.OutputFolder(desktop.Args) is { } folder)
                SmokeTest.Run(desktop, window, folder);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
