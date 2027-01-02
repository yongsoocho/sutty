using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Sftp;
using sutty.Setting;
using sutty.UI.Helpers;
using LocalFileItemViewModel = sutty.UI.ViewModels.LocalFileItemViewModel;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

/// <summary>Asks about one name that is really taken. Used by the file panel and by transfers to several servers.</summary>
internal static class SftpConflictDialog
{
    private static SftpConflictPolicy Configured =>
        SftpTransferOptions.ParseConflictPolicy(SettingsService.Current.SftpConflictPolicy);

    /// <summary>
    /// The policy a new job starts with. "Rename" is decided at the conflict as well, because a folder
    /// gets its new name once and as a whole.
    /// </summary>
    public static SftpConflictPolicy RequestPolicy =>
        Configured == SftpConflictPolicy.Rename ? SftpConflictPolicy.Ask : Configured;

    public static SftpConflictAnswers CreateAnswers(DispatcherQueue dispatcher, Func<XamlRoot?> root) => new(
        (conflict, ct) => AskAsync(dispatcher, root, conflict, ct),
        always: Configured == SftpConflictPolicy.Rename ? SftpConflictPolicy.Rename : null);

    /// <summary>Asks whether to transfer a file from its beginning that cannot be resumed. The reason names the file.</summary>
    public static Func<string, CancellationToken, Task<bool>> CreateRestartQuestion(DispatcherQueue dispatcher, Func<XamlRoot?> root) =>
        (reason, ct) =>
        {
            var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!dispatcher.TryEnqueue(async () =>
                {
                    try { answer.TrySetResult(await ShowRestartAsync(root(), reason, ct)); }
                    catch (Exception error) { answer.TrySetException(error); }
                }))
                answer.TrySetResult(false); // The window is gone.
            return answer.Task;
        };

    private static async Task<bool> ShowRestartAsync(XamlRoot? root, string reason, CancellationToken ct)
    {
        if (root is null) return false;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("이어받을 수 없습니다", "Cannot resume"),
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Text = reason },
            PrimaryButtonText = Loc.T("처음부터 다시 전송", "Transfer from the beginning"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowThemedInTurnAsync(() => !ct.IsCancellationRequested, ct) == ContentDialogResult.Primary;
    }

    private static Task<SftpConflictAnswer?> AskAsync(
        DispatcherQueue dispatcher, Func<XamlRoot?> root, SftpConflict conflict, CancellationToken ct)
    {
        var answer = new TaskCompletionSource<SftpConflictAnswer?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!dispatcher.TryEnqueue(async () =>
            {
                try { answer.TrySetResult(await ShowAsync(root(), conflict, ct)); }
                catch (Exception error) { answer.TrySetException(error); }
            }))
            answer.TrySetResult(null); // The window is gone.
        return answer.Task;
    }

    private static async Task<SftpConflictAnswer?> ShowAsync(XamlRoot? root, SftpConflict conflict, CancellationToken ct)
    {
        if (root is null) return null;
        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Text = (conflict.Server is null ? "" : conflict.Server + "\n") + conflict.Folder,
            FontSize = 12,
            Margin = new Thickness(0, 0, 0, 4),
        });
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = new TextBlock
            {
                Text = Loc.T(conflict.IsDirectory ? $"{conflict.Name} 폴더가 이미 있습니다" : $"{conflict.Name} 파일이 이미 있습니다",
                    $"{conflict.Name} already exists"),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            },
            Content = content,
            CloseButtonText = Loc.T("전송 취소", "Cancel transfer"),
            DefaultButton = ContentDialogButton.Close,
        };

        var scope = (FrameworkElement)root.Content;
        var selected = SftpConflictPolicy.Skip;
        void Add(SftpConflictPolicy policy, string label, string detail)
        {
            var caption = new StackPanel();
            caption.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            caption.Children.Add(new TextBlock
            {
                Text = detail, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeResources.Brush(scope, "TextMuted"),
            });
            var choice = new RadioButton
            {
                Content = caption, GroupName = "SftpConflictPolicy", HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(10, 5, 8, 5),
            };
            var row = new Border
            {
                Child = choice, Padding = new Thickness(10, 0, 0, 0), BorderThickness = new Thickness(1),
                BorderBrush = ThemeResources.Brush(scope, "CardBorder"), CornerRadius = new CornerRadius(6),
            };
            AutomationProperties.SetName(choice, label);
            AutomationProperties.SetHelpText(choice, detail);
            choice.Checked += (_, _) =>
            {
                selected = policy;
                dialog.PrimaryButtonText = label;
                row.BorderBrush = ThemeResources.Brush(scope, "AccentTeal");
                row.Background = ThemeResources.Brush(scope, "AccentTint");
            };
            choice.Unchecked += (_, _) =>
            {
                row.BorderBrush = ThemeResources.Brush(scope, "CardBorder");
                row.ClearValue(Border.BackgroundProperty);
            };
            content.Children.Add(row);
            choice.IsChecked = policy == SftpConflictPolicy.Skip;
        }

        var upload = conflict.Direction == SftpTransferDirection.Upload;
        var local = Loc.T("내 PC", "This PC");
        var remote = Loc.T("서버", "Server");
        var destination = upload ? remote : local;
        var source = upload ? local : remote;
        static string Describe(SftpConflictFile file) =>
            $"{LocalFileItemViewModel.FormatSize(file.Size)} · {file.LastWriteTimeUtc.ToLocalTime():MM-dd HH:mm}";
        var change = conflict.Source is { } from && conflict.Destination is { } to
            ? $"{destination} {Describe(to)} → {source} {Describe(from)}"
            : Loc.T($"{destination}의 같은 이름 항목을 바꿉니다.", $"Replace matching items on {destination}.");
        Add(SftpConflictPolicy.Skip, Loc.T("건너뛰기", "Skip"),
            Loc.T($"{destination}의 기존 항목을 그대로 둡니다.", $"Keep the existing item on {destination}."));
        Add(SftpConflictPolicy.Overwrite, conflict.IsDirectory
            ? Loc.T("폴더 합쳐 덮어쓰기", "Merge and overwrite") : Loc.T("덮어쓰기", "Overwrite"), change);
        Add(SftpConflictPolicy.Rename, Loc.T("새 이름으로 저장", "Keep both"),
            Loc.T($"예: {conflict.RenameExample}", $"e.g. {conflict.RenameExample}"));

        var rest = new CheckBox
        {
            IsChecked = false,
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Loc.T("나머지 같은 이름에도 적용", "Apply to remaining conflicts in this transfer"),
            },
        };
        content.Children.Add(rest);
        return await dialog.ShowThemedInTurnAsync(() => !ct.IsCancellationRequested, ct) == ContentDialogResult.Primary
            ? new SftpConflictAnswer(selected, rest.IsChecked == true)
            : null;
    }
}
