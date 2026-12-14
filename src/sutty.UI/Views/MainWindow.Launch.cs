using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Diagnostics;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.UI.Helpers;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _launchCancellation;
    private Task? _launchExecution;

    private void ConfigureSshPrompts(SshConnectionInfo info)
    {
        info.HostKeyPromptAsync ??= (verification, ct) => DispatchPromptToUiAsync(
            () => PromptUnknownHostKeyAsync(verification, ct), ct);
        info.HostKeyRotationPromptAsync ??= (verification, ct) => DispatchPromptToUiAsync(
            () => PromptChangedHostKeyRotationAsync(verification, ct), ct);
        info.KeyboardInteractivePromptAsync ??= PromptKeyboardInteractiveAsync;
    }

    private async Task RunLaunchFileAsync(SshConnectionInfo info, string path)
    {
        // Only the snapshot reviewed here can reach exec. Never paste into a shell,
        // resolve the selected tab, persist the text or retry after a disconnect.
        try
        {
            SshConnectionPreflightValidator.Validate(info);
            var bytes = new byte[65537];
            int count;
            await using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                4096, FileOptions.Asynchronous))
            {
                if (!file.CanSeek || file.Length > 65536) throw new InvalidDataException();
                count = await file.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
            }
            if (count == bytes.Length) throw new InvalidDataException();
            var command = new UTF8Encoding(false, true).GetString(bytes, 0, count).TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(command) || command.Any(c =>
                (char.IsControl(c) && c is not ('\r' or '\n' or '\t')) ||
                char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
                throw new InvalidDataException();

            var confirm = new TextBox { Header = Loc.T("확인하려면 호스트 이름 입력", "Type the host name to confirm") };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new TextBlock { Text = $"{info.Username}@{info.Host}:{info.Port}", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBox { Text = command, IsReadOnly = true,
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MaxHeight = 260 });
            content.Children.Add(confirm);
            var dialog = new ContentDialog
            {
                XamlRoot = Content.XamlRoot, Content = content,
                Title = Loc.T("원격 명령 확인", "Review remote command"),
                PrimaryButtonText = Loc.T("한 번 실행", "Run once"),
                CloseButtonText = Loc.T("취소", "Cancel"),
                IsPrimaryButtonEnabled = false, DefaultButton = ContentDialogButton.Close,
            };
            confirm.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = confirm.Text == info.Host;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || confirm.Text != info.Host ||
                !await ConfirmRouteCredentialsAsync(info) || _windowClosing) return;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            _launchCancellation = timeout;
            var execution = ExecuteLaunchCommandAsync(info, command, timeout.Token);
            _launchExecution = execution;
            var (title, output) = await execution;
            if (!_windowClosing)
                await ShowLaunchDialogAsync(title, output.Length <= 16384 ? output : output[..16384] + "…");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
        {
            _launchCancellation = null;
            if (!_windowClosing)
                await ShowLaunchDialogAsync("Sutty", Loc.T(
                    "명령 파일을 읽거나 실행하지 못했습니다. 원격 상태를 확인하세요.",
                    "Could not read or complete the command. Check the remote state before retrying."));
        }
        finally
        {
            _launchCancellation = null;
            _launchExecution = null;
        }
    }

    private async Task<(string Title, string Output)> ExecuteLaunchCommandAsync(SshConnectionInfo info, string command, CancellationToken ct)
    {
        ConfigureSshPrompts(info);
        var session = _sessions.Create(info);
        string output, title;
        try
        {
            await session.ConnectAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (session.State != SessionState.Connected)
                throw new InvalidOperationException("SSH connection failed.");
            var result = await session.ExecuteCommandAsync(command, ct);
            title = result.Succeeded ? Loc.T("실행 완료", "Command completed") : Loc.T("실행 실패", "Command failed");
            output = $"Exit {result.ExitCode?.ToString() ?? result.ExitSignal ?? "?"}\n{result.CombinedOutput}";
        }
        finally { await _sessions.CloseAsync(session); }
        return (title, output);
    }
}
