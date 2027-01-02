using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using sutty.Command;
using sutty.UI.Helpers;
using System;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class SettingsPanel
{
    private int _usageRequest;

    private async Task RefreshDatabaseUsageAsync()
    {
        int request = ++_usageRequest;
        UsageBar.Children.Clear();
        UsageBar.ColumnDefinitions.Clear();
        UsageLegend.Children.Clear();
        UsageTotal.Text = Loc.T("로컬 데이터 사용량 계산 중…", "Calculating local data usage…");
        DatabaseUsage usage;
        try
        {
            usage = await Task.Run(DatabaseUsage.Read);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"로컬 데이터 usage: {error.GetType().Name}");
            if (request == _usageRequest)
                UsageTotal.Text = Loc.T("로컬 데이터 사용량을 확인할 수 없습니다.", "Local data usage unavailable.");
            return;
        }
        if (request != _usageRequest) return;

        static string Size(long bytes) => bytes < 1_000_000
            ? $"{bytes / 1_000d:0.##} KB"
            : $"{bytes / 1_000_000d:0.##} MB";
        UsageTotal.Text = Size(usage.Total);
        (string Label, long Bytes, int Color, LocalDataCategory? Category)[] items =
        {
            (Loc.T("저장 호스트·즐겨찾기", "Hosts & favorites"), usage.Hosts, 0x14B8A6, LocalDataCategory.Hosts),
            (Loc.T("접속 기록", "Connection history"), usage.History, 0x509CF5, LocalDataCategory.History),
            (Loc.T("명령 템플릿·환경설정", "Commands & preferences"), usage.Commands, 0xA78BFA, LocalDataCategory.Commands),
            (Loc.T("실행 기록", "Launcher history"), usage.Launcher, 0xEBA33C, LocalDataCategory.Launcher),
            (Loc.T("AI 대화·사진", "AI chats & images"), usage.Chats, 0xE879A6, LocalDataCategory.Chats),
            (Loc.T("기타·시스템", "Other & system"), usage.Other, 0x8494A9, null),
            (Loc.T("재사용 가능", "Reusable space"), usage.Free, 0xB9C4CC, null)
        };
        for (int i = 0; i < items.Length; i++)
        {
            var (label, bytes, rgb, category) = items[i];
            var brush = new SolidColorBrush(ColorHelper.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
            if (bytes > 0)
            {
                var segment = new Border { Background = brush };
                Grid.SetColumn(segment, UsageBar.ColumnDefinitions.Count);
                UsageBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)bytes / usage.Total, GridUnitType.Star) });
                UsageBar.Children.Add(segment);
            }

            var entry = new Grid
            {
                ColumnSpacing = 12, MinHeight = 36, Padding = new Thickness(0, 3, 0, 3),
                BorderBrush = ThemeResources.Brush(this, "CardBorder"),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            entry.ColumnDefinitions.Add(new ColumnDefinition());
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            entry.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
            entry.Children.Add(new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center, Background = brush
            });
            void Add(FrameworkElement child, int column)
            {
                Grid.SetColumn(child, column);
                child.VerticalAlignment = VerticalAlignment.Center;
                entry.Children.Add(child);
            }
            Add(new TextBlock { Text = label, FontSize = 13, TextWrapping = TextWrapping.Wrap }, 1);
            var muted = ThemeResources.Brush(this, "TextMuted");
            Add(new TextBlock { Text = Size(bytes), FontSize = 12, Foreground = muted }, 2);
            if (category is { } target && bytes > 0)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                content.Children.Add(new FontIcon { Glyph = "\uE74D", FontSize = 11 });
                content.Children.Add(new TextBlock { Text = Loc.T("지우기", "Clear"), FontSize = 12 });
                var button = new Button
                {
                    Content = content, HorizontalAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(6, 3, 6, 3), MinHeight = 26
                };
                var action = Loc.T($"{label} 지우기", $"Clear {label}");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{action} · {Size(bytes)}");
                ToolTipService.SetToolTip(button, action);
                button.Click += async (_, _) => await DeleteCategoryAsync(target, label);
                Add(button, 3);
            }
            else
            {
                Add(new TextBlock
                {
                    HorizontalAlignment = HorizontalAlignment.Right, FontSize = 12, Foreground = muted,
                    Text = category is null ? Loc.T("조회만", "Read only") : Loc.T("비어 있음", "Empty")
                }, 3);
            }
            UsageLegend.Children.Add(entry);
        }
    }
}
