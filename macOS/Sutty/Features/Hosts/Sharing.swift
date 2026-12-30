import Foundation

/// What an import would do. The user picks a choice for every row before anything is written.
struct ImportPreview {
    enum Kind { case add, change, duplicate, invalid }
    enum Choice: Hashable { case skip, copy, update, add }

    struct HostRow: Identifiable {
        let id = UUID()
        var host: HostProfile
        var sourceID: String?
        var existing: HostProfile?
        var kind = Kind.add
        var choice = Choice.skip
        var detail = ""
        var isShared = false
    }

    struct CommandRow: Identifiable {
        let id = UUID()
        var name: String
        var text: String
        var existing: SavedCommand?
        var kind = Kind.add
        var choice = Choice.skip
    }

    struct Result: Equatable { var added = 0, updated = 0, skipped = 0, failed = 0 }

    var hosts: [HostRow] = []
    var commands: [CommandRow] = []
    var warnings: [String] = []
}

/// Exports and imports host and command definitions as the JSON file (schemaVersion 1) of Sutty for
/// Windows. The file never holds passwords, key paths, favorites or proxy commands.
struct Sharing {
    static let maximumBytes = 4 * 1024 * 1024
    static let maximumItems = 1000

    private struct File: Codable {
        var schemaVersion = 1
        var hosts: [Host] = []
        var commands: [Command] = []
    }

    private struct Command: Codable { var name = "", commandText = "" }

    private struct Route: Codable, Equatable {
        var type = "Direct", host = "", port = 0, username = "", authMethod = "Password", proxyDns = true, disableDirect = false
    }

    private struct Host: Codable, Equatable {
        var id = "", displayName = "", host = "", port = 22, username = "", authMethod = "Password", authenticationAlias = ""
        var groupName = "", tags: [String] = [], environment = "Unclassified", route = Route(), tunnels: [HostTunnel] = []

        init(_ profile: HostProfile) {
            (id, displayName, host, port) = (profile.id, profile.displayName, profile.host, profile.port)
            (username, authMethod) = (profile.username, profile.authMethod.rawValue)
            (authenticationAlias, groupName) = (profile.authenticationAlias ?? "", profile.groupName)
            (tags, environment, tunnels) = (profile.tags, profile.environment.rawValue, profile.tunnels)
            let route = profile.route
            self.route = Route(type: route.canConnect ? route.type : "Unsupported", host: route.host, port: route.port, username: route.username,
                               authMethod: route.authMethod, proxyDns: route.proxyDns, disableDirect: route.disableDirect)
        }
    }

    let hosts: HostStore
    let commands: CommandLibrary
    static let shared = Sharing(hosts: .shared, commands: .shared)

    // MARK: Export

    static func export(hosts: [HostProfile], commands: [SavedCommand]) throws -> String {
        guard hosts.allSatisfy(\.isSSH) else {
            throw InvalidValue("Telnet hosts and external terminal favorites are local-only and cannot be exported as SSH hosts.")
        }
        guard hosts.count + commands.count <= maximumItems else { throw InvalidValue("Choose at most 1,000 definitions per file.") }
        guard commands.allSatisfy({ isValid($0.name, $0.text) }) else { throw InvalidValue("A command template is too long or invalid.") }
        let file = File(hosts: hosts.sorted { $0.id < $1.id }.map(Host.init),
                        commands: commands.sorted { ($0.name, $0.text) < ($1.name, $1.text) }.map { Command(name: $0.name, commandText: $0.text) })
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        let data = try encoder.encode(file)
        guard data.count <= maximumBytes else { throw InvalidValue("The sharing file exceeds 4 MiB. Select fewer definitions.") }
        return String(decoding: data, as: UTF8.self)
    }

    // MARK: Preview

    func preview(file: URL) throws -> ImportPreview {
        guard try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0 <= Self.maximumBytes else {
            throw InvalidValue("The sharing file exceeds 4 MiB.")
        }
        return try preview(json: Data(contentsOf: file))
    }

