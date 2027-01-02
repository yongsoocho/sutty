using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using sutty.Core.Diagnostics;
using sutty.Core.Models;
using sutty.Core.Sessions;
using sutty.Core.Security;
using sutty.Core.Terminal;
using sutty.Setting;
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


    private static int LaunchResultCode(InteractiveLaunchResult result) => result switch
    {
        InteractiveLaunchResult.Ready => LaunchExit.Success,
        InteractiveLaunchResult.Cancelled => LaunchExit.Cancelled,
        InteractiveLaunchResult.TerminalFailed => LaunchExit.TerminalFailure,
        _ => LaunchExit.Connection,
    };

    // Settles one request's result when its tab or the window goes away.
    private static void EndInteractiveLaunch(LaunchRun run)
    {
        if (run.Interactive is not { } launch)
        {
            if (run.Connect is { } pending)
            {
                run.ExitCode = LaunchExit.Cancelled;
                pending.Cancel();
            }
            return;
        }
        // Open followed immediately by EOF may have both callbacks queued while
        // ConnectAsync still awaits the optional SFTP handshake.
        launch.Cancel();
        run.ExitCode = LaunchResultCode(launch.Completion.Result);
        run.Connect?.Cancel();
        run.Interactive = null;
    }

    private async Task<InteractiveLaunchResult> ConnectInteractiveAsync(ISshSession session, InteractiveLaunch launch)
    {
        using var connect = new CancellationTokenSource();
        var run = _openingRun;
        if (run != null) run.Connect = connect;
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
            LaunchExitCode = LaunchResultCode(result);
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
        finally { if (run != null) run.Connect = null; }
    }

    private CancellationTokenSource? _launchCancellation;
    private Task? _launchExecution;

    /// <summary>
    /// Opens one Telnet tab for a validated launch target. Nothing touches the network
    /// before the plaintext warning is accepted. The connection belongs to its tab
    /// alone: no SSH session, SFTP channel or tunnel is created and nothing is typed
    /// on the user's behalf, including the optional username hint.
    /// </summary>
    private async Task OpenTelnetLaunchAsync(sutty.Command.TelnetLaunchTarget target)
    {
        // The result belongs to this request alone, also after later requests start.
        var run = _openingRun;
        void Exit(int code)
        {
            if (run != null) run.ExitCode = code;
            else Environment.ExitCode = code;
        }

        Exit(LaunchExit.Cancelled);
        var endpoint = TelnetEndpoint(target.Host, target.Port);
        if (!await ConfirmTelnetPlaintextAsync(endpoint) || _windowClosing) return;

        var terminal = new TelnetTerminal(target.Host, target.Port);
        var opened = false;
        terminal.TerminalStateChanged += (_, state) =>
        {
            // The exit code reports whether the session was reached. A later remote
            // close is the normal end of a session that did open.
            if (state == TerminalState.Open)
            {
                opened = true;
                Exit(LaunchExit.Success);
            }
            else if (state == TerminalState.Failed && !opened)
                Exit(LaunchExit.Connection);
            // Closed before it ever opened: the user closed the tab while it was connecting.
            else if (state == TerminalState.Closed && !opened)
                Exit(LaunchExit.Cancelled);
        };
        Exit(LaunchExit.Connection);
        await OpenLocalTerminalTabAsync(
            createView: () => new LocalTerminalView(terminal, endpoint,
                new SshConnectionInfo { IsTelnet = true, Host = target.Host, Port = target.Port }), launchOwned: true);

        // A connection that never opened ends its request now: refused or timed out is
        // 6, closed while connecting is 3. The tab stays as an ordinary tab so the user
        // can see what happened. Nothing reconnects on its own.
        if (!opened && run?.Tab is { } tab && _launchRuns.Remove(tab))
            run.Complete();
    }

    private static string TelnetEndpoint(string host, int port) => (host.Contains(':') ? $"[{host}]" : host) + ":" + port;

    /// <summary>
    /// Opens Telnet from the connection form, a saved host, the history or a reconnect. As for SSH, the
    /// host is saved only after it was reached, and only when the user asked for it.
    /// </summary>
    private async Task OpenTelnetTabAsync(SshConnectionInfo info, LocalTerminalView? reconnectOf = null)
    {
        TelnetTerminal terminal;
        try { terminal = new TelnetTerminal(info.Host, info.Port); }
        catch (ArgumentException)
        {
            await ShowConnectionDialogAsync(new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = Loc.T("주소 확인", "Check the address"),
                Content = Loc.T("호스트 이름이나 IP 주소, 포트를 확인하세요.", "Check the host name or IP address and the port."),
                CloseButtonText = Loc.T("닫기", "Close"),
            });
            return;
        }
        var endpoint = TelnetEndpoint(info.Host, info.Port);
        if (!await ConfirmTelnetPlaintextAsync(endpoint) || _windowClosing) return;

        var opened = false;
        terminal.TerminalStateChanged += (_, state) => opened |= state == TerminalState.Open;
        var timer = Stopwatch.StartNew();
        if (!await OpenLocalTerminalTabAsync(createView: () => new LocalTerminalView(terminal, endpoint, info))) return;
        timer.Stop();
        try
        {
            if (opened)
            {
                if (info.SaveProfile)
                {
                    // An SSH host that becomes a Telnet host leaves its credential behind.
                    var credential = string.IsNullOrWhiteSpace(info.SavedHostId) ? null
                        : sutty.Command.HostProfileStore.GetById(info.SavedHostId)?.CredentialId;
                    info.SavedHostId = sutty.Command.HostProfileStore.Save(new sutty.Command.HostProfileDraft
                    {
                        LaunchKind = sutty.Command.HostProfileStore.TelnetKind,
                        DisplayName = string.IsNullOrWhiteSpace(info.DisplayName) ? info.Host : info.DisplayName,
                        Host = info.Host, Port = info.Port, Tags = info.Tags, GroupName = info.GroupName,
                        Environment = info.Environment, IsFavorite = info.IsFavorite,
                    }, info.SavedHostId).Id;
                    if (!string.IsNullOrWhiteSpace(credential)) LocalCredentialVault.Default.Delete(credential);
                }
                if (!string.IsNullOrWhiteSpace(info.SavedHostId)) sutty.Command.HostProfileStore.MarkConnected(info.SavedHostId);
                _homeDashboard?.RememberConnected(info);
            }
            sutty.Command.HostHistoryStore.Append(
                string.IsNullOrWhiteSpace(info.DisplayName) ? info.Host : info.DisplayName, info.Host, port: info.Port, tags: info.Tags,
                outcome: opened ? "Success" : "Failed", durationMilliseconds: timer.ElapsedMilliseconds,
                profileId: info.SavedHostId, telnet: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            InvalidOperationException or Microsoft.Data.Sqlite.SqliteException or
            System.Security.Cryptography.CryptographicException or System.ComponentModel.Win32Exception)
        {
            Debug.WriteLine($"Telnet host was not recorded: {error.GetType().Name}");
            await ShowConnectionDialogAsync(new ContentDialog
            {
                XamlRoot = Content.XamlRoot,
                Title = Loc.T("호스트 저장 실패", "Could not save host"),
                Content = Loc.T("저장 호스트나 접속 기록을 남기지 못했습니다. 연결은 그대로입니다.",
                    "The saved host or the history could not be written. The connection is not affected."),
                CloseButtonText = Loc.T("닫기", "Close"),
            });
        }
        foreach (var panel in _hostPanels) panel.RefreshFromStore();
        // A tab that never connected shows nothing worth keeping once the server is reached.
        if (opened && reconnectOf is { WasConnected: false } &&
            OpenTabs.FirstOrDefault(tab => ReferenceEquals(tab.DataContext, reconnectOf)) is { } failedTab)
            await CloseShellTabAsync(failedTab, automatic: false);
    }

    private Task ReconnectTelnetAsync(LocalTerminalView view) => view.TelnetConnection is not { } info
        ? Task.CompletedTask
        : OpenTelnetTabAsync(new SshConnectionInfo
        {
            IsTelnet = true, Host = info.Host, Port = info.Port, DisplayName = info.DisplayName,
            Tags = [.. info.Tags], SavedHostId = info.SavedHostId, TerminalEncoding = view.EncodingName,
        }, view);

    private async Task<bool> ConfirmTelnetPlaintextAsync(string endpoint)
    {
        if (SettingsService.Current.TelnetPlaintextAcknowledged) return true;
        var dialog = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = Loc.T("Telnet은 암호화되지 않습니다", "Telnet is not encrypted"),
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = endpoint + "\n\n" + Loc.T(
                    "Telnet은 입력한 사용자 이름과 비밀번호를 포함한 모든 내용을 네트워크에 평문으로 보냅니다. 같은 경로에 있는 누구나 읽거나 바꿀 수 있습니다. 신뢰하는 네트워크에서만 사용하세요.\n\n계속하면 이 안내는 다시 표시되지 않습니다.",
                    "Telnet sends everything in plaintext, including any username and password you type. Anyone on the path can read or change it. Use it only on a network you trust.\n\nIf you continue, this notice is not shown again."),
            },
            PrimaryButtonText = Loc.T("이해했으며 연결", "I understand, connect"),
            CloseButtonText = Loc.T("취소", "Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await ShowConnectionDialogAsync(dialog) != ContentDialogResult.Primary) return false;
        SettingsService.Current.TelnetPlaintextAcknowledged = true;
        // A failed save only means the warning appears again next time.
        SettingsService.Save();
        return true;
    }

    private void ConfigureSshPrompts(SshConnectionInfo info, bool launchOwned, Action<bool>? onDeclined = null)
    {
        // A declined trust or MFA prompt is reported as a failed handshake by SSH.NET.
        // Preserve the caller's cancellation before the transport unwinds.
        var run = launchOwned ? _openingRun : null;
        void RecordDecline(bool hostKey)
        {
            onDeclined?.Invoke(hostKey);
            if (!launchOwned) return;
            if (run?.Interactive is { } launch) launch.Cancel();
            else if (run != null) run.ExitCode = LaunchExit.Cancelled;
            else Environment.ExitCode = LaunchExit.Cancelled;
        }

        info.HostKeyPromptAsync ??= async (verification, ct) =>
        {
            var decision = await DispatchPromptToUiAsync(() => PromptUnknownHostKeyAsync(verification, ct), ct);
            if (decision == HostKeyDecision.Cancel) RecordDecline(hostKey: true);
            return decision;
        };
        info.HostKeyRotationPromptAsync ??= async (verification, ct) =>
        {
            var decision = await DispatchPromptToUiAsync(() => PromptChangedHostKeyRotationAsync(verification, ct), ct);
            if (!decision.Confirmed) RecordDecline(hostKey: true);
            return decision;
        };
        info.KeyboardInteractivePromptAsync ??= async (challenge, ct) =>
        {
            var replies = await PromptKeyboardInteractiveAsync(challenge, ct);
            if (replies is null) RecordDecline(hostKey: false);
            return replies;
        };
    }

    private async Task RunLaunchFileAsync(SshConnectionInfo info, string path)
    {
        // Only the snapshot reviewed here can reach exec. Never paste into a shell,
        // resolve the selected tab, persist the text or retry after a disconnect.
        try
        {
            LaunchExitCode = LaunchExit.Connection;
            SshConnectionPreflightValidator.Validate(info);
            LaunchExitCode = LaunchExit.FileError;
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

            LaunchExitCode = LaunchExit.Cancelled;
            var confirm = new TextBox { Header = Loc.T("확인하려면 호스트 이름 입력", "Type the host name to confirm") };
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new TextBlock { Text = $"{info.Username}@{info.Host}:{info.Port}", TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBox { AcceptsReturn = true, Text = command, IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap, MaxHeight = 260 });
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
            if (await ShowConnectionDialogAsync(dialog) != ContentDialogResult.Primary || confirm.Text != info.Host ||
                !await ConfirmRouteCredentialsAsync(info) || _windowClosing) return;

            // The time limit covers connecting only. The command runs until it ends, the
            // connection is lost or the window is closed (R11).
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            LaunchExitCode = LaunchExit.Connection;
            _launchCancellation = cancellation;
            var execution = ExecuteLaunchCommandAsync(info, command, cancellation);
            _launchExecution = execution;
            var (title, output, succeeded) = await execution;
            if (_windowClosing) return;
            LaunchExitCode = succeeded ? LaunchExit.Success : LaunchExit.RemoteFailure;
            await ShowLaunchDialogAsync(title, output.Length <= 16384 ? output : output[..16384] + "…");
        }
        catch (Exception error) when (error is not OutOfMemoryException and not AccessViolationException)
        {
            if (_launchCancellation?.IsCancellationRequested == true)
                LaunchExitCode = _windowClosing ? LaunchExit.Cancelled : LaunchExit.Timeout;
            else if (error is OperationCanceledException)
                LaunchExitCode = LaunchExit.Cancelled;
            _launchCancellation = null;
            if (!_windowClosing && LaunchExitCode != LaunchExit.Cancelled)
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

    private async Task<(string Title, string Output, bool Succeeded)> ExecuteLaunchCommandAsync(SshConnectionInfo info, string command, CancellationTokenSource cancellation)
    {
        var ct = cancellation.Token;
        ConfigureSshPrompts(info, launchOwned: true);
        var session = _sessions.Create(info);
        string output, title;
        bool succeeded;
        try
        {
            await session.ConnectAsync(ct);
            cancellation.CancelAfter(Timeout.InfiniteTimeSpan);
            ct.ThrowIfCancellationRequested();
            if (session.State != SessionState.Connected)
                throw new InvalidOperationException("SSH connection failed.");
            LaunchExitCode = LaunchExit.RemoteFailure;
            var result = await session.ExecuteCommandAsync(command, ct, SettingsService.Current.TerminalEncoding);
            ct.ThrowIfCancellationRequested();
            succeeded = result.Succeeded;
            title = result.Succeeded ? Loc.T("실행 완료", "Command completed") : Loc.T("실행 실패", "Command failed");
            output = $"Exit {result.ExitCode?.ToString() ?? result.ExitSignal ?? "?"}\n{result.CombinedOutput}";
        }
        finally { await _sessions.CloseAsync(session); }
        return (title, output, succeeded);
    }
}
