import Foundation

/// One command and what came of it. A cell without a command is a message from Sutty.
struct CommandCell: Identifiable, Equatable {
    let id = UUID()
    var command: String?
    var number = 0
    var output = ""
    var isRunning = false
    var started = Date()
    var status: Int32?
    var time = ""
}

/// Runs commands one after another on a session, each on its own channel, and keeps their results apart.
/// The folder it works in is remembered between them, as in a shell.
@MainActor
final class CommandRunner: ObservableObject {
    private static let historyLimit = 500
    private static let cellLimit = 1000
    /// More text than this in one cell would hold up the window.
    private static let outputLimit = 64 * 1024

    @Published private(set) var cells: [CommandCell] = []
    @Published private(set) var directory = "~"
    @Published var draft = ""
    @Published private(set) var focusRequest = 0
    @Published private(set) var suggestions: [String] = []

    private weak var session: SSHSession?
    /// The one that the tab has now.
    var encoding: () -> TerminalEncoding = { .utf8 }
    private var history: [String] = []
    private var number = 0
    private var last: Task<Void, Never>?
    private var running: Task<CommandResult, Never>?
    private var isClosed = false

    init(_ session: SSHSession) { self.session = session }

    func close() {
        isClosed = true
        stop()
    }

    /// Stops what runs now, such as `tail -f` or a `cd` into a folder that does not answer. The next command then begins.
    func stop() { running?.cancel() }

    func note(_ text: String) { append(CommandCell(output: text)) }
    func focus() { focusRequest += 1 }

    private func append(_ cell: CommandCell) {
        cells.append(cell)
        if cells.count > Self.cellLimit { cells.removeFirst(cells.count - Self.cellLimit) }
    }

    func runDraft() {
        let command = Self.lines(draft).trimmed
        guard !command.isEmpty else { return }
        draft = ""
        Task { await run(command) }
    }

    /// Waits for the commands before it. Cancelling the task stops the command.
    @discardableResult
    func run(_ command: String) async -> CommandResult {
        history.append(Self.lines(command).trimmed)
        if history.count > Self.historyLimit { history.removeFirst(history.count - Self.historyLimit) }
        // As it was read here, also if the tab gets another encoding while the command waits.
        let encoding = encoding()
        return await inTurn { await self.runNow(command, encoding) }
    }

    private func inTurn<Result: Sendable>(_ body: @escaping @MainActor () async -> Result) async -> Result {
        let previous = last
        let task = Task { () -> Result in
            await previous?.value
            return await body()
        }
        last = Task { _ = await task.value }
        return await withTaskCancellationHandler { await task.value } onCancel: { task.cancel() }
    }

    private func runNow(_ command: String, _ encoding: TerminalEncoding) async -> CommandResult {
        guard !isClosed else { return CommandResult(error: T("세션이 종료되었습니다.", "The session is closed."), signal: "CANCELLED") }
        guard let connection = session?.connection, session?.isConnected == true else {
            let message = T("연결되어 있지 않습니다.", "Not connected.")
            note(message)
            return CommandResult(error: message)
        }
        number += 1
        let cell = CommandCell(command: command, number: number, isRunning: true)
        append(cell)
        let started = Date()
        let work = Task { await perform(command, encoding, on: connection) }
        running = work
        var result = await withTaskCancellationHandler { await work.value } onCancel: { work.cancel() }
        running = nil
        result.seconds = Date().timeIntervalSince(started)
        if let index = cells.firstIndex(where: { $0.id == cell.id }) {
            var output = result.combined
            while output.last?.isWhitespace == true { output.removeLast() }
            if result.isTruncated { output += "\n" + T("[출력이 너무 길어 일부만 표시합니다.]", "[The output is too long. Only a part is shown.]") }
            cells[index].output = output
            cells[index].status = result.status
            cells[index].isRunning = false
            cells[index].time = "\(cell.started.formatted(.dateTime.hour(.twoDigits(amPM: .omitted)).minute(.twoDigits).second(.twoDigits))) · \(Self.duration(result.seconds))"
        }
        return result
    }

    private func perform(_ command: String, _ encoding: TerminalEncoding, on connection: SSHConnection) async -> CommandResult {
        let text = command.trimmed
        // Only a folder by itself is remembered. What goes on after it, as in `cd /tmp && ls`, is for the shell.
        guard text == "cd" || text.hasPrefix("cd "), text.rangeOfCharacter(from: CharacterSet(charactersIn: "\n;&|")) == nil else {
            return await execute("cd \(Self.argument(directory)) || exit 1; \(command)", encoding, on: connection)
        }
        let resolved = await resolve(text == "cd" ? "~" : String(text.dropFirst(3)).trimmed, encoding)
        var result = resolved.result
        if let path = resolved.path { result.output = path } else if result.error.trimmed.isEmpty {
            result.error = T("디렉터리를 변경할 수 없습니다.", "Could not change directory.")
        }
        return result
    }

    private func execute(_ command: String, _ encoding: TerminalEncoding, on connection: SSHConnection) async -> CommandResult {
        do { return try await connection.execute(command, limit: Self.outputLimit, encoding: encoding) } catch let failure as ConnectionFailure where failure.isCancelled {
            return CommandResult(error: T("명령 실행이 취소되었습니다.", "Command cancelled."), signal: "CANCELLED")
        } catch { return CommandResult(error: "error: \(error.localizedDescription)") }
    }

    private func resolve(_ path: String, _ encoding: TerminalEncoding) async -> (path: String?, result: CommandResult) {
        guard !isClosed, !path.trimmed.isEmpty, let connection = session?.connection else { return (nil, CommandResult()) }
        var target = path.trimmed
        // As a shell would read it: one pair of quotes around the whole name.
        for quote in ["'", "\""] where target.count > 1 && target.hasPrefix(quote) && target.hasSuffix(quote) { target = String(target.dropFirst().dropLast()) }
        // The folder until now may be gone, which matters only for a path that starts there.
        let isFull = ["/", "~", "$HOME"].contains { target.hasPrefix($0) }
        let start = isFull ? "" : "cd \(Self.argument(directory)) || exit 1; "
        let result = await execute("\(start)cd \(Self.argument(target)) && pwd", encoding, on: connection)
        guard let line = result.output.split(whereSeparator: \.isNewline).last.map({ String($0).trimmed }), line.hasPrefix("/") else { return (nil, result) }
        directory = line
        return (line, result)
    }

    /// A folder for the remote shell. Only the home folder may be read by it as more than a name.
    private static func argument(_ path: String) -> String {
        if path == "~" || path == "$HOME" { return path }
        return path.hasPrefix("~/") ? "~/" + Shell.quote(String(path.dropFirst(2))) : Shell.quote(path)
    }

    private static func lines(_ text: String) -> String { text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n") }

    static func duration(_ seconds: Double) -> String {
        seconds < 1 ? "\(Int(seconds * 1000))ms" : "\((seconds * 10).rounded() / 10 == seconds.rounded() ? "\(Int(seconds.rounded()))" : String(format: "%.1f", seconds))s"
    }

    // MARK: Suggestions

    func reloadSuggestions() { suggestions = ((try? CommandLibrary.shared.saved()) ?? []).map(\.text).filter { !$0.trimmed.isEmpty } }

    /// The newest command that begins like the draft, or a saved one.
    var suggestion: String? {
        let input = Self.lines(draft)
        guard SettingsStore.shared.current.enableCommandSuggestions, !input.trimmed.isEmpty else { return nil }
        return (history.reversed() + suggestions).first { $0.count > input.count && $0.lowercased().hasPrefix(input.lowercased()) }
    }
}
