using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using sutty.Core.Terminal;
using sutty.Platform.Mac.Terminal;
using sutty.Setting;
using sutty.UI.Mac.Terminal;

namespace sutty.UI.Mac;

/// <summary>One window with one local shell. Tabs, splits and SSH follow in later steps of #148.</summary>
internal sealed class MainWindow : Window
{
    private readonly ContentControl _terminalArea = new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
    };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _restart = new() { IsVisible = false };
    private readonly ShellLifetime _lifetime;
    private bool _closing;
    private bool _closed;

    public MainWindow()
    {
        _lifetime = new ShellLifetime(OpenShell, CloseShellAsync);
        var theme = ThemeCatalog.ResolveTerminal(SettingsService.Current.TerminalTheme, SettingsService.Current.Theme);
        Title = "Sutty";
        Width = 1000;
        Height = 660;
        MinWidth = 480;
        MinHeight = 320;
        Background = Brush.Parse(theme.Background);
        _status.Foreground = Brush.Parse(theme.Foreground);
        _restart.Content = MacText.T("셸 다시 시작", "Restart shell");
        _restart.Click += (_, _) => _ = RestartAsync();

        var footer = new DockPanel { Margin = new Thickness(12, 6), MinHeight = 24 };
        DockPanel.SetDock(_restart, Dock.Right);
        footer.Children.Add(_restart);
        footer.Children.Add(_status);
        var layout = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        layout.Children.Add(footer);
        layout.Children.Add(_terminalArea);
        Content = layout;

        NativeMenu.SetMenu(this, CreateMenu());
        Opened += (_, _) => OpenShell();
        Activated += (_, _) => View?.FocusTerminal();
        Closing += OnClosing;
    }

    internal TerminalView? View { get; private set; }
    internal UnixPtyTerminal? Shell { get; private set; }

    private NativeMenu CreateMenu()
    {
        NativeMenuItem Item(string text, Key key, Action action)
        {
            var item = new NativeMenuItem(text) { Gesture = new KeyGesture(key, KeyModifiers.Meta) };
            item.Click += (_, _) => action();
            return item;
        }

        // Only Command combinations: Control belongs to the terminal.
        var shell = new NativeMenu();
        shell.Items.Add(Item(MacText.T("셸 다시 시작", "Restart Shell"), Key.R, () => _ = RestartAsync()));
        shell.Items.Add(new NativeMenuItemSeparator());
        shell.Items.Add(Item(MacText.T("닫기", "Close"), Key.W, Close));
        var edit = new NativeMenu();
        edit.Items.Add(Item(MacText.T("복사", "Copy"), Key.C, () => _ = View?.CopySelectionAsync()));
        edit.Items.Add(Item(MacText.T("붙여넣기", "Paste"), Key.V, () => _ = View?.PasteAsync()));
        edit.Items.Add(new NativeMenuItemSeparator());
        edit.Items.Add(Item(MacText.T("찾기", "Find"), Key.F, () => View?.ShowSearch()));

        var menu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem(MacText.T("셸", "Shell")) { Menu = shell });
        menu.Items.Add(new NativeMenuItem(MacText.T("편집", "Edit")) { Menu = edit });
        return menu;
    }

    private void OpenShell()
    {
        var kind = MacShell.Default;
        var shell = Shell = new UnixPtyTerminal(kind);
        var view = View = new TerminalView(shell);
        _restart.IsVisible = false;
        _status.Text = MacText.T($"{kind.Name} 시작 중", $"Starting {kind.Name}");
        shell.TerminalStateChanged += (_, state) => Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(shell, Shell)) ShowState(kind, state, shell.LastTerminalError);
        });
        view.Started += size =>
        {
            view.FocusTerminal();
            _ = OpenTerminalAsync(shell, view, size);
        };
        view.Failed += message => ShowEnded(message);
        _terminalArea.Content = view;
    }

    private static async Task OpenTerminalAsync(UnixPtyTerminal shell, TerminalView view, TerminalSize size)
    {
        await shell.OpenTerminalAsync(size);
        // A resize while the shell was opening had no terminal to go to.
        if (view.ViewportSize is { } latest && latest != size)
            await shell.ResizeTerminalAsync(latest);
    }

    private void ShowState(MacShell kind, TerminalState state, string? error)
    {
        switch (state)
        {
            case TerminalState.Open:
                _status.Text = MacText.T($"로컬 셸 · {kind.Name}", $"Local shell · {kind.Name}");
                break;
            case TerminalState.Closed:
                ShowEnded(MacText.T("셸이 종료되었습니다.", "The shell has ended."));
                break;
            case TerminalState.Failed:
                ShowEnded(MacText.T($"셸을 사용할 수 없습니다: {error}", $"The shell is not available: {error}"));
                break;
        }
    }

    private void ShowEnded(string message)
    {
        _status.Text = message;
        _restart.IsVisible = true;
    }

    private async Task RestartAsync()
    {
        try { await _lifetime.RestartAsync(); }
        catch (Exception error)
        {
            ShowEnded(MacText.T($"셸을 다시 시작하지 못했습니다: {error.Message}", $"The shell did not restart: {error.Message}"));
        }
    }

    private async Task CloseShellAsync()
    {
        var view = View;
        var shell = Shell;
        View = null;
        Shell = null;
        _terminalArea.Content = null;
        view?.Dispose();
        if (shell is not null) await shell.CloseTerminalAsync();
    }

    // Close once the shell has ended, also when a restart is still ending the one before.
    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (_closed) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        try { await _lifetime.CloseAsync(); }
        finally
        {
            _closed = true;
            Close();
        }
    }
}