    func preview(json data: Data) throws -> ImportPreview {
        guard let root = try JSONSerialization.jsonObject(with: data) as? [String: Any], root["schemaVersion"] as? Int == 1 else {
            throw InvalidValue("Unsupported sharing schema. This app reads schemaVersion 1 only.")
        }
        guard let hosts = root["hosts"] as? [[String: Any]], let commands = root["commands"] as? [[String: Any]],
              hosts.count + commands.count <= Self.maximumItems else {
            throw InvalidValue("The file must contain hosts and commands arrays with at most 1,000 definitions.")
        }
        // An unknown field may carry something the preview could not show.
        func require(_ object: [String: Any], _ names: String) throws {
            guard Set(object.keys).isSubset(of: names.split(separator: " ").map(String.init)) else {
                throw InvalidValue("공유 파일에 허용되지 않은 필드가 있습니다. / The shared file contains an unsupported field.")
            }
        }
        try require(root, "schemaVersion hosts commands")
        var drafts: [(HostProfile, String?)] = []
        for object in hosts {
            try require(object, "id displayName host port username authMethod authenticationAlias groupName tags environment isFavorite route tunnels")
            let route = object["route"] as? [String: Any]
            if let route { try require(route, "type host port username authMethod proxyDns disableDirect") }
            for tunnel in object["tunnels"] as? [[String: Any]] ?? [] {
                try require(tunnel, "type bindHost bindPort destinationHost destinationPort")
            }
            func text(_ key: String, _ standard: String = "") throws -> String {
                guard let value = object[key] else { return standard }
                guard let text = value as? String else { throw InvalidValue("A shared host is invalid.") }
                return text
            }
            var profile = HostProfile()
            profile.displayName = try text("displayName")
            profile.host = try text("host")
            profile.port = object["port"] as? Int ?? (object["port"] == nil ? 22 : 0)
            profile.username = try text("username")
            profile.authenticationAlias = try text("authenticationAlias")
            profile.groupName = try text("groupName")
            profile.tags = object["tags"] as? [String] ?? []
            profile.environment = HostEnvironment(text: try text("environment"))
            guard let method = AuthMethod(rawValue: try text("authMethod", "Password")) else {
                profile.port = 0 // Reported as an invalid row below.
                drafts.append((profile, object["id"] as? String))
                continue
            }
            profile.authMethod = method
            if let route, let type = route["type"] as? String, !type.isEmpty {
                let json = try JSONSerialization.data(withJSONObject: route)
                profile.route = HostRoute.read(String(decoding: json, as: UTF8.self))
            } else {
                profile.route = .invalid(.corrupt)
            }
            if let tunnels = object["tunnels"] as? [[String: Any]] {
                let json = try JSONSerialization.data(withJSONObject: tunnels)
                profile.tunnels = try JSONDecoder().decode([HostTunnel].self, from: json)
            }
            drafts.append((profile, object["id"] as? String))
        }
        let definitions = try commands.map { object in
            try require(object, "name commandText")
            guard let name = object["name"] as? String, let text = object["commandText"] as? String else {
                throw InvalidValue("A command definition is invalid.")
            }
            return Command(name: name, commandText: text)
        }
        return try build(drafts, definitions, warnings: [], isShared: true)
    }

    func preview(_ batch: HostImport) throws -> ImportPreview {
        try build(batch.hosts.map { ($0, nil) }, [], warnings: batch.warnings, isShared: false)
    }

