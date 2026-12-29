using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Sftp;
using sutty.Setting;
using sutty.UI.Helpers;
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
        var choices = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        void Add(string label, SftpConflictPolicy policy) => choices.Items.Add(new ComboBoxItem { Content = label, Tag = policy });
        Add(conflict.IsDirectory ? Loc.T("이 폴더 건너뛰기", "Skip this folder") : Loc.T("건너뛰기", "Skip"), SftpConflictPolicy.Skip);
        Add(conflict.IsDirectory ? Loc.T("기존 폴더에 합쳐 덮어쓰기", "Merge into the folder and overwrite")
            : Loc.T("덮어쓰기", "Overwrite"), SftpConflictPolicy.Overwrite);
        Add(Loc.T("새 이름으로 저장", "Keep both with a new name"), SftpConflictPolicy.Rename);
        choices.SelectedIndex = 0;
        AutomationProperties.SetName(choices, Loc.T("같은 이름 처리 방법", "What to do with the taken name"));
        var rest = new CheckBox
        {
            IsChecked = false,
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Loc.T("이 전송 작업의 나머지 충돌에도 적용", "Apply to the other conflicts of this transfer"),
            },
        };
        var content = new StackPanel { Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Text = (conflict.Server is null ? "" : conflict.Server + "\n") + (conflict.IsDirectory
                ? Loc.T($"같은 이름의 폴더나 파일이 이미 있습니다.\n{conflict.DestinationPath}",
                    $"A folder or file with this name already exists.\n{conflict.DestinationPath}")
                : Loc.T($"같은 이름의 파일이 이미 있습니다.\n{conflict.DestinationPath}",
                    $"A file with this name already exists.\n{conflict.DestinationPath}")),
        });
        content.Children.Add(choices);
        content.Children.Add(rest);
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("같은 이름이 있습니다", "The name is already taken"),
            Content = content,
            PrimaryButtonText = Loc.T("계속", "Continue"),
            CloseButtonText = Loc.T("전송 취소", "Cancel transfer"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowThemedInTurnAsync(() => !ct.IsCancellationRequested, ct) == ContentDialogResult.Primary &&
            choices.SelectedItem is ComboBoxItem { Tag: SftpConflictPolicy policy }
                ? new SftpConflictAnswer(policy, rest.IsChecked == true)
                : null;
    }
}
