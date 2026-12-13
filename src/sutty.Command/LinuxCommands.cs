namespace sutty.Command;

/// <summary>Negative IDs are stable library identities. Never reuse a retired ID.</summary>
public static class LinuxCommands
{
    public const long CreateVolume = -16;

    internal static readonly (long Id, string Name, string KoreanName, string Text)[] Templates =
    [
        (-1, "Process · Search", "프로세스 검색", "ps -ef | grep -i -- $1"),
        (-2, "Process · Top CPU", "CPU 사용량 상위 프로세스", "ps aux --sort=-%cpu | head -n 16"),
        (-3, "Process · Top memory", "메모리 사용량 상위 프로세스", "ps aux --sort=-%mem | head -n 16"),
        (-4, "System · Uptime", "가동 시간과 부하", "uptime"),
        (-5, "System · Memory", "메모리 사용량", "free -h"),
        (-6, "System · Kernel", "커널 정보", "uname -a"),
        (-7, "Storage · Disk space", "파일시스템 용량", "df -hT"),
        (-8, "Storage · Inodes", "아이노드 사용량", "df -ih"),
        (-9, "Storage · Directory size", "디렉터리 용량", "du -sh -- $1"),
        (-10, "Storage · Block devices", "블록 장치 목록", "lsblk -f"),
        (-11, "Storage · Mounts", "마운트 목록", "findmnt"),
        (-12, "LVM · Physical volumes", "LVM · 물리 볼륨", "pvs"),
        (-13, "LVM · Volume groups", "LVM · 볼륨 그룹", "vgs"),
        (-14, "LVM · Logical volumes", "LVM · 논리 볼륨", "lvs -a -o +devices"),
        (-15, "LVM · Volume details", "LVM · 볼륨 상세", "lvdisplay"),
        (CreateVolume, "LVM · Create LV (name, size, VG)", "LVM · 논리 볼륨 생성 (이름, 크기, VG)", "lvcreate -n $1 -L $2 $3"),
        (-17, "Network · Addresses", "네트워크 주소", "ip -br addr"),
        (-18, "Network · Routes", "라우팅 테이블", "ip route"),
        (-19, "Network · Listening ports", "열린 포트", "ss -lntup"),
        (-20, "Network · DNS lookup", "호스트 주소 조회", "getent -- hosts $1"),
        (-21, "Service · Failed units", "실패한 서비스", "systemctl --failed --no-pager"),
        (-22, "Service · Status", "서비스 상태", "systemctl status --no-pager -- $1"),
        (-23, "Logs · Service", "서비스 로그", "journalctl --no-pager -n 100 -u $1"),
        (-24, "Logs · Boot errors", "부팅 이후 오류", "journalctl --no-pager -b -p err -n 100"),
        (-25, "Logs · Last 100 lines", "로그 마지막 100줄", "tail -n 100 -- $1"),
        (-26, "System · Users", "접속 사용자", "w"),
        (-27, "System · I/O and CPU", "CPU 및 입출력 통계", "vmstat 1 5"),
        (-28, "System · OS release", "OS 버전", "cat /etc/os-release")
    ];

    public static bool TryExpand(CommandTemplate template, IReadOnlyDictionary<int, string> values, out string command)
    {
        command = "";
        var args = new Dictionary<int, string>();
        foreach (var number in CommandTemplateExpansion.GetParameterNumbers(template.CommandText))
        {
            if (!values.TryGetValue(number, out var value) || string.IsNullOrWhiteSpace(value) ||
                value.Any(char.IsControl)) return false;
            if (template.Id == CreateVolume && value.StartsWith('-')) return false;
            args[number] = "'" + value.Replace("'", "'\\''") + "'";
        }
        command = CommandTemplateExpansion.Expand(template.CommandText, args);
        return true;
    }
}