    private func build(_ drafts: [(HostProfile, String?)], _ definitions: [Command], warnings: [String], isShared: Bool) throws -> ImportPreview {
        guard drafts.count <= Self.maximumItems else { throw InvalidValue("Import at most 1,000 hosts at once.") }
        let local = try hosts.all()
        var preview = ImportPreview()
        var identities = Set<String>(), ids = Set<String>()
        for (draft, id) in drafts {
            var row = ImportPreview.HostRow(host: draft, sourceID: id, isShared: isShared)
            row.detail = Self.problem(draft)
            if isShared, !HostProfile.isValid(id: id ?? "") { row.detail = "잘못된 프로필 ID / Invalid profile id" }
            row.existing = (isShared ? local.first { $0.id == id } : nil) ?? local.first { $0.isSSH && $0.identity == draft.identity }
            if row.existing?.isSSH == false {
                row.detail = "Telnet 호스트와 외부 터미널 즐겨찾기는 SSH 정의로 덮어쓸 수 없습니다 / A Telnet host or an external terminal favorite cannot be overwritten by an SSH definition"
            }
            let isNew = identities.insert(draft.identity).inserted
            let isRepeated = !(isShared ? ids.insert(id ?? "").inserted && isNew : isNew)
            if !row.detail.isEmpty {
                row.kind = .invalid
            } else if let existing = row.existing {
                row.kind = Self.isSame(existing, draft) ? .duplicate : .change
                if !Self.isCompatible(existing, draft) {
                    row.detail = "연결 정보/인증 변경 · 로컬 인증 연결 해제 / Connection or authentication changes; local credential binding will be cleared"
                }
            } else if isRepeated {
                row.kind = .duplicate
                row.detail = "파일 내 중복 · 복제로 별도 저장 가능 / Duplicate within file; choose Copy to keep another profile"
            }
            preview.hosts.append(row)
        }
        let saved = definitions.isEmpty ? [] : try commands.saved()
        var names = Set<String>()
        for command in definitions {
            var row = ImportPreview.CommandRow(name: command.name, text: command.commandText)
            row.existing = saved.first { $0.name.lowercased() == command.name.lowercased() }
            row.kind = !Self.isValid(command.name, command.commandText) ? .invalid
                : row.existing.map { $0.text == command.commandText ? .duplicate : .change }
                ?? (names.insert(command.name.lowercased()).inserted ? .add : .duplicate)
            preview.commands.append(row)
        }
        var seen = Set<String>()
        preview.warnings = warnings.filter { seen.insert($0).inserted }
        return preview
    }

    // MARK: Apply

    /// Writes the chosen rows. Every row is checked again, because hosts may have changed since the preview.
    func apply(_ preview: ImportPreview, didUpdateHost: (HostProfile) -> Void = { _ in }) -> ImportPreview.Result {
        var result = ImportPreview.Result()
        func count(_ choice: ImportPreview.Choice, _ body: () throws -> Void) {
            guard choice != .skip else { result.skipped += 1; return }
            do {
                try body()
                if choice == .update { result.updated += 1 } else { result.added += 1 }
            } catch { result.failed += 1 }
        }
        for row in preview.hosts {
            count(row.choice) {
                guard row.kind != .invalid, Self.problem(row.host).isEmpty else { throw InvalidValue("Invalid host definitions cannot be imported.") }
                var draft = row.host
                draft.credentialID = nil
                if row.isShared { (draft.privateKeyPath, draft.route.privateKeyPath) = ("", "") }
                switch row.choice {
                case .update:
                    let (saved, unused) = try hosts.database.transaction { () -> (HostProfile, String?) in
                        guard let previous = row.existing, let current = try hosts.host(previous.id), current.isSSH,
                              current.updated == previous.updated else { throw InvalidValue("The host changed after preview. Preview again.") }
                        draft.isFavorite = current.isFavorite
                        // The file of another program does not know how the user files this host. The warning for production goes by it.
                        if !row.isShared { (draft.environment, draft.tags, draft.groupName) = (current.environment, current.tags, current.groupName) }
                        // A shared host has no key path. Another file of this Mac can name a new key, for which the saved passphrase is not.
                        let hasNewKey = !draft.privateKeyPath.isEmpty && draft.privateKeyPath != current.privateKeyPath
                        if Self.isCompatible(current, draft), !hasNewKey { (draft.credentialID, draft.privateKeyPath) = (current.credentialID, current.privateKeyPath) }
                        if Self.hasSameRoute(current, draft), draft.route.privateKeyPath.isEmpty { draft.route.privateKeyPath = current.route.privateKeyPath }
                        let saved = try hosts.save(draft, id: current.id)
                        return (saved, current.credentialID == draft.credentialID ? nil : current.credentialID)
                    }
                    didUpdateHost(saved)
                    try? hosts.discardCredential(unused)
                case .copy:
                    draft.displayName = Self.copyName(draft.displayName.isEmpty ? draft.host : draft.displayName)
                    try hosts.save(draft)
                case .add:
                    guard row.kind == .add, try !hosts.all().contains(where: { $0.isSSH && $0.identity == draft.identity }) else {
                        throw InvalidValue("A matching host now exists. Preview again.")
                    }
                    if row.isShared, let id = row.sourceID {
                        guard try hosts.host(id) == nil else { throw InvalidValue("A profile id is no longer available. Preview again.") }
                        try hosts.save(draft, id: id)
                    } else {
                        try hosts.save(draft)
                    }
                case .skip: break
                }
            }
        }
        for row in preview.commands {
            count(row.choice) {
                guard row.kind != .invalid, Self.isValid(row.name, row.text) else { throw InvalidValue("Invalid command definition.") }
                let saved = try commands.saved()
                switch row.choice {
                case .update:
                    guard let old = row.existing, let current = saved.first(where: { $0.id == old.id }), current.name == old.name,
                          current.text == old.text else { throw InvalidValue("The command changed after preview.") }
                    try commands.update(old.id, name: row.name, text: row.text)
                case .copy:
                    try commands.add(name: Self.copyName(row.name), text: row.text)
                case .add:
                    guard row.kind == .add, !saved.contains(where: { $0.name.lowercased() == row.name.lowercased() }) else {
                        throw InvalidValue("A matching command now exists.")
                    }
                    try commands.add(name: row.name, text: row.text)
                case .skip: break
                }
            }
        }
        return result
    }

