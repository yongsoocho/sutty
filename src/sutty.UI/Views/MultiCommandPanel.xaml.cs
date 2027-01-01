using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using sutty.Core.Sftp;
using sutty.Setting;
using sutty.UI.ViewModels;
using sutty.UI.Services;
using System;
using System.Collections.ObjectModel;
using System.Linq;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace sutty.UI.Views
{
    public sealed record MultiSftpUploadRequest(string LocalPath, string RemoteDirectory);
    public sealed record MultiSftpDownloadRequest(string RemotePath, string LocalDirectory);

    /// <summary>
    /// Multi command 오른쪽 패널.
    /// 브로드캐스트 입력과 공용 CommandPanel의 저장 명령 UI를 제공한다.
    /// 실행되는 모든 명령은 BroadcastRequested로 나가 체크된 모든 세션에 전송된다.
    /// </summary>
    public sealed partial class MultiCommandPanel : UserControl
    {
        public void RefreshLanguage()
        {
            Bindings.Update();
            CommandLibrary.RefreshLanguage();
            foreach (var target in SftpTargets)
                target.RefreshLanguage();
        }

        private bool _isBroadcastRunning;
        private readonly BroadcastCommandDraft _broadcastDraft = new();
        public ObservableCollection<MultiSftpTargetVm> SftpTargets { get; } = [];
        public IntPtr OwnerWindowHandle { get; set; }

        /// <summary>체크된 모든 세션에서 이 명령을 실행해 달라는 신호.</summary>
        public event EventHandler<BroadcastCommandSubmission>? BroadcastRequested;
        public event EventHandler? BroadcastStopWaitingRequested;
        public event EventHandler<MultiSftpUploadRequest>? SftpUploadRequested;
        public event EventHandler<MultiSftpDownloadRequest>? SftpDownloadRequested;
        public event EventHandler? SftpRetryFailedRequested;
        public event EventHandler? SftpResumePendingRequested;

        public MultiCommandPanel()
        {
            InitializeComponent();

            var settings = SettingsService.Current;
            BroadcastBox.FontFamily = new FontFamily(settings.TerminalFontFamily + ", Consolas");

            CommandLibrary.SetBroadcastMode(true);
            CommandLibrary.ReviewRequested += (_, submission) => RequestBroadcast(submission);
        }

        public void SetBroadcastRunning(bool isRunning, string? status = null)
        {
            _isBroadcastRunning = isRunning;
            if (isRunning) BroadcastCounts.Visibility = Visibility.Collapsed;
            BroadcastBox.IsEnabled = !isRunning;
            RunBroadcastButton.IsEnabled = !isRunning;
            CommandLibrary.IsEnabled = !isRunning;
            BroadcastProgress.IsActive = isRunning;
            BroadcastProgress.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;
            StopBroadcastButton.Visibility = isRunning ? Visibility.Visible : Visibility.Collapsed;
            StopBroadcastButton.IsEnabled = false;
            BroadcastStatusText.Text = status ?? (isRunning
                ? Helpers.Loc.T("세션별로 실행 중…", "Running on each session…")
                : "");
            BroadcastStatusPanel.Visibility = string.IsNullOrWhiteSpace(BroadcastStatusText.Text)
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        public void ShowBroadcastCounts(int succeeded, int failed, int notStarted, int unknown, int skipped)
        {
            BroadcastHeading.Text = unknown + notStarted == 0
                ? Helpers.Loc.T("실행 끝남", "Finished") : Helpers.Loc.T("대기 끝남", "Finished waiting");
            BroadcastSuccess.Text = Helpers.Loc.T($"성공 {succeeded}", $"Succeeded {succeeded}");
            BroadcastFailure.Text = Helpers.Loc.T($"실패 {failed}", $"Failed {failed}");
            BroadcastFailure.Foreground = Helpers.ThemeResources.Brush(this, failed > 0 ? "StatusRed" : "TextMuted");
            var other = new System.Collections.Generic.List<string>();
            if (unknown > 0) other.Add(Helpers.Loc.T($"결과 미확인 {unknown}", $"Unconfirmed {unknown}"));
            if (notStarted > 0) other.Add(Helpers.Loc.T($"미실행 {notStarted}", $"Not started {notStarted}"));
            if (skipped > 0) other.Add(Helpers.Loc.T($"중복 제외 {skipped}", $"Duplicates skipped {skipped}"));
            BroadcastOther.Text = string.Join(" · ", other);
            BroadcastOther.Visibility = other.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            BroadcastCounts.Visibility = Visibility.Visible;
        }

        public void ShowBroadcastStatus(string status)
        {
            BroadcastStatusText.Text = status;
            BroadcastStatusPanel.Visibility = Visibility.Visible;
        }

        public void ApproveBroadcast(BroadcastCommandSubmission submission)
        {
            if (_broadcastDraft.TryApprove(submission))
                BroadcastBox.Text = "";
            if (submission.TemplateId is long templateId)
                CommandLibrary.ApproveExecution(templateId);
            StopBroadcastButton.IsEnabled = true;
        }

        // Both parts stay loaded, so a running command or transfer keeps its state while the other is open.
        private void Mode_Changed(object sender, RoutedEventArgs e)
        {
            var sftp = SftpMode.IsChecked == true;
            SftpSection.Visibility = sftp ? Visibility.Visible : Visibility.Collapsed;
            CommandSection.Visibility = CommandLibrary.Visibility = sftp ? Visibility.Collapsed : Visibility.Visible;
            PageScroll.ChangeView(null, 0, null, disableAnimation: true);
        }

        private void BroadcastBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _broadcastDraft.Update(BroadcastBox.Text);
            BroadcastHint.Visibility = BroadcastBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void StopBroadcast_Click(object sender, RoutedEventArgs e)
        {
            StopBroadcastButton.IsEnabled = false;
            BroadcastStopWaitingRequested?.Invoke(this, EventArgs.Empty);
        }

        public void SetSftpRunning(bool isRunning, string? status = null)
        {
            UploadFilesButton.IsEnabled = !isRunning;
            UploadFolderButton.IsEnabled = !isRunning;
            DownloadPathButton.IsEnabled = !isRunning;
            SftpRemoteDirectoryBox.IsEnabled = !isRunning;
            RetryFailedButton.IsEnabled = !isRunning;
            ResumePendingButton.IsEnabled = !isRunning;
            if (!string.IsNullOrWhiteSpace(status))
                SftpStatusText.Text = status;
        }

        public void ResetSftpTargets()
        {
            SftpTargets.Clear();
            RetryFailedButton.Visibility = Visibility.Collapsed;
        }

        public void UpdateSftpTarget(MultiSftpTargetStatus status)
        {
            var item = SftpTargets.FirstOrDefault(candidate => candidate.Id == status.Target.Id);
            if (item is null)
            {
                item = new MultiSftpTargetVm(status.Target.Id, status.Target.DisplayName);
                SftpTargets.Add(item);
            }
            item.Update(status);
        }

        public void CompleteSftpBatch(MultiSftpBatchResult result)
        {
            var succeeded = result.Targets.Count(item => item.State == MultiSftpTargetState.Succeeded);
            var skipped = result.Targets.Count(item => item.State == MultiSftpTargetState.Succeeded &&
                item.Result is { FilesTransferred: 0, FilesSkipped: > 0 });
            var failed = result.Failed.Count;
            SftpStatusText.Text = Helpers.Loc.T(
                $"서버별 전송 완료 · 성공 {succeeded - skipped} · 건너뜀 {skipped} · 실패 {failed}",
                $"Per-server transfer complete · {succeeded - skipped} succeeded · {skipped} skipped · {failed} failed");
            RetryFailedButton.Visibility = failed > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        public void ShowSftpStatus(string korean, string english)
            => SftpStatusText.Text = Helpers.Loc.T(korean, english);

        public void SetRecoveredJobCount(int count)
        {
            ResumePendingButton.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ResumePendingText.Text = Helpers.Loc.T(
                $"복원된 전송 {count}개 재개",
                $"Resume {count} restored transfer(s)");
        }

        // WinUI TextBox는 줄구분자로 '\r'을 쓴다
        private static string NormalizeNewlines(string text)
            => text.Replace("\r\n", "\n").Replace('\r', '\n');

        // ── 브로드캐스트 입력 (SessionView 입력줄과 같은 규칙) ──

        private void BroadcastBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != Windows.System.VirtualKey.Enter) return;

            var shiftDown = Microsoft.UI.Input.InputKeyboardSource
                .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (shiftDown) return;

            var caret = Math.Min(BroadcastBox.SelectionStart, BroadcastBox.Text.Length);
            var currentLine = NormalizeNewlines(BroadcastBox.Text[..caret]).Split('\n')[^1].TrimEnd();
            if (currentLine.EndsWith('\\') || currentLine.EndsWith('`')) return;

            e.Handled = true;
            RunBroadcastFromBox();
        }

        private void RunBroadcast_Click(object sender, RoutedEventArgs e)
            => RunBroadcastFromBox();

        private void RunBroadcastFromBox()
        {
            if (_isBroadcastRunning)
                return;

            _broadcastDraft.Update(BroadcastBox.Text);
            var submission = _broadcastDraft.Submit();
            if (submission.Command.Length == 0) return;
            BroadcastRequested?.Invoke(this, submission);
        }

        private void RequestBroadcast(BroadcastCommandSubmission submission)
        {
            if (!_isBroadcastRunning && !string.IsNullOrWhiteSpace(submission.Command))
                BroadcastRequested?.Invoke(this, submission with
                {
                    Command = BroadcastCommandDraft.Normalize(submission.Command),
                });
        }

        private async void UploadFile_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetRemoteDirectory(out var remoteDirectory))
                return;
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowSftpStatus("파일 선택 창을 열 수 없습니다.", "The file picker is unavailable.");
                return;
            }

            try
            {
                var picker = new FileOpenPicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads,
                };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var file = await picker.PickSingleFileAsync();
                if (file is not null && !string.IsNullOrWhiteSpace(file.Path))
                    SftpUploadRequested?.Invoke(this, new MultiSftpUploadRequest(file.Path, remoteDirectory));
            }
            catch (Exception error)
            {
                ShowSftpStatus(
                    $"파일 선택 실패: {error.Message}",
                    $"Could not select a file: {error.Message}");
            }
        }

        private async void UploadFolder_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetRemoteDirectory(out var remoteDirectory))
                return;
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowSftpStatus("폴더 선택 창을 열 수 없습니다.", "The folder picker is unavailable.");
                return;
            }

            try
            {
                var picker = new FolderPicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads,
                };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var folder = await picker.PickSingleFolderAsync();
                if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
                    SftpUploadRequested?.Invoke(this, new MultiSftpUploadRequest(folder.Path, remoteDirectory));
            }
            catch (Exception error)
            {
                ShowSftpStatus(
                    $"폴더 선택 실패: {error.Message}",
                    $"Could not select a folder: {error.Message}");
            }
        }

        private async void DownloadPath_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetRemoteDirectory(out var remotePath))
                return;
            if (OwnerWindowHandle == IntPtr.Zero)
            {
                ShowSftpStatus("폴더 선택 창을 열 수 없습니다.", "The folder picker is unavailable.");
                return;
            }

            try
            {
                var picker = new FolderPicker
                {
                    SuggestedStartLocation = PickerLocationId.Downloads,
                };
                picker.FileTypeFilter.Add("*");
                InitializeWithWindow.Initialize(picker, OwnerWindowHandle);
                var folder = await picker.PickSingleFolderAsync();
                if (folder is not null && !string.IsNullOrWhiteSpace(folder.Path))
                    SftpDownloadRequested?.Invoke(
                        this,
                        new MultiSftpDownloadRequest(remotePath, folder.Path));
            }
            catch (Exception error)
            {
                ShowSftpStatus(
                    $"다운로드 폴더 선택 실패: {error.Message}",
                    $"Could not select the download folder: {error.Message}");
            }
        }

        private void RetryFailed_Click(object sender, RoutedEventArgs e)
            => SftpRetryFailedRequested?.Invoke(this, EventArgs.Empty);

        private void ResumePending_Click(object sender, RoutedEventArgs e)
            => SftpResumePendingRequested?.Invoke(this, EventArgs.Empty);

        private bool TryGetRemoteDirectory(out string remoteDirectory)
        {
            var value = SftpRemoteDirectoryBox.Text.Trim();
            if (!value.StartsWith("/", StringComparison.Ordinal))
            {
                remoteDirectory = "";
                ShowSftpStatus(
                    "원격 폴더는 /로 시작하는 절대 경로여야 합니다.",
                    "The remote folder must be an absolute path beginning with /. ");
                return false;
            }

            remoteDirectory = RemotePath.Normalize(value);
            return true;
        }
    }
}
