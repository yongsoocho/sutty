import Foundation

struct SavedCommand: Identifiable, Equatable {
    /// Below zero for a command that comes with Sutty.
    let id: Int
    var name: String
    var text: String
    var uses = 0
    var isBuiltIn: Bool { id < 0 }

    /// The numbers of $1, $2 and so on.
    var parameters: [Int] {
        Set(text.matches(of: #/\$([0-9]+)/#).compactMap { Int($0.1) }).sorted()
    }

    func filled(_ values: [Int: String]) -> String {
        text.replacing(#/\$([0-9]+)/#) { match in Int(match.1).flatMap { values[$0] } ?? String(match.0) }
    }

    /// Built-in commands take each value as one quoted word, so a value cannot add a command.
    /// Nil when a value is missing or could be read as an option.
    func filledSafely(_ values: [Int: String]) -> String? {
        guard isBuiltIn else { return filled(values) }
        var quoted: [Int: String] = [:]
        for number in parameters {
            guard let value = values[number], !value.trimmed.isEmpty, !value.hasControlCharacters,
                  !(id == CommandLibrary.createVolume && value.hasPrefix("-")) else { return nil }
            quoted[number] = Shell.quote(value)
        }
        return filled(quoted)
    }
}

enum Shell {
    static func quote(_ text: String) -> String { "'" + text.replacingOccurrences(of: "'", with: "'\\''") + "'" }
}

struct CommandLibrary {
    static let shared = CommandLibrary(database: .shared)
    static let createVolume = -16

    let database: Database

    /// Ids stay the same for ever; one that is retired is never used again.
    static let builtIn: [(id: Int, name: String, korean: String, text: String)] = [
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
        (createVolume, "LVM · Create LV (name, size, VG)", "LVM · 논리 볼륨 생성 (이름, 크기, VG)", "lvcreate -n $1 -L $2 $3"),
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
        (-28, "System · OS release", "OS 버전", "cat /etc/os-release"),
    ]

    /// The user's own commands.
    func saved() throws -> [SavedCommand] {
        try database.query("SELECT id, name, command_text, usage_count FROM commands ORDER BY usage_count DESC, name COLLATE NOCASE") {
            SavedCommand(id: $0.integer(0), name: $0.text(1), text: $0.text(2), uses: $0.integer(3))
        }
    }

    /// The user's commands and the built-in ones that were not removed, most used first.
    func all(korean: Bool) throws -> [SavedCommand] {
        var items = try saved()
        var texts = Set(items.map { $0.text.trimmed })
        let preferences = try database.query("SELECT id, dismissed, usage_count FROM linux_command_preferences") {
            ($0.integer(0), (isRemoved: $0.integer(1) != 0, uses: $0.integer(2)))
        }
        let byID = Dictionary(uniqueKeysWithValues: preferences)
        for command in Self.builtIn where byID[command.id]?.isRemoved != true && texts.insert(command.text).inserted {
            items.append(SavedCommand(id: command.id, name: korean ? command.korean : command.name, text: command.text,
                                      uses: byID[command.id]?.uses ?? 0))
        }
        return items.enumerated().sorted { ($1.element.uses, $0.offset) < ($0.element.uses, $1.offset) }.map(\.element)
    }

    func add(name: String, text: String) throws {
        try database.run("INSERT INTO commands (name, command_text, created_at) VALUES (?,?,?)",
                         [.text(name), .text(text), .text(Database.text(.now))])
        StoreChange.post(StoreChange.commands)
    }

    func update(_ id: Int, name: String, text: String) throws {
        guard try database.run("UPDATE commands SET name = ?, command_text = ? WHERE id = ?", [.text(name), .text(text), .integer(id)]) == 1 else {
            throw InvalidValue("The command no longer exists.")
        }
        StoreChange.post(StoreChange.commands)
    }

    func delete(_ id: Int) throws {
        try database.run(id < 0
            ? "INSERT INTO linux_command_preferences(id, dismissed) VALUES (?, 1) ON CONFLICT(id) DO UPDATE SET dismissed = 1"
            : "DELETE FROM commands WHERE id = ?", [.integer(id)])
        StoreChange.post(StoreChange.commands)
    }

    func countUse(_ id: Int) throws {
        if id < 0 {
            try database.run("""
            INSERT INTO linux_command_preferences(id, usage_count) VALUES (?, 1) ON CONFLICT(id) DO UPDATE SET usage_count = usage_count + 1
            """, [.integer(id)])
        } else {
            try database.run("UPDATE commands SET usage_count = usage_count + 1, last_used_at = ? WHERE id = ?",
                             [.text(Database.text(.now)), .integer(id)])
        }
        StoreChange.post(StoreChange.commands)
    }
}
