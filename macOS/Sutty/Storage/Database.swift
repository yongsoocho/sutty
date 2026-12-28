import Foundation
import SQLite3

struct DatabaseError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

/// What a store reports when a value breaks its rules. The text is shown to the user.
struct InvalidValue: LocalizedError, Equatable {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

/// The hosts, history and commands of this Mac, in one SQLite file with the tables of Sutty for Windows.
final class Database {
    enum Value: Equatable {
        case text(String), integer(Int), null

        init(_ text: String?) { self = text.map(Value.text) ?? .null }
        init(_ number: Int?) { self = number.map(Value.integer) ?? .null }
    }

    struct Row {
        fileprivate let values: [Value]
        func text(_ column: Int) -> String { optionalText(column) ?? "" }
        func optionalText(_ column: Int) -> String? {
            switch values[column] {
            case .text(let text): text
            case .integer(let number): String(number)
            case .null: nil
            }
        }
        func integer(_ column: Int) -> Int { optionalInteger(column) ?? 0 }
        func optionalInteger(_ column: Int) -> Int? {
            switch values[column] {
            case .integer(let number): number
            case .text(let text): Int(text)
            case .null: nil
            }
        }
        func date(_ column: Int) -> Date? { optionalText(column).flatMap(Database.date) }
    }

    static let shared = Database(file: AppFolder.file("sutty.db"))

    let file: URL
    private let lock = NSRecursiveLock()
    private var handle: OpaquePointer?
    private var isInTransaction = false

    init(file: URL) { self.file = file }
    deinit { sqlite3_close_v2(handle) }

    @discardableResult
    func run(_ sql: String, _ values: [Value] = []) throws -> Int {
        try lock.withLock {
            _ = try query(sql, values) { _ in 0 }
            return Int(sqlite3_changes(handle))
        }
    }

    func query<Result>(_ sql: String, _ values: [Value] = [], _ read: (Row) throws -> Result?) throws -> [Result] {
        try lock.withLock {
            let database = try open()
            var statement: OpaquePointer?
            guard sqlite3_prepare_v2(database, sql, -1, &statement, nil) == SQLITE_OK else { throw failure() }
            defer { sqlite3_finalize(statement) }
            let copy = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
            for (index, value) in values.enumerated() {
                let status = switch value {
                case .text(let text): sqlite3_bind_text(statement, Int32(index + 1), text, -1, copy)
                case .integer(let number): sqlite3_bind_int64(statement, Int32(index + 1), Int64(number))
                case .null: sqlite3_bind_null(statement, Int32(index + 1))
                }
                guard status == SQLITE_OK else { throw failure() }
            }
            var results: [Result] = []
            while true {
                switch sqlite3_step(statement) {
                case SQLITE_ROW:
                    let row = Row(values: (0..<sqlite3_column_count(statement)).map { column in
                        switch sqlite3_column_type(statement, column) {
                        case SQLITE_NULL: .null
                        case SQLITE_INTEGER: .integer(Int(sqlite3_column_int64(statement, column)))
                        default: .text(sqlite3_column_text(statement, column).map { String(cString: $0) } ?? "")
                        }
                    })
                    if let result = try read(row) { results.append(result) }
                case SQLITE_DONE: return results
                default: throw failure()
                }
            }
        }
    }

    func execute(_ script: String) throws {
        try lock.withLock {
            guard sqlite3_exec(try open(), script, nil, nil, nil) == SQLITE_OK else { throw failure() }
        }
    }

    /// No other window or copy of Sutty can write until it ends. One inside another belongs to the outer one.
    func transaction<Result>(_ body: () throws -> Result) throws -> Result {
        try lock.withLock {
            if isInTransaction { return try body() }
            try execute("BEGIN IMMEDIATE")
            isInTransaction = true
            defer { isInTransaction = false }
            do {
                let result = try body()
                try execute("COMMIT")
                return result
            } catch {
                try? execute("ROLLBACK")
                throw error
            }
        }
    }

    var lastID: Int { lock.withLock { Int(sqlite3_last_insert_rowid(handle)) } }

