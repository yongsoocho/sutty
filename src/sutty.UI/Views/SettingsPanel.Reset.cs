using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Command;
using sutty.Setting;
using sutty.UI.Helpers;
using System;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class SettingsPanel
{
    private async void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_resetInProgress) return;
        SetResetInProgress(true);
        try
        {
            if (!await ConfirmResetAsync(
                    Loc.T("설정을 초기화할까요?", "Reset settings?"),
                    Loc.T(
                        "테마·언어·터미널·연결·창 등 모든 앱 설정을 기본값으로 되돌립니다. 저장 호스트와 로컬 데이터는 유지됩니다.",
                        "Restore all app preferences, including themes, language, terminal, connection defaults, and window settings. Saved hosts and local data are kept. Continue?")))
                return;

            // A queued autosave or control rebind must not restore pre-reset values.
            _saveTimer.Stop();
            var previousPending = _pendingChanges;
            _pendingChanges = SettingChangeKind.None;
            _loading = true;
            var result = SettingsService.ResetToDefaults();
            if (!result.Succeeded)
            {
                _loading = false;
                _pendingChanges = previousPending;
                ShowResetStatus(
                    "설정을 초기화하지 못했습니다. 파일 접근 권한과 저장 공간을 확인하세요.",
                    "Could not reset settings. Check file access and available storage.", false);
                return;
            }

            LoadSettingsControls(SettingsService.Current);
            _loading = false;
            RefreshLanguage();
            ThemeChanged?.Invoke(this, SettingsService.Current.Theme);
            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs(SettingChangeKind.All));
            Saved?.Invoke(this, EventArgs.Empty);
            ShowSaveStatus("설정을 초기화했습니다.", "Settings reset.", "StatusGreen");
            ShowResetStatus("설정을 기본값으로 초기화했습니다.", "Settings restored to defaults.", true);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Settings reset failed: {error.GetType().Name}");
            ShowResetStatus("설정 초기화 중 오류가 발생했습니다.", "An error occurred while resetting settings.", false);
        }
        finally
        {
            _loading = false;
            SetResetInProgress(false);
        }
    }

    private async void ResetDatabase_Click(object sender, RoutedEventArgs e)
    {
        if (_resetInProgress) return;
        SetResetInProgress(true);
        try
        {
            if (!await ConfirmResetAsync(
                    Loc.T("로컬 데이터를 초기화할까요?", "Reset local data?"),
                    Loc.T(
                        "로컬에 저장한 API 키, AI 대화와 사진, 저장 호스트, 접속 기록, 명령 템플릿, 연결 즐겨찾기와 최근 기록 등 모든 로컬 데이터를 삭제합니다. 이 작업은 되돌릴 수 없습니다. 앱 설정·키 신뢰·암호화 금고·전송 복구 파일과 열린 세션은 유지됩니다.",
                        "Delete all local data, including locally saved API keys, AI chats, images, saved hosts, connection history, command templates, launcher favorites, and launcher history. This cannot be undone. App settings, trusted keys, encrypted vault, transfer recovery files, and open sessions are kept. Continue?")))
                return;

            await Task.Run(LocalDatabaseMaintenance.Reset);
            _ = RefreshDatabaseUsageAsync();
            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs(
                SettingChangeKind.Chats | SettingChangeKind.Database | SettingChangeKind.HostProfiles | SettingChangeKind.History));
            ShowResetStatus("로컬 데이터를 초기화했습니다.", "Local data reset.", true);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"SQLite reset failed: {error.GetType().Name}");
            ShowResetStatus(
                "로컬 데이터 초기화를 완료하지 못했습니다. 데이터베이스 접근 상태를 확인한 후 다시 시도하세요.",
                "Could not complete the local data reset. Check database access and try again.", false);
        }
        finally
        {
            SetResetInProgress(false);
        }
    }

    private async Task DeleteCategoryAsync(LocalDataCategory category, string label)
    {
        if (_resetInProgress) return;
        SetResetInProgress(true);
        try
        {
            if (!await ConfirmResetAsync(Loc.T($"{label} 삭제", $"Delete {label}"),
                Loc.T($"‘{label}’ 항목의 데이터를 모두 삭제합니다. 다른 항목은 유지됩니다. 이 작업은 되돌릴 수 없습니다.",
                      $"Delete all data in “{label}”? Other categories will be kept. This cannot be undone."),
                Loc.T("삭제", "Delete"))) return;

            await Task.Run(() => LocalDatabaseMaintenance.DeleteCategory(category));
            _ = RefreshDatabaseUsageAsync();
            SettingsChanged?.Invoke(this, new SettingsChangedEventArgs(
                category == LocalDataCategory.Chats ? SettingChangeKind.Chats : SettingChangeKind.Database | SettingChangeKind.HostProfiles | SettingChangeKind.History));
            ShowResetStatus($"{label} 데이터를 삭제했습니다.", $"Deleted {label} data.", true);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"Category deletion failed: {error.GetType().Name}");
            ShowResetStatus($"{label} 삭제를 완료하지 못했습니다.", $"Could not delete {label}.", false);
        }
        finally
        {
            SetResetInProgress(false);
        }
    }

    private async Task<bool> ConfirmResetAsync(string title, string message, string? action = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            RequestedTheme = ActualTheme,
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = action ?? Loc.T("초기화", "Reset"),
            PrimaryButtonStyle = (Style)Resources["SettingsDangerConfirmationButton"],
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowThemedAsync() == ContentDialogResult.Primary;
    }

    private void SetResetInProgress(bool value)
    {
        _resetInProgress = value;
        ResetSettingsButton.IsEnabled = !value;
        ResetDatabaseButton.IsEnabled = !value;
    }

    private void ShowResetStatus(string korean, string english, bool succeeded)
    {
        ResetStatusText.Text = Loc.T(korean, english);
        ResetStatusText.Foreground = ThemeResources.Brush(this, succeeded ? "StatusGreen" : "StatusRed");
        ResetStatusText.Visibility = Visibility.Visible;
    }
}
