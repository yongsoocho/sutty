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
        UsageTotal.Text = $"{Loc.T("로컬 데이터 전체", "Total local data")}   {Size(usage.Total)}";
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

            var entry = new Grid();
            entry.Children.Add(new Border
            {
                Width = 9, Height = 9, CornerRadius = new CornerRadius(3),
                HorizontalAlignment = HorizontalAlignment.Left, Background = brush
            });
            entry.Children.Add(new TextBlock
            {
                Margin = new Thickness(16, 0, 0, 0), FontSize = 11,
                TextWrapping = TextWrapping.Wrap, Text = $"{label}   {Size(bytes)}"
            });
            FrameworkElement item = entry;
            if (category is { } target)
            {
                var button = new Button
                {
                    Content = entry, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 5, 8, 5)
                };
                var action = Loc.T($"{label} 삭제", $"Delete {label}");
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"{action} · {Size(bytes)}");
                ToolTipService.SetToolTip(button, action);
                button.Click += async (_, _) => await DeleteCategoryAsync(target, label);
                item = button;
            }
            Grid.SetColumn(item, i % 2);
            Grid.SetRow(item, i / 2);
            UsageLegend.Children.Add(item);
        }
    }
}