    /// Empties every table. The tables stay, so the app keeps working.
    func reset() throws {
        try transaction {
            let tables = try query("SELECT name FROM sqlite_schema WHERE type = 'table' AND name NOT GLOB 'sqlite_*'") { $0.text(0) }
            for table in tables where table != "storage_migrations" {
                try run("DELETE FROM \"\(table.replacingOccurrences(of: "\"", with: "\"\""))\"")
            }
        }
    }

    private func failure() -> DatabaseError { DatabaseError(message: String(cString: sqlite3_errmsg(handle))) }

    private func open() throws -> OpaquePointer {
        if let handle { return handle }
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true,
                                                attributes: [.posixPermissions: 0o700])
        var opened: OpaquePointer?
        guard sqlite3_open_v2(file.path, &opened, SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_FULLMUTEX, nil) == SQLITE_OK,
              let opened else {
            let message = opened.map { String(cString: sqlite3_errmsg($0)) } ?? "The database could not be opened."
            sqlite3_close_v2(opened)
            throw DatabaseError(message: message)
        }
        chmod(file.path, 0o600)
        sqlite3_busy_timeout(opened, 3000)
        handle = opened
        do { try createTables() } catch {
            sqlite3_close_v2(opened)
            handle = nil
            throw error
        }
        return opened
    }

    private func createTables() throws {
        try execute("""
        PRAGMA journal_mode = WAL;
        CREATE TABLE IF NOT EXISTS host_profiles (
            id TEXT PRIMARY KEY, display_name TEXT NOT NULL, host TEXT NOT NULL, port INTEGER NOT NULL,
            username TEXT NOT NULL DEFAULT '', auth_method TEXT NOT NULL DEFAULT 'Password',
            private_key_path TEXT NOT NULL DEFAULT '', tags_json TEXT NOT NULL DEFAULT '[]',
            group_name TEXT NOT NULL DEFAULT '', environment TEXT NOT NULL DEFAULT 'Unclassified',
            is_favorite INTEGER NOT NULL DEFAULT 0, credential_id TEXT,
            route_json TEXT NOT NULL DEFAULT '{}', tunnels_json TEXT NOT NULL DEFAULT '[]',
            created_at_utc TEXT NOT NULL, updated_at_utc TEXT NOT NULL, last_connected_at_utc TEXT,
            authentication_alias TEXT NOT NULL DEFAULT '', launch_kind TEXT NOT NULL DEFAULT 'SuttySsh',
            launch_command TEXT NOT NULL DEFAULT '',
            CHECK (port BETWEEN 1 AND 65535), CHECK (is_favorite IN (0, 1)));
        CREATE INDEX IF NOT EXISTS idx_host_profiles_host ON host_profiles(host COLLATE NOCASE, port);
        CREATE TABLE IF NOT EXISTS personal_host_routes (
            host_id TEXT PRIMARY KEY, mode TEXT NOT NULL CHECK(mode IN ('Direct','Bastion')), gateway_id TEXT,
            CHECK ((mode = 'Direct' AND gateway_id IS NULL) OR (mode = 'Bastion' AND gateway_id IS NOT NULL)));
        CREATE TRIGGER IF NOT EXISTS remove_personal_route AFTER DELETE ON host_profiles
            BEGIN DELETE FROM personal_host_routes WHERE host_id = OLD.id; END;
        CREATE TABLE IF NOT EXISTS storage_migrations (id TEXT PRIMARY KEY, applied_at_utc TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS connection_log (
            id INTEGER PRIMARY KEY AUTOINCREMENT, alias TEXT NOT NULL, hostname TEXT NOT NULL, connected_at TEXT NOT NULL,
            username TEXT NOT NULL DEFAULT '', port INTEGER NOT NULL DEFAULT 22, auth_method TEXT NOT NULL DEFAULT 'Password',
            private_key_path TEXT NOT NULL DEFAULT '', tags_json TEXT NOT NULL DEFAULT '[]',
            outcome TEXT NOT NULL DEFAULT 'Unknown', error_code TEXT, duration_ms INTEGER);
        CREATE INDEX IF NOT EXISTS idx_log_connected ON connection_log(connected_at);
        CREATE TABLE IF NOT EXISTS command_launcher_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT, favorite_id INTEGER, display_name TEXT NOT NULL, command_text TEXT NOT NULL,
            launch_kind TEXT NOT NULL, launched_at_utc TEXT NOT NULL, outcome TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS commands (
            id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, command_text TEXT NOT NULL,
            usage_count INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL, last_used_at TEXT);
        CREATE TABLE IF NOT EXISTS linux_command_preferences (
            id INTEGER PRIMARY KEY CHECK (id < 0), dismissed INTEGER NOT NULL DEFAULT 0, usage_count INTEGER NOT NULL DEFAULT 0);
        """)
        // Added later. Older entries keep NULL, which means that their route is not known.
        let columns = try query("SELECT name FROM pragma_table_info('connection_log')") { $0.text(0) }
        for (name, type) in [("host_id", "TEXT"), ("route_type", "TEXT"), ("requires_route", "INTEGER NOT NULL DEFAULT 0")] where !columns.contains(name) {
            try execute("ALTER TABLE connection_log ADD COLUMN \(name) \(type)")
        }
    }

    // Fixed-width UTC text, so that text order is time order.
    private static func formatter(_ format: String) -> DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.timeZone = TimeZone(identifier: "UTC")
        formatter.dateFormat = format
        return formatter
    }

    private static let writer = formatter("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'")

    static func text(_ date: Date) -> String { writer.string(from: date) }
    static func date(_ text: String) -> Date? { writer.date(from: text) }
}

/// Tells open screens that stored data changed.
enum StoreChange {
    static let hosts = Notification.Name("sutty.hosts.changed")
    static let commands = Notification.Name("sutty.commands.changed")
    static let launcher = Notification.Name("sutty.launcher.changed")

    static func post(_ name: Notification.Name) {
        DispatchQueue.main.async { NotificationCenter.default.post(name: name, object: nil) }
    }
}

extension String {
    var trimmed: String { trimmingCharacters(in: .whitespacesAndNewlines) }
    /// Hangul as whole syllables. `URL` and Finder give the letters of each one, which other systems take for another name.
    var composed: String { precomposedStringWithCanonicalMapping }
    var hasControlCharacters: Bool { unicodeScalars.contains { $0.properties.generalCategory == .control } }
}
