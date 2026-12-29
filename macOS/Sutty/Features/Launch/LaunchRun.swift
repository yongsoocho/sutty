import AppKit
import Combine

/// One start with arguments: how it went, and when its tab has closed.
@MainActor
final class LaunchRun {
    enum Exit: Int32 { case success = 0, invalid = 2, cancelled = 3, timeout = 4, file = 5, connection = 6, remote = 7, terminal = 8 }

    /// How this process ends if it was started with arguments itself.
    private(set) static var processExit = Exit.success

    /// Whether the arguments were those of this process.
    let isLocal: Bool
    private(set) var exit: Exit { didSet { if isLocal { Self.processExit = exit } } }
    private(set) var sessionID: UUID?
    /// A shell that has opened is a success, whatever ends it later.
    private var isSettled = false
    private var isComplete = false
    private var waiting: [CheckedContinuation<Exit, Never>] = []
    private var watch: AnyCancellable?
    /// The tab whose shell ends this start.
    private weak var session: TerminalSession?

    init(isLocal: Bool = false) {
        self.isLocal = isLocal
        exit = isLocal ? .success : .cancelled
    }

    func finish(_ exit: Exit) {
        guard !isSettled else { return }
        self.exit = exit
    }

    /// The tab of this start. The start ends when its shell on the server ends or when the tab closes. The tab can stay longer.
    func adopt(_ session: TerminalSession) {
        guard sessionID == nil else { return }
        follow(session)
        AppModel.shared.adopt(self, for: session)
        finish(.cancelled)
        watch = session.$state.sink { [weak self] state in
            guard let self, state == .open, !isSettled else { return }
            finish(.success)
            isSettled = true
        }
    }

    func connected(_ session: TerminalSession) {
        // Without a shell the files are all there is, and a server can refuse them after the sign-in.
        if let ssh = session.ssh, ssh.request.mode == .filesOnly { finish(ssh.files == .ready ? .success : .connection) } else {
            finish(session.state == .open ? .success : .terminal)
        }
        isSettled = true
    }

    /// The tab was reconnected in a new one. From now on the shell of that one counts, and the old one no more.
    func move(to session: TerminalSession) { follow(session) }

    private func follow(_ new: TerminalSession) {
        session?.onRemoteEnd = {}
        (session, sessionID) = (new, new.id)
        new.onRemoteEnd = { [weak self] in self?.complete() }
    }

    func complete() {
        guard !isComplete else { return }
        isComplete = true
        watch = nil
        waiting.forEach { $0.resume(returning: exit) }
        waiting = []
    }

    var result: Exit {
        get async { isComplete ? exit : await withCheckedContinuation { waiting.append($0) } }
    }
}

/// How this process was started.
@MainActor
enum Launch {
    enum Mode: Equatable {
        case standard
        /// Only serves other processes.
        case host
        case request(LaunchRequest)
        /// The system opened an address before there was a window.
        case address
    }

    static var mode = Mode.standard
    static var host: LaunchHost?
}
