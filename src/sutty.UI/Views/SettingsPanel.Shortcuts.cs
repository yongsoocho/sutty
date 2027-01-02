using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using sutty.Setting;
using sutty.UI.Helpers;
using Windows.System;
using Windows.UI.Core;

namespace sutty.UI.Views;

/// <summary>Records and restores the shortcuts on the Terminal settings page.</summary>
public sealed partial class SettingsPanel
{
    private void ShowPaneShortcuts(AppSettings settings)
    {
        var korean = settings.Language != "en";
        SplitShortcutBox.Text = PaneShortcut.Display(settings.SplitPaneShortcut, korean);
        SplitDownShortcutBox.Text = PaneShortcut.Display(settings.SplitPaneDownShortcut, korean);
        MergeShortcutBox.Text = PaneShortcut.Display(settings.MergePaneShortcut, korean);
        AcceptSuggestionBox.Text = PaneShortcut.Display(settings.AcceptInlineSuggestionShortcut, korean);
        PaneShortcutMessage.Visibility = AcceptShortcutMessage.Visibility = Visibility.Collapsed;
    }

    private void PaneShortcutBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Tab, Escape, and a modifier on its own are not recorded and keep their meaning.
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows) ||
            sender is not TextBox { Tag: string target } ||
            PaneShortcut.FromKeyPress((int)e.Key, IsDown(VirtualKey.Control), IsDown(VirtualKey.Menu),
                IsDown(VirtualKey.Shift)) is not { } pressed)
            return;
        e.Handled = true;
        if (e.KeyStatus.WasKeyDown) return;

        var settings = SettingsService.Current;
        var key = pressed.ToString();
        var duplicate = (target != "Split" && key == settings.SplitPaneShortcut) ||
                        (target != "Down" && key == settings.SplitPaneDownShortcut) ||
                        (target != "Merge" && key == settings.MergePaneShortcut) ||
                        (target != "Accept" && key == settings.AcceptInlineSuggestionShortcut);
        if (!pressed.IsAllowed || (target == "Accept" && !pressed.CanAcceptSuggestion) || duplicate)
        {
            var message = target == "Accept" ? AcceptShortcutMessage : PaneShortcutMessage;
            PaneShortcutMessage.Visibility = AcceptShortcutMessage.Visibility = Visibility.Collapsed;
            message.Text = duplicate
                ? Loc.T("다른 단축키가 이미 쓰는 키입니다.", "Another shortcut already uses these keys.")
                : Loc.T("Ctrl이나 Alt를 포함하고 다른 기능이 쓰지 않는 키를 누르세요.",
                    "Use Ctrl or Alt with a key that has no other function.");
            message.Visibility = Visibility.Visible;
            return;
        }
        SetPaneShortcut(target, key);
    }

    private void ClearPaneShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string target }) SetPaneShortcut(target, "");
    }

    private void ResetPaneShortcuts_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsService.Current.AcceptInlineSuggestionShortcut is
            PaneShortcut.DefaultSplit or PaneShortcut.DefaultSplitDown or PaneShortcut.DefaultMerge)
        {
            PaneShortcutMessage.Text = Loc.T("자동완성 단축키를 먼저 변경하세요.", "Change the completion shortcut first.");
            PaneShortcutMessage.Visibility = Visibility.Visible;
            return;
        }
        SettingsService.Current.SplitPaneShortcut = PaneShortcut.DefaultSplit;
        SettingsService.Current.SplitPaneDownShortcut = PaneShortcut.DefaultSplitDown;
        SettingsService.Current.MergePaneShortcut = PaneShortcut.DefaultMerge;
        CommitPaneShortcuts();
    }

    private void ResetAcceptSuggestion_Click(object sender, RoutedEventArgs e)
    {
        var settings = SettingsService.Current;
        if (settings.SplitPaneShortcut == PaneShortcut.DefaultAcceptSuggestion ||
            settings.SplitPaneDownShortcut == PaneShortcut.DefaultAcceptSuggestion ||
            settings.MergePaneShortcut == PaneShortcut.DefaultAcceptSuggestion)
        {
            AcceptShortcutMessage.Text = Loc.T("분할 단축키가 Ctrl+;를 사용 중입니다.", "A pane shortcut already uses Ctrl+;.");
            AcceptShortcutMessage.Visibility = Visibility.Visible;
            return;
        }
        SetPaneShortcut("Accept", PaneShortcut.DefaultAcceptSuggestion);
    }

    private void SetPaneShortcut(string target, string value)
    {
        if (target == "Split") SettingsService.Current.SplitPaneShortcut = value;
        else if (target == "Down") SettingsService.Current.SplitPaneDownShortcut = value;
        else if (target == "Accept") SettingsService.Current.AcceptInlineSuggestionShortcut = value;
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
