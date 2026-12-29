import CryptoKit
import Foundation

/// The saved hosts, and for each the user's own choice of route.
struct HostStore {
    static let shared = HostStore(database: .shared)
    static let limit = 10_000

    enum PersonalRoute: Equatable { case profile, direct, bastion(String) }

    let database: Database

    private static let columns = """
    id, display_name, host, port, username, auth_method, private_key_path, tags_json, group_name, environment,
    is_favorite, credential_id, route_json, tunnels_json, created_at_utc, updated_at_utc, last_connected_at_utc,
    authentication_alias, launch_kind, launch_command
    """

    private func read(_ row: Database.Row) -> HostProfile {
        var profile = HostProfile()
        profile.id = row.text(0)
        profile.displayName = row.text(1)
        profile.host = row.text(2)
        profile.port = row.integer(3)
        profile.username = row.text(4)
        profile.authMethod = AuthMethod(text: row.text(5))
        profile.privateKeyPath = row.text(6)
        profile.tags = HostProfile.tags(Self.decode([String].self, row.text(7)) ?? [])
        profile.groupName = row.text(8)
        profile.environment = HostEnvironment(text: row.text(9))
        profile.isFavorite = row.integer(10) != 0
        profile.credentialID = row.optionalText(11)
        profile.route = HostRoute.read(row.text(12))
        profile.tunnels = (try? Self.decode([HostTunnel].self, row.text(13))?.map { try $0.normalized() }) ?? []
        profile.created = row.date(14) ?? .distantPast
        profile.updated = row.date(15) ?? .distantPast
        profile.lastConnected = row.date(16)
        profile.authenticationAlias = row.text(17)
        profile.launchKind = row.text(18)
        profile.launchCommand = row.text(19)
        return profile
    }

    static func decode<Value: Decodable>(_ type: Value.Type, _ json: String) -> Value? {
        try? JSONDecoder().decode(type, from: Data(json.utf8))
    }

