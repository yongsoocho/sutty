using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.Setting;
using sutty.UI.Helpers;
using Windows.System;
using Windows.UI.Core;

namespace sutty.UI.Views;

/// <summary>Records, turns off, and restores the two split-pane shortcuts.</summary>
public sealed partial class SettingsPanel
{
    private void ShowPaneShortcuts(AppSettings settings)
    {
        var korean = settings.Language != "en";
        SplitShortcutBox.Text = PaneShortcut.Display(settings.SplitPaneShortcut, korean);
        MergeShortcutBox.Text = PaneShortcut.Display(settings.MergePaneShortcut, korean);
        PaneShortcutMessage.Visibility = Visibility.Collapsed;
    }

    private void PaneShortcutBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Tab, Escape, and a modifier on its own are not recorded and keep their meaning.
        if (sender is not TextBox { Tag: string target } ||
            PaneShortcut.FromKeyPress((int)e.Key, IsDown(VirtualKey.Control), IsDown(VirtualKey.Menu),
                IsDown(VirtualKey.Shift)) is not { } pressed)
            return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return;

        var settings = SettingsService.Current;
        var other = target == "Split" ? settings.MergePaneShortcut : settings.SplitPaneShortcut;
        if (!pressed.IsAllowed || pressed.ToString() == other)
        {
            PaneShortcutMessage.Text = pressed.IsAllowed
                ? Loc.T("다른 분할 단축키가 이미 쓰는 키입니다.", "The other split shortcut already uses these keys.")
                : Loc.T("Ctrl이나 Alt를 포함하고 다른 기능이 쓰지 않는 키를 누르세요.",
                    "Use Ctrl or Alt with a key that has no other function.");
            PaneShortcutMessage.Visibility = Visibility.Visible;
            return;
        }
        SetPaneShortcut(target, pressed.ToString());
    }

    private void ClearPaneShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string target }) SetPaneShortcut(target, "");
    }

    private void ResetPaneShortcuts_Click(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.SplitPaneShortcut = PaneShortcut.DefaultSplit;
        SettingsService.Current.MergePaneShortcut = PaneShortcut.DefaultMerge;
        CommitPaneShortcuts();
    }

    private void SetPaneShortcut(string target, string value)
    {
        if (target == "Split") SettingsService.Current.SplitPaneShortcut = value;
        else SettingsService.Current.MergePaneShortcut = value;
        CommitPaneShortcuts();
    }

    private void CommitPaneShortcuts()
    {
        ShowPaneShortcuts(SettingsService.Current);
        // Open terminals receive the new keys with their other terminal options.
        CommitChangesNow(SettingChangeKind.TerminalAppearance);
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
