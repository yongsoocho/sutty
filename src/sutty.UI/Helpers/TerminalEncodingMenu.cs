using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Terminal;
using sutty.Setting;
using System;

namespace sutty.UI.Helpers;

/// <summary>
/// The small menu beside a remote terminal that shows the encoding of that one session and
/// changes it. The setting only says what a new session starts with.
/// </summary>
internal static class TerminalEncodingMenu
{
    public static void Attach(DropDownButton button, Func<string> current, Action<string> choose)
    {
        var menu = new MenuFlyout();
        void Fill()
        {
            menu.Items.Clear();
            var standard = TerminalTextEncoding.Normalize(SettingsService.Current.TerminalEncoding);
            foreach (var name in TerminalTextEncoding.Names)
            {
                var item = new ToggleMenuFlyoutItem
                {
                    Text = name == standard ? name + Loc.T(" \u00B7 기본값", " \u00B7 default") : name,
                    IsChecked = name == current(),
                };
                item.Click += (_, _) => choose(name);
                menu.Items.Add(item);
            }
        }

        Fill();
        menu.Opening += (_, _) => Fill();
        button.Flyout = menu;
        RefreshLanguage(button);
    }

    public static void RefreshLanguage(DropDownButton button)
    {
        var label = Loc.T("이 탭의 문자 인코딩", "Character encoding of this tab");
        AutomationProperties.SetName(button, label);
        ToolTipService.SetToolTip(button, label);
    }

    public static void ShowNotSent(FrameworkElement source, string encoding) =>
        ClipboardHelper.ShowCopyFeedback(source, Loc.T(
            $"{encoding} 인코딩으로 쓸 수 없는 문자가 있어 보내지 않았습니다.",
            $"Not sent: it has characters that {encoding} cannot write."), seconds: 4);
}