    // MARK: Rules

    private static func problem(_ host: HostProfile) -> String {
        if !host.isSSH || !host.launchCommand.isEmpty {
            return "외부 명령은 이 Mac에서 직접 저장하세요 / Save external commands locally on this Mac"
        }
        guard host.route.canConnect, HostRoute.Kind(text: host.route.type) != nil else {
            return "경로 미지원/손상 · 직접 연결로 우회하지 않음 / Unsupported or invalid route; direct fallback is blocked"
        }
        if host.route.kind == .command {
            return "ProxyCommand 차단 · 검토 후 이 Mac에서 호스트를 직접 구성하세요 / ProxyCommand blocked; review and configure this host locally"
        }
        guard (1...65_535).contains(host.port), host.route.kind != .jump || AuthMethod(rawValue: host.route.authMethod) != nil else {
            return "포트 또는 인증 방법 오류 / Invalid port or authentication method"
        }
        guard host.tags.count <= 16, host.tunnels.count <= 32, host.tags.allSatisfy({ $0.count <= 32 && !$0.hasControlCharacters }),
              host.tunnels.allSatisfy({ HostTunnel.Kind(rawValue: $0.type) != nil }) else {
            return "태그 또는 터널 정의 오류 / Invalid tags or tunnel definitions"
        }
        return (try? host.normalized()) == nil ? "호스트 필드 또는 경로 오류 / Invalid host fields or route" : ""
    }

    private static func isValid(_ name: String, _ text: String) -> Bool {
        !name.trimmed.isEmpty && name.count <= 128 && !name.hasControlCharacters && !text.trimmed.isEmpty && text.count <= 65_536
            && !text.contains("\0")
    }

    private static func hasSameRoute(_ old: HostProfile, _ new: HostProfile) -> Bool {
        let (a, b) = (old.route, new.route)
        return a.type == b.type && a.host.lowercased() == b.host.lowercased() && a.port == b.port && a.username == b.username
            && a.authMethod == b.authMethod
    }

    /// The saved sign-in may stay only when the server, account, method and route are the same.
    private static func isCompatible(_ old: HostProfile, _ new: HostProfile) -> Bool {
        let alias = new.authenticationAlias ?? ""
        return old.identity == new.identity && old.authMethod == new.authMethod && hasSameRoute(old, new)
            && (alias.trimmed.isEmpty || alias == old.authenticationAlias)
    }

    private static func isSame(_ old: HostProfile, _ new: HostProfile) -> Bool {
        guard var changed = try? new.normalized() else { return false }
        changed.id = old.id
        return Host(old) == Host(changed)
    }

    private static func copyName(_ name: String) -> String { name.prefix(120) + " (copy)" }
}