    static func encode(_ value: some Encodable) throws -> String {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.sortedKeys, .withoutEscapingSlashes]
        return String(decoding: try encoder.encode(value), as: UTF8.self)
    }

    /// Favorites first, then the ones used last.
    func all(_ search: String = "", limit: Int = HostStore.limit) throws -> [HostProfile] {
        let search = search.trimmed
        let pattern = "%" + ["\\", "%", "_"].reduce(search) { $0.replacingOccurrences(of: $1, with: "\\" + $1) } + "%"
        let fields = ["display_name", "host", "launch_command", "username", "group_name", "tags_json"]
        return try database.query("""
        SELECT \(Self.columns) FROM host_profiles
        WHERE ?1 = '' OR \(fields.map { "\($0) LIKE ?2 ESCAPE '\\'" }.joined(separator: " OR "))
        ORDER BY is_favorite DESC, last_connected_at_utc IS NULL, last_connected_at_utc DESC, display_name COLLATE NOCASE
        LIMIT ?3
        """, [.text(search), .text(pattern), .integer(limit)], read)
    }

    func host(_ id: String) throws -> HostProfile? {
        guard HostProfile.isValid(id: id) else { return nil }
        return try database.query("SELECT \(Self.columns) FROM host_profiles WHERE id = ?", [.text(id)], read).first
    }

    @discardableResult
    func save(_ draft: HostProfile, id existing: String? = nil) throws -> HostProfile {
        var profile = draft
        if draft.authenticationAlias == nil, let existing { profile.authenticationAlias = try host(existing)?.authenticationAlias }
        profile = try profile.normalized()
        if let existing, !HostProfile.isValid(id: existing) {
            throw InvalidValue("The saved-host id contains unsupported characters.")
        }
        let id = existing ?? UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        let now = Database.text(.now)
        try database.transaction {
            let others = try database.query("SELECT COUNT(*) FROM host_profiles WHERE id <> ?", [.text(id)]) { $0.integer(0) }
            guard others[0] < Self.limit else { throw InvalidValue("A maximum of \(Self.limit) saved hosts is supported.") }
            try database.run("""
            INSERT INTO host_profiles (\(Self.columns)) VALUES (?1,?2,?3,?4,?5,?6,?7,?8,?9,?10,?11,?12,?13,?14,?15,?15,NULL,?16,?17,?18)
            ON CONFLICT(id) DO UPDATE SET display_name = excluded.display_name, host = excluded.host, port = excluded.port,
                username = excluded.username, auth_method = excluded.auth_method, private_key_path = excluded.private_key_path,
                tags_json = excluded.tags_json, group_name = excluded.group_name, environment = excluded.environment,
                is_favorite = excluded.is_favorite, credential_id = excluded.credential_id, route_json = excluded.route_json,
                tunnels_json = excluded.tunnels_json, updated_at_utc = excluded.updated_at_utc,
                authentication_alias = excluded.authentication_alias, launch_kind = excluded.launch_kind,
                launch_command = excluded.launch_command
            """, [
                .text(id), .text(profile.displayName), .text(profile.host), .integer(profile.port), .text(profile.username),
                .text(profile.authMethod.rawValue), .text(profile.privateKeyPath), .text(Self.encode(profile.tags)),
                .text(profile.groupName), .text(profile.environment.rawValue), .integer(profile.isFavorite ? 1 : 0),
                Database.Value(profile.credentialID), .text(Self.encode(profile.route)), .text(Self.encode(profile.tunnels)),
                .text(now), .text(profile.authenticationAlias ?? ""), .text(profile.launchKind), .text(profile.launchCommand),
            ])
        }
        StoreChange.post(StoreChange.hosts)
        guard let saved = try host(id) else { throw InvalidValue("The saved host could not be reloaded.") }
        return saved
    }

    /// Copies the settings and key paths, but not the saved password.
    @discardableResult
    func duplicate(_ id: String, name: String) throws -> HostProfile {
        guard var copy = try host(id) else { throw InvalidValue("The saved host no longer exists.") }
        copy.displayName = name
        copy.credentialID = nil
        return try save(copy)
    }

    /// False when the host was changed elsewhere since it was read.
    func organize(_ original: HostProfile, name: String, group: String, tags: [String], environment: HostEnvironment) throws -> Bool {
        let name = try name.clean(128, "display name")
        guard !name.isEmpty else { throw InvalidValue("A display name is required.") }
        let labels = try tags.map { try $0.clean(32, "tag") }.filter { !$0.isEmpty }
        guard HostProfile.tags(labels, limit: .max).count <= 16 else { throw InvalidValue("Choose at most 16 tags.") }
        let changed = try database.run("""
        UPDATE host_profiles SET display_name = ?, group_name = ?, tags_json = ?, environment = ?, updated_at_utc = ?
        WHERE id = ? AND launch_kind IN ('SuttySsh', 'Telnet') AND updated_at_utc = ?
        """, [.text(name), .text(group.clean(64, "group name")), .text(Self.encode(HostProfile.tags(labels))), .text(environment.rawValue),
              .text(Database.text(.now)), .text(original.id), .text(Database.text(original.updated))])
        guard changed == 1 else { return false }
        StoreChange.post(StoreChange.hosts)
        return true
    }

    func setAlias(_ alias: String, for id: String) throws {
        try database.transaction {
            guard var profile = try host(id) else { throw InvalidValue("The saved host no longer exists.") }
            profile.authenticationAlias = alias
            try save(profile, id: id)
        }
    }

    /// Saves a host together with its sign-in. Both happen in one transaction, as in `discardCredential`, so no other
    /// window can take the sign-in for an unused one before the host refers to it.
    /// - Parameter secret: Nil forgets what is stored. An empty one, for which nothing was typed, keeps it.
    func save(_ draft: HostProfile, id: String?, secret: CredentialSecret?, in vault: CredentialVault = .hosts) throws -> HostProfile {
        var created: String?, keepsOld = false
        do {
            let (old, saved) = try database.transaction {
                var draft = draft
                let old = try id.flatMap { try host($0) }
                draft.authenticationAlias = old?.authenticationAlias
                draft.credentialID = nil
                if let secret {
                    var kept = secret
                    if secret.isEmpty, let old, let id = old.credentialID {
                        if old.route.hasSameServer(as: draft.route) { draft.credentialID = id } else if let stored = try? vault.read(id) {
                            // The way there leads over another server now, which must not get the password of the last one.
                            (kept.password, kept.privateKeyPassphrase) = (stored.password, stored.privateKeyPassphrase)
                        } else { keepsOld = true }
                    }
                    if !kept.isEmpty {
                        created = try vault.store(kept)
                        draft.credentialID = created
                    }
                }
                return (old, try save(draft, id: id))
            }
            // One that could not be read is not deleted unseen.
            if old?.credentialID != saved.credentialID, !keepsOld { try? discardCredential(old?.credentialID, in: vault) }
            return saved
        } catch {
            if let created { try? vault.delete(created) }
            throw error
        }
    }

    @discardableResult
    func delete(_ id: String) throws -> Bool {
        guard try database.run("DELETE FROM host_profiles WHERE id = ?", [.text(id)]) > 0 else { return false }
        StoreChange.post(StoreChange.hosts)
        return true
    }

    /// Deletes a saved sign-in, unless a host still uses it. If that cannot be told, it stays.
    /// Until it is gone no other window can save a host that uses it.
    func discardCredential(_ id: String?, in vault: CredentialVault = .hosts) throws {
        guard let id else { return }
        try database.transaction {
            guard try database.query("SELECT COUNT(*) FROM host_profiles WHERE credential_id = ?", [.text(id)], { $0.integer(0) }) == [0] else { return }
            try vault.delete(id)
        }
    }

    func setFavorite(_ isFavorite: Bool, for id: String) throws {
        try database.run("UPDATE host_profiles SET is_favorite = ?, updated_at_utc = ? WHERE id = ?",
                         [.integer(isFavorite ? 1 : 0), .text(Database.text(.now)), .text(id)])
        StoreChange.post(StoreChange.hosts)
    }

    func markConnected(_ id: String) throws {
        let now = Database.text(.now)
        try database.run("UPDATE host_profiles SET last_connected_at_utc = ?, updated_at_utc = ? WHERE id = ?",
                         [.text(now), .text(now), .text(id)])
        StoreChange.post(StoreChange.hosts)
    }

    /// Keeps a one-line command with the hosts. The same command is never saved twice.
    @discardableResult
    func saveFavorite(_ command: LaunchCommand, name: String = "") throws -> HostProfile {
        let existing = try all().first { $0.launchKind == command.kind.rawValue && $0.launchCommand == command.text }
        var draft = existing ?? HostProfile()
        draft.launchKind = command.kind.rawValue
        draft.launchCommand = command.text
        if existing == nil || !name.trimmed.isEmpty { draft.displayName = try LaunchCommand.displayName(name, for: command.text) }
        draft.isFavorite = true
        let digest = SHA256.hash(data: Data("\(command.kind.rawValue)\u{1f}\(command.text)".utf8))
        let stable = "command_" + digest.map { String(format: "%02x", $0) }.joined().prefix(32)
        return try save(draft, id: existing?.id ?? (host(stable) == nil ? stable : nil))
    }

    // MARK: The user's own route

    func personalRoute(_ id: String) throws -> PersonalRoute {
        let rows = try database.query("SELECT mode, gateway_id FROM personal_host_routes WHERE host_id = ?", [.text(id)]) {
            ($0.text(0), $0.optionalText(1))
        }
        guard let (mode, gateway) = rows.first else { return .profile }
        if mode == "Direct" { return .direct }
        guard let gateway else { throw InvalidValue("Invalid personal route. Select a route again.") }
        return .bastion(gateway)
    }

    func setPersonalRoute(_ route: PersonalRoute, for host: HostProfile) throws {
        try Self.check(route, for: host)
        switch route {
        case .profile:
            try database.run("DELETE FROM personal_host_routes WHERE host_id = ?", [.text(host.id)])
        case .direct, .bastion:
            var gateway: String?
            if case .bastion(let id) = route {
                guard let bastion = try self.host(id), bastion.canBeBastion else {
                    throw InvalidValue("The saved bastion is no longer available.")
                }
                gateway = id
            }
            let changed = try database.run("""
            INSERT INTO personal_host_routes(host_id, mode, gateway_id) SELECT id, ?2, ?3 FROM host_profiles WHERE id = ?1
            ON CONFLICT(host_id) DO UPDATE SET mode = excluded.mode, gateway_id = excluded.gateway_id
            """, [.text(host.id), .text(gateway == nil ? "Direct" : "Bastion"), Database.Value(gateway)])
            guard changed > 0 else { throw InvalidValue("Saved host no longer exists.") }
        }
    }

    static func check(_ route: PersonalRoute, for host: HostProfile) throws {
        guard host.isSSH, host.route.canConnect else { throw InvalidValue("Review the saved SSH route before connecting.") }
        if route == .direct, host.route.disableDirect { throw InvalidValue("This host requires an indirect route.") }
        if case .bastion(let id) = route, id.isEmpty || id == host.id { throw InvalidValue("Choose a different saved gateway.") }
    }

    /// Saved hosts that can stand in front of another one.
    func bastions() throws -> [HostProfile] {
        try all().filter(\.canBeBastion).sorted { $0.displayName.localizedCaseInsensitiveCompare($1.displayName) == .orderedAscending }
    }
}

extension HostProfile {
    /// A direct SSH host with a complete sign-in. A bastion behind another route is not supported.
    var canBeBastion: Bool {
        isSSH && !username.isEmpty && !host.isEmpty && !host.contains(where: \.isWhitespace) && route.canConnect
            && !route.disableDirect && route.kind == .direct && authMethod != .interactive && (authMethod != .key || !privateKeyPath.isEmpty)
    }

    /// How a list of bastions shows it.
    var bastionTitle: String { "\(displayName.isEmpty ? host : displayName) (\(address))" }

    /// user@host:port, with an IPv6 address in brackets.
    var address: String {
        "\(username.isEmpty ? "" : username + "@")\(host.contains(":") && !host.hasPrefix("[") ? "[\(host)]" : host):\(port)"
    }
}
