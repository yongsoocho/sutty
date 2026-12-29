using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using sutty.Command;
using sutty.Core.Commands;
using sutty.Core.Sessions;
using sutty.Core.Sftp;
using sutty.Core.Terminal;
using sutty.UI.Helpers;
using sutty.UI.Views;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace sutty.UI.ViewModels;

/// <summary>
/// Multi command 3×3 그리드의 슬롯 하나.
/// 세션이 있으면 사용자가 체크박스로 브로드캐스트 대상 여부를 명시하고, 없으면 빈 칸.
/// LastOutput에 마지막 브로드캐스트 결과가 작게 표시된다.
/// </summary>
public sealed class MultiSlotVm : ObservableObject
{
    // XAML 타입 생성기가 init 접근자를 지원하지 않아 set 사용 (생성 후 바꾸지 말 것)
    public SessionView? View { get; set; }
    public LocalTerminalView? LocalView { get; set; }

    private bool _isSelected;
    /// <summary>체크된 세션에만 명령이 전송된다. 새 대상은 안전을 위해 선택하지 않는다.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, CanBroadcast && value);
    }

    private string _lastOutput = "";
    /// <summary>이 세션에서 실행한 마지막 브로드캐스트 명령의 출력.</summary>
    public string LastOutput
    {
        get => _lastOutput;
        set => SetProperty(ref _lastOutput, value);
    }

    private string _resultText = "";
    /// <summary>Last command outcome, for example "exit 0" or "failed".</summary>
    public string ResultText
    {
        get => _resultText;
        set => SetProperty(ref _resultText, value);
    }

    public bool HasSession => View is not null || LocalView is not null;
    public bool IsEmpty => !HasSession;
    public bool CanBroadcast => LocalView is not { AllowsBroadcast: false } && BroadcastCommandExecution.CanSelectTarget(
        View?.Session.State, LocalView?.Terminal.TerminalState);
    public BroadcastCommandMode ExecutionMode => LocalView is not null
        ? BroadcastCommandMode.TerminalInput : BroadcastCommandMode.SshExec;

    public string ExecutionModeText => View is not null
        ? Loc.T("Sutty SSH · 독립 exec 실행", "Sutty SSH · independent exec")
        : HasSession
            ? Loc.T("터미널 입력 · 실행 전 별도 승인", "Terminal input · requires separate approval")
            : "";

    public string SelectionHelp => CanBroadcast && LocalView is not null
        ? Loc.T("선택할 수 있습니다. 실행 시 전경 프로그램으로 문자열·Enter와 출력 표시자를 보냅니다. 셸 프롬프트를 직접 확인하고 별도로 승인해야 합니다.",
            "Selectable. Execution sends text, Enter, and output markers to the foreground program. Check the shell prompt yourself and explicitly approve terminal input.")
        : CanBroadcast
        ? Loc.T("독립 SSH 명령 실행 · 터미널의 cd·환경변수·sudo 상태를 공유하지 않습니다.",
            "Independent SSH execution · terminal cd, environment and sudo state are not shared.")
        : LocalView is { AllowsBroadcast: false }
            ? Loc.T("Telnet 탭에는 명령 일괄 전송을 사용할 수 없습니다.", "Batch commands are unavailable on Telnet tabs.")
        : View is not null
            ? Loc.T("원래 Sutty SSH 호스트에 연결한 뒤 선택하세요.", "Connect the original Sutty SSH host before selecting it.")
            : Loc.T("실행 중인 터미널 탭을 선택하세요.", "Select a running terminal tab.");

    public string Title => View?.Session.Info.Title
        ?? LocalView?.DisplayTitle ?? "";

    private string _tabSuffix = "";
    public string TabSuffix
    {
        get => _tabSuffix;
        internal set => SetProperty(ref _tabSuffix, value);
    }
    public string DisplayTitle => Title + TabSuffix;

    public string HostText => View is not null
        ? $"{View.Session.Info.Username}@{View.Session.Info.Host}:{View.Session.Info.Port}"
        : LocalView?.ConnectionIdentity ?? "";

    public string StateText => View is not null
        ? View.Session.State switch
        {
            SessionState.Connecting => Loc.T("연결 중…", "connecting…"),
            SessionState.Connected => Loc.T("연결됨", "connected"),
            SessionState.Disconnecting => Loc.T("연결 종료 중…", "disconnecting…"),
            SessionState.Disconnected => Loc.T("연결 끊김", "disconnected"),
            SessionState.Failed => Loc.T("실패", "failed"),
            _ => Loc.T("준비", "ready"),
        }
        : LocalView?.Terminal.TerminalState switch
        {
            TerminalState.Opening => Loc.T("시작 중…", "starting…"),
            TerminalState.Open => Loc.T("로컬 · 실행 중", "local · running"),
            TerminalState.Failed => Loc.T("로컬 · 실패", "local · failed"),
            TerminalState.Closed => Loc.T("로컬 · 닫힘", "local · closed"),
            _ => "",
        };

    public Brush? StateBrush => IsEmpty
        ? null
        : (Brush)Application.Current.Resources[View is not null
            ? View.Session.State switch
            {
                SessionState.Connected => "StatusGreen",
                SessionState.Connecting or SessionState.Disconnecting => "StatusAmber",
                SessionState.Failed => "StatusRed",
                _ => "StatusIdle",
            }
            : LocalView!.Terminal.TerminalState switch
            {
                TerminalState.Open => "StatusGreen",
                TerminalState.Opening => "StatusAmber",
                TerminalState.Failed => "StatusRed",
                _ => "StatusIdle",
            }];

    public object? SessionKey => (object?)View ?? LocalView;

    /// <summary>Refresh computed labels when a retained card is shown again.</summary>
    public void RefreshSessionDetails()
    {
        if (!CanBroadcast) IsSelected = false;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(HostText));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(CanBroadcast));
        OnPropertyChanged(nameof(ExecutionModeText));
        OnPropertyChanged(nameof(ExecutionMode));
        OnPropertyChanged(nameof(SelectionHelp));
    }

    public bool CanUseSftp => View?.Session is
    {
        State: SessionState.Connected,
        SftpState: SftpConnectionState.Ready,
    };

    public string SftpPersistenceId => View is null
        ? ""
        : !string.IsNullOrWhiteSpace(View.Session.Info.SavedHostId)
            ? $"profile:{View.Session.Info.SavedHostId}"
            : $"endpoint:{View.Session.Info.Username.Trim().ToLowerInvariant()}@" +
              $"{View.Session.Info.Host.Trim().ToLowerInvariant()}:{View.Session.Info.Port}";

    public MultiSftpTarget? CreateSftpTarget(string remoteDirectory) => CanUseSftp
        ? new MultiSftpTarget(
            View!.Session.Id.ToString("N"),
            $"{Title} · {HostText}",
            View.Session.Sftp,
            remoteDirectory)
        {
            PersistenceId = SftpPersistenceId,
        }
        : null;

    public Task<CommandExecutionResult> ExecuteAsync(
        string command,
        CancellationToken cancellationToken = default,
        bool terminalInputApproved = false) => CanBroadcast
        ? View is not null
            ? View.Session.ExecuteCommandAsync(command, cancellationToken, View.EncodingName)
            : terminalInputApproved
                ? LocalView!.RunExternalCommandDetailedAsync(command, cancellationToken)
                : Task.FromException<CommandExecutionResult>(
                    new InvalidOperationException("Terminal input requires explicit approval."))
        : Task.FromException<CommandExecutionResult>(
            new InvalidOperationException("Broadcast requires a connected SSH session or running terminal."));

    /// <summary>Also true when the saved host was marked as production after this tab was opened.</summary>
    public bool IsProduction
    {
        get
        {
            if (View?.Session.Info is not { } info) return false;
            if (HostEnvironments.IsProduction(info.Environment, info.Tags)) return true;
            if (string.IsNullOrWhiteSpace(info.SavedHostId)) return false;
            try
            {
                return HostProfileStore.GetById(info.SavedHostId) is { } saved &&
                    HostEnvironments.IsProduction(saved.Environment, saved.Tags);
            }
            catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or
                System.IO.IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
