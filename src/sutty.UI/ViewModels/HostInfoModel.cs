using System;
using System.Collections.Generic;
using System.Linq;
using sutty.Command;

namespace sutty.UI.ViewModels;

/// <summary>
/// History 패널 카드 하나에 표시할 접속 히스토리 (SQLite host_history에서 로드).
/// 비밀번호/passphrase를 제외한 연결 초안과 표시 정보를 가진다.
/// </summary>
public class HostInfoModel
{
    public string LaunchKind { get; set; } = "SuttySsh";
    public string LaunchCommand { get; set; } = "";
    public bool IsTelnet => LaunchKind == HostProfileStore.TelnetKind;
    public bool IsExternalCommand => LaunchKind != "SuttySsh" && !IsTelnet;
    public string ConnectionLabel => IsExternalCommand
        ? Helpers.Loc.T($"외부 터미널 · {LaunchCommand}", $"External terminal · {LaunchCommand}")
        : IsTelnet ? $"Telnet · {Hostname}:{Port}" : Hostname;
    /// <summary>The user and port as well, for the row view.</summary>
    public string FullConnectionLabel => IsExternalCommand || IsTelnet
        ? ConnectionLabel
        : $"{(Username.Length > 0 ? $"{Username}@" : "")}{Hostname}:{Port}";
    /// <summary>Last connection, group and environment, for the row view.</summary>
    public string DetailLabel => string.Join(" · ", new[]
    {
        LastConnectedText,
        GroupName,
        HostEnvironments.Normalize(Environment) switch
        {
            HostEnvironments.Development => Helpers.Loc.T("개발", "Development"),
            HostEnvironments.Staging => Helpers.Loc.T("스테이징", "Staging"),
            HostEnvironments.Production => Helpers.Loc.T("운영", "Production"),
            _ => "",
        },
    }.Where(part => part.Length > 0));
    public long Id { get; set; }
    /// <summary>The exact connection_log row; independent of an optional matching saved profile.</summary>
    public long? HistoryEntryId { get; set; }
    public bool IsHistoryEntry => !IsSavedProfile && HistoryEntryId is > 0;
    public string? ProfileId { get; set; }
    public bool IsSavedProfile { get; set; }
    public string? CredentialId { get; set; }
    public string Alias { get; set; } = "";
    public string Hostname { get; set; } = "";
    public DateTime? LastConnected { get; set; }

    /// <summary>For saved profiles, indicates that the profile is a favorite.</summary>
    public bool IsPinned { get; set; }

    public string Username { get; set; } = "";
    public int Port { get; set; } = 22;
    public string AuthMethod { get; set; } = "Password";
    public string PrivateKeyPath { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public string GroupName { get; set; } = "";
    public string Environment { get; set; } = "Unclassified";
    public string Outcome { get; set; } = "Unknown";
    public string? ErrorCode { get; set; }
    public HostRouteProfile Route { get; set; } = new();
    /// <summary>False for a history entry that does not tell which route it used.</summary>
    public bool IsRouteKnown { get; set; } = true;
    public List<HostTunnelProfile> Tunnels { get; set; } = [];

    /// <summary>상단 고정(TOP) 카드일 때만 채워지는 총 접속 횟수.</summary>
    public int ConnectionCount { get; set; }

    public bool HasCount => ConnectionCount > 0;
    public bool HasTags => IsSavedProfile && Tags.Count > 0;
    public bool HasOutcome => !string.Equals(Outcome, "Unknown", StringComparison.OrdinalIgnoreCase);
    public string CountText => $"{ConnectionCount}×";

    /// <summary>"3 min ago", "2 days ago" 등 사람이 읽기 편한 시간</summary>
    public string LastConnectedText => LastConnected switch
    {
        null => Helpers.Loc.T("접속 기록 없음", "Never connected"),
        DateTime d when (DateTime.Now - d).TotalMinutes < 1 => Helpers.Loc.T("방금", "Just now"),
        DateTime d when (DateTime.Now - d).TotalMinutes < 60 => Helpers.Loc.T(
            $"{(int)(DateTime.Now - d).TotalMinutes}분 전",
            $"{(int)(DateTime.Now - d).TotalMinutes} min ago"),
        DateTime d when (DateTime.Now - d).TotalHours < 24 => Helpers.Loc.T(
            $"{(int)(DateTime.Now - d).TotalHours}시간 전",
            $"{(int)(DateTime.Now - d).TotalHours}h ago"),
        DateTime d when (DateTime.Now - d).TotalDays < 30 => Helpers.Loc.T(
            $"{(int)(DateTime.Now - d).TotalDays}일 전",
            $"{(int)(DateTime.Now - d).TotalDays}d ago"),
        DateTime d => d.ToString("yyyy-MM-dd"),
    };
}
