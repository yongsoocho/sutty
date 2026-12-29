import Foundation

struct HistoryEntry: Identifiable, Equatable {
    enum Outcome: String { case success = "Success", failed = "Failed", cancelled = "Cancelled", unknown = "Unknown" }

    var id = 0
    var alias = ""
    var host = ""
    var username = ""
    var port = 22
    var authMethod = AuthMethod.password
    var privateKeyPath = ""
    var tags: [String] = []
    var date = Date.now
    var outcome = Outcome.unknown
    var errorCode: String?
    var milliseconds: Int?
    /// The saved host it was opened from.
    var hostID: String?
    /// The kind of way there, never its address or secrets. Nil in entries that were written before it was kept.
    var route: HostRoute.Kind? = .direct
    var requiresRoute = false
    var isTelnet = false
}

/// The log of connections. It holds addresses and results, never a secret.
struct HistoryStore {
    static let shared = HistoryStore(database: .shared)
    let database: Database

    func append(_ entry: HistoryEntry) throws {
        guard !entry.host.trimmed.isEmpty else { return }
        let code = entry.errorCode.map { code in
            code.count <= 64 && code.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "._-".contains($0)) } ? code : "SSH.CONNECT.FAILED"
        }
        try database.run("""
        INSERT INTO connection_log (alias, hostname, connected_at, username, port, auth_method, private_key_path, tags_json,
            outcome, error_code, duration_ms, host_id, route_type, requires_route, protocol) VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)
        """, [
            .text(entry.alias), .text(entry.host.trimmed), .text(Database.text(entry.date)), .text(entry.username.trimmed),
            .integer(entry.port), .text(entry.authMethod.rawValue), .text(entry.authMethod == .key ? entry.privateKeyPath : ""),
            .text(HostStore.encode(HostProfile.tags(entry.tags, limit: 8))), .text(entry.outcome.rawValue), Database.Value(code),
            Database.Value(entry.milliseconds), Database.Value(entry.hostID), Database.Value(entry.route?.rawValue), .integer(entry.requiresRoute ? 1 : 0),
            .text(entry.isTelnet ? "Telnet" : "SSH"),
        ])
        StoreChange.post(StoreChange.hosts)
    }

    func recent(_ limit: Int = 200) throws -> [HistoryEntry] {
        try database.query("""
        SELECT id, alias, hostname, connected_at, username, port, auth_method, private_key_path, tags_json, outcome, error_code, duration_ms,
            host_id, route_type, requires_route, protocol
        FROM connection_log ORDER BY connected_at DESC, id DESC LIMIT ?
        """, [.integer(limit)]) { row in
            HistoryEntry(id: row.integer(0), alias: row.text(1), host: row.text(2), username: row.text(4),
                         port: (1...65_535).contains(row.integer(5)) ? row.integer(5) : 22, authMethod: AuthMethod(text: row.text(6)),
                         privateKeyPath: row.text(7), tags: HostStore.decode([String].self, row.text(8)) ?? [],
                         date: row.date(3) ?? .distantPast, outcome: HistoryEntry.Outcome(rawValue: row.text(9)) ?? .unknown,
                         errorCode: row.optionalText(10), milliseconds: row.optionalInteger(11), hostID: row.optionalText(12),
                         route: row.optionalText(13).flatMap { HostRoute.Kind(rawValue: $0) }, requiresRoute: row.integer(14) != 0,
                         isTelnet: row.text(15) == "Telnet")
        }
    }

    func purge(olderThanDays days: Int) throws {
        guard days > 0 else { return }
        try database.run("DELETE FROM connection_log WHERE connected_at < ?",
                         [.text(Database.text(.now.addingTimeInterval(Double(-days) * 86_400)))])
    }

    func delete(_ id: Int) throws {
        try database.run("DELETE FROM connection_log WHERE id = ?", [.integer(id)])
        StoreChange.post(StoreChange.hosts)
    }

    func clear() throws {
        try database.run("DELETE FROM connection_log")
        StoreChange.post(StoreChange.hosts)
    }
}
