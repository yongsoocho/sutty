using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using sutty.UI.Helpers;
using System;
using System.IO;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class SessionView
{
    private bool _transcriptAvailable = true;
    private bool _recording;
    private bool _hasTranscript;

    private void SetTranscriptState(bool recording, bool hasText)
    {
        _recording = recording;
        _hasTranscript = hasText;
        UpdateTranscriptItems();
    }

    private void UpdateTranscriptItems()
    {
        StartTranscript.IsEnabled = _transcriptAvailable && !_recording && !_hasTranscript;
        StopTranscript.IsEnabled = _transcriptAvailable && _recording;
        SaveTranscript.IsEnabled = _transcriptAvailable && _hasTranscript && !_recording;
        SaveSelection.IsEnabled = _transcriptAvailable;
        ClearTranscript.IsEnabled = _transcriptAvailable && (_hasTranscript || _recording);
        TranscriptStatusText.Text = _recording ? Loc.T("● 기록 중", "● Recording")
            : Loc.T("기록 중지됨", "Recording stopped");
        TranscriptStatusText.Visibility = _recording || _hasTranscript ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Transcript_Click(object sender, RoutedEventArgs e)
    {
        if (IsDetached || sender is not MenuFlyoutItem { Tag: string action }) return;
        _transcriptAvailable = false;
        UpdateTranscriptItems();
        try
        {
            if (action is "start" or "saved" or "selection")
            {
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = ((MenuFlyoutItem)sender).Text,
                    Content = Loc.T(
                        "화면에 표시된 원격 출력에 비밀 정보가 포함될 수 있습니다. 최대 1백만 UTF-16 단위를 기록합니다. 저장 시 개인 로컬 폴더를 선택하세요.",
                        "Visible remote output can contain secrets. Recording stops at 1,048,576 UTF-16 units. Choose a private local folder when saving."),
                    PrimaryButtonText = Loc.T("계속", "Continue"),
                    CloseButtonText = Loc.T("취소", "Cancel"),
                    DefaultButton = ContentDialogButton.Close,
                };
                if (await dialog.ShowThemedAsync() != ContentDialogResult.Primary || IsDetached) return;
            }
            var text = await TerminalSurface.TranscriptActionAsync(action);
            if (IsDetached) return;
            if (action is "saved" or "selection")
            {
                if (text.Length == 0)
                    await ShowTranscriptNoticeAsync(Loc.T("저장할 텍스트가 없습니다.", "There is no text to save."));
                else
                    await SaveTranscriptAsync(text);
            }
            else
                SetTranscriptState(action == "start", action == "stop");
        }
        catch (Exception)
        {
            if (!IsDetached)
                await ShowTranscriptNoticeAsync(Loc.T("기록 작업에 실패했습니다. 선택 크기, 터미널 상태와 저장 위치를 확인하세요.",
                    "Transcript action failed. Check the selection size, terminal state and save location."));
        }
        finally
        {
            if (!IsDetached)
            {
                _transcriptAvailable = TerminalSurface.IsRendererReady;
                UpdateTranscriptItems();
            }
        }
    }

    private async Task ShowTranscriptNoticeAsync(string message)
    {
        await new ContentDialog { XamlRoot = XamlRoot, Content = message,
            CloseButtonText = Loc.T("닫기", "Close") }.ShowThemedAsync();
    }

    private async Task SaveTranscriptAsync(string text)
    {
        var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedFileName = $"sutty-{DateTime.Now:yyyyMMdd-HHmmss}",
            DefaultFileExtension = ".txt",
        };
        picker.FileTypeChoices.Add(Loc.T("텍스트", "Text"), [".txt"]);
        var target = await picker.PickSaveFileAsync();
        if (target is null || IsDetached) return;
        var temporary = Path.Combine(Path.GetDirectoryName(target.Path)!, $".sutty-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, text, _lifetimeToken);
            if (!IsDetached) File.Move(temporary, target.Path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
