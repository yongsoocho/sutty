using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Diagnostics;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.Core.Security;
using sutty.Core.Terminal;
using sutty.UI.Helpers;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.Views;

public sealed partial class MainWindow
{
    private static class LaunchExit
    {
        public const int Success = 0;
        public const int Invalid = 2;
        public const int Cancelled = 3;
        public const int Timeout = 4;
        public const int FileError = 5;
        public const int Connection = 6;
        public const int RemoteFailure = 7;
        public const int TerminalFailure = 8;
    }

    private InteractiveLaunch? _interactiveLaunch;
    private CancellationTokenSource? _interactiveConnect;

    private static int LaunchResultCode(InteractiveLaunchResult result) => result switch
    {
        InteractiveLaunchResult.Ready => LaunchExit.Success,
        InteractiveLaunchResult.Cancelled => LaunchExit.Cancelled,
        InteractiveLaunchResult.TerminalFailed => LaunchExit.TerminalFailure,
        _ => LaunchExit.Connection,
    };

    private void EndInteractiveLaunch()
    {
        if (_interactiveLaunch is not { } launch)
        {
            if (_interactiveConnect != null)
            {
                Environment.ExitCode = LaunchExit.Cancelled;
                _interactiveConnect.Cancel();
            }
            return;
        }
        // Open followed immediately by EOF may have both callbacks queued while
        // ConnectAsync still awaits the optional SFTP handshake.
        launch.Cancel();
        Environment.ExitCode = LaunchResultCode(launch.Completion.Result);
        _interactiveConnect?.Cancel();
    }

    private async Task<InteractiveLaunchResult> ConnectInteractiveAsync(ISshSession session, InteractiveLaunch launch)
    {
        using var connect = new CancellationTokenSource();
        _interactiveConnect = connect;
        try
        {
            var connection = session.ConnectAsync(connect.Token);
            var startup = launch.WaitAsync(TimeSpan.FromSeconds(30));
            if (await Task.WhenAny(connection, startup) == connection)
            {
                await connection;
                launch.ObserveSession(session.State);
            }
            var result = await startup;
            Environment.ExitCode = LaunchResultCode(result);
            if (result != InteractiveLaunchResult.Ready)
            {
                connect.Cancel();
                // Bound cleanup if a proxy or SFTP subsystem ignores cancellation.
                // Window shutdown will dispose the session independently.
                try { await connection.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException)
                {
                    _ = ObserveCloseOperationAsync(connection);
                    return result;
                }
                return result;
            }
            // Observe teardown without letting a cancelled SFTP handshake replace
            // an already recorded PTY result.
            await connection;
            return result;
        }
        catch (OperationCanceledException)
        {
            launch.Cancel();
            return await launch.Completion;
        }
        catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
        {
            launch.FailConnection();
            Debug.WriteLine($"Interactive launch failed: {error.GetType().Name}");
            return await launch.Completion;
        }
        finally { _interactiveConnect = null; }
    }

    private CancellationTokenSource? _launchCancellation;
    private Task? _launchExecution;

    private void ConfigureSshPrompts(SshConnectionInfo info, bool launchOwned)
    {
        // A declined trust or MFA prompt is reported as a failed handshake by SSH.NET.
        // Preserve the caller's cancellation before the transport unwinds.
        void RecordDecline()
        {
            if (!launchOwned) return;
            if (_interactiveLaunch is { } launch) launch.Cancel();
            else Environment.ExitCode = LaunchExit.Cancelled;
        }

        info.HostKeyPromptAsync ??= async (verification, ct) =>
        {
            var decision = await DispatchPromptToUiAsync(() => PromptUnknownHostKeyAsync(verification, ct), ct);
            if (decision == HostKeyDecision.Cancel) RecordDecline();
            return decision;
        };
        info.HostKeyRotationPromptAsync ??= async (verification, ct) =>
        {
            var decision = await DispatchPromptToUiAsync(() => PromptChangedHostKeyRotationAsync(verification, ct), ct);
            if (!decision.Confirmed) RecordDecline();
            return decision;
        };
        info.KeyboardInteractivePromptAsync ??= async (challenge, ct) =>
        {
            var replies = await PromptKeyboardInteractiveAsync(challenge, ct);
            if (replies is null) RecordDecline();
            return replies;
        };
    }

    private async Task RunLaunchFileAsync(SshConnectionInfo info, string path)
    {
        // Only the snapshot reviewed here can reach exec. Never paste into a shell,
        // resolve the selected tab, persist the text or retry after a disconnect.
        try
        {
            Environment.ExitCode = LaunchExit.Connection;
            SshConnectionPreflightValidator.Validate(info);
            Environment.ExitCode = LaunchExit.FileError;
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

            Environment.ExitCode = LaunchExit.Cancelled;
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
            Environment.ExitCode = LaunchExit.Connection;
            _launchCancellation = timeout;
            var execution = ExecuteLaunchCommandAsync(info, command, timeout.Token);
            _launchExecution = execution;
            var (title, output, succeeded) = await execution;
            if (_windowClosing) return;
            Environment.ExitCode = succeeded ? LaunchExit.Success : LaunchExit.RemoteFailure;
            await ShowLaunchDialogAsync(title, output.Length <= 16384 ? output : output[..16384] + "…");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
        {
            if (_launchCancellation?.IsCancellationRequested == true)
                Environment.ExitCode = _windowClosing ? LaunchExit.Cancelled : LaunchExit.Timeout;
            else if (error is OperationCanceledException)
                Environment.ExitCode = LaunchExit.Cancelled;
            _launchCancellation = null;
            if (!_windowClosing && Environment.ExitCode != LaunchExit.Cancelled)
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

    private async Task<(string Title, string Output, bool Succeeded)> ExecuteLaunchCommandAsync(SshConnectionInfo info, string command, CancellationToken ct)
    {
        ConfigureSshPrompts(info, launchOwned: true);
        var session = _sessions.Create(info);
        string output, title;
        bool succeeded;
        try
        {
            await session.ConnectAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (session.State != SessionState.Connected)
                throw new InvalidOperationException("SSH connection failed.");
            Environment.ExitCode = LaunchExit.RemoteFailure;
            var result = await session.ExecuteCommandAsync(command, ct);
            ct.ThrowIfCancellationRequested();
            succeeded = result.Succeeded;
            title = result.Succeeded ? Loc.T("실행 완료", "Command completed") : Loc.T("실행 실패", "Command failed");
            output = $"Exit {result.ExitCode?.ToString() ?? result.ExitSignal ?? "?"}\n{result.CombinedOutput}";
        }
        finally { await _sessions.CloseAsync(session); }
        return (title, output, succeeded);
    }
}
