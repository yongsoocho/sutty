import Foundation

/// The one-line commands started recently.
struct LauncherStore {
    static let shared = LauncherStore(database: .shared)
    static let limit = 15

    struct Entry: Identifiable, Equatable {
        let id: Int
        let name: String
        let command: String
        let kind: LaunchCommand.Kind
        let date: Date
    }

    let database: Database

    func record(_ command: LaunchCommand, name: String = "") throws {
        let name = try LaunchCommand.displayName(name, for: command.text)
        try database.transaction {
            try database.run("""
            INSERT INTO command_launcher_history (display_name, command_text, launch_kind, launched_at_utc, outcome) VALUES (?,?,?,?,'Started')
            """, [.text(name), .text(command.text), .text(command.kind.rawValue), .text(Database.text(.now))])
            try database.run("""
            DELETE FROM command_launcher_history WHERE id NOT IN
                (SELECT id FROM command_launcher_history ORDER BY launched_at_utc DESC, id DESC LIMIT \(Self.limit))
            """)
        }
        StoreChange.post(StoreChange.launcher)
    }

    /// Rows that no longer pass the rules are left out.
    func recent(_ limit: Int = 8) throws -> [Entry] {
        try database.query("""
        SELECT id, display_name, command_text, launch_kind, launched_at_utc FROM command_launcher_history
        ORDER BY launched_at_utc DESC, id DESC LIMIT ?
        """, [.integer(limit)]) { row in
            guard let command = try? LaunchCommand(row.text(2)), command.kind.rawValue == row.text(3), let date = row.date(4) else { return nil }
            return Entry(id: row.integer(0), name: row.text(1), command: command.text, kind: command.kind, date: date)
        }
    }

    func delete(_ id: Int) throws {
        try database.run("DELETE FROM command_launcher_history WHERE id = ?", [.integer(id)])
        StoreChange.post(StoreChange.launcher)
    }

    func clear() throws {
        try database.run("DELETE FROM command_launcher_history")
        StoreChange.post(StoreChange.launcher)
    }
}
