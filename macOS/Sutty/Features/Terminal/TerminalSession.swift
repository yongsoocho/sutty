import AppKit
import SwiftTerm

/// One tab: a terminal view and what it is connected to. The view belongs to this session for
/// its whole life, so what is typed in it can never reach another session.
@MainActor
final class TerminalSession: ObservableObject, Identifiable {
    enum Kind: Equatable {
        case local
        case ssh(SSHTarget)
        case telnet(Endpoint)
    }

    enum State: Equatable {
        case starting
        case running
        case ended
        /// It never opened, or the connection broke. The tab stays so that the reason can be read.
        case failed(String)
    }

    /// Something only the user can decide while the connection is being set up.
    enum Question {
        case hostKey(HostKey, Endpoint, (HostKeyDecision) -> Void)
        case prompts(title: String, [SignInPrompt], ([String]?) -> Void)
    }

    let id = UUID()
    let view = TerminalSurface()
    @Published private(set) var kind: Kind
    @Published private(set) var state = State.starting
    @Published private(set) var question: Question? {
        didSet { questionNumber += 1 }
    }
    /// Two questions in a row can read the same. The answer fields of one must not carry over.
    private(set) var questionNumber = 0
    @Published private(set) var title = ""
    @Published private(set) var size: TerminalSize
    var onOpened: () -> Void = {}
    /// A shell that ended on its own closes its tab.
    var onEnded: () -> Void = {}

    private let configuration: ShellConfiguration
    private let knownHosts: KnownHosts
    private var backend: TerminalBackend?
    private var reopening: Task<Void, Never>?
    private var isClosed = false
    private var attempt = 0

    init(_ kind: Kind, configuration: ShellConfiguration = .current(), knownHosts: KnownHosts = .shared) {
        self.kind = kind
        self.configuration = configuration
        self.knownHosts = knownHosts
        size = TerminalSize(columns: view.getTerminal().cols, rows: view.getTerminal().rows)
        view.terminalDelegate = self
    }

    var name: String {
        switch kind {
        case .local: configuration.name
        case .ssh(let target): "\(target.login.user)@\(target.login.endpoint.host)"
        case .telnet(let endpoint): "telnet \(endpoint)"
        }
    }

    var isRunning: Bool { state == .running }

    /// Opens the connection once the view has its size.
    func start() {
        guard backend == nil, reopening == nil, !isClosed, state == .starting else { return }
        open()
    }

    /// Replaces an ended or running connection. A second request during this one joins it, so
    /// nothing is replaced without being closed.
    func reopen(as kind: Kind? = nil) {
        guard reopening == nil, !isClosed else { return }
        attempt += 1
        answerNothing()
        reopening = Task {
            await backend?.close()
            backend = nil
            reopening = nil
            guard !isClosed else { return }
            if let kind { self.kind = kind }
            title = ""
            view.feed(text: "\u{1B}c") // Modes that a program left on must not remain.
            open()
        }
    }

    func close() async {
        isClosed = true
        answerNothing()
        await reopening?.value
        await backend?.close()
        backend = nil
    }

    func copyScreen() {
        let text = view.visibleText
        // A blank screen leaves the clipboard alone.
        guard !text.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    private func open() {
        state = .starting
        size = TerminalSize(columns: view.getTerminal().cols, rows: view.getTerminal().rows)
        let output: (ArraySlice<UInt8>) -> Void = { [weak view] in view?.feed(byteArray: $0) }
        let event: (SSHShell.Event) -> Void = { [weak self] in self?.receive($0) }
        switch kind {
        case .local:
            do {
                backend = try LocalShell(configuration, size: size, onOutput: output) { [weak self] in
                    self?.receive(.ended(.exited($0)))
                }
                state = .running
            } catch {
                state = .failed(error.localizedDescription)
            }
        case .ssh(let target):
            backend = SSHShell(target, size: size, knownHosts: knownHosts, questions: questions, onOutput: output, onEvent: event)
            // Secrets are used for one attempt. Connecting again asks for them again.
            kind = .ssh(target.withoutSecrets)
        case .telnet(let endpoint):
            backend = TelnetConnection(endpoint, size: size, onOutput: output, onEvent: event)
        }
    }

    private func receive(_ event: SSHShell.Event) {
        answerNothing()
        switch event {
        case .opened:
            state = .running
            onOpened()
        case .failed(let failure):
            state = .failed(failure.localizedDescription)
        case .ended(.lost(let reason)):
            state = .failed(reason)
        case .ended(.exited):
            state = .ended
            onEnded()
        }
    }

    private var questions: SSHQuestions {
        let current = attempt
        return SSHQuestions { [weak self] key, endpoint in
            await self?.ask(current) { .hostKey(key, endpoint, $0) } ?? .cancel
        } answer: { [weak self] title, prompts in
            await self?.ask(current) { .prompts(title: title, prompts, $0) } ?? nil
        }
    }

    private func ask<Answer>(_ current: Int, _ question: (@escaping (Answer) -> Void) -> Question) async -> Answer? {
        guard !isClosed, current == attempt, !Task.isCancelled else { return nil }
        return await withCheckedContinuation { continuation in
            let number = questionNumber + 1
            self.question = question { [weak self] answer in
                guard let self, questionNumber == number else { return }
                self.question = nil
                continuation.resume(returning: answer)
            }
        }
    }

    /// Takes the safe answer for a question whose connection has gone.
    private func answerNothing() {
        switch question {
        case .hostKey(_, _, let reply): reply(.cancel)
        case .prompts(_, _, let reply): reply(nil)
        case nil: break
        }
    }
}

extension SSHTarget {
    var withoutSecrets: SSHTarget {
        SSHTarget(login: login.withoutSecrets, jump: jump?.withoutSecrets)
    }
}

extension SSHLogin {
    var withoutSecrets: SSHLogin {
        var login = self
        switch method {
        case .password: login.method = .password("")
        case .key(let path, _): login.method = .key(path: path, passphrase: "")
        case .agent, .interactive: break
        }
        return login
    }
}

extension TerminalSession: @preconcurrency TerminalViewDelegate {
    func send(source: TerminalView, data: ArraySlice<UInt8>) {
        // Before a server has let the user in there is nothing to type to.
        if state == .running { backend?.write(Array(data)) }
    }

    func sizeChanged(source: TerminalView, newCols: Int, newRows: Int) {
        let changed = TerminalSize(columns: newCols, rows: newRows)
        backend?.resize(to: changed)
        // The view reports this while SwiftUI lays it out, when state must not change.
        DispatchQueue.main.async { [weak self] in self?.size = changed }
    }

    func setTerminalTitle(source: TerminalView, title: String) {
        self.title = String(title.filter { !$0.unicodeScalars.contains { $0.properties.generalCategory == .control } }.prefix(256))
    }

    func requestOpenLink(source: TerminalView, link: String, params: [String: String]) {
        // Text on screen comes from other machines. Only web pages open, and only on a Command click.
        guard let url = URL(string: link), ["http", "https"].contains(url.scheme?.lowercased()) else { return }
        NSWorkspace.shared.open(url)
    }

    // Programs can neither read nor replace the clipboard (OSC 52), as on Windows.
    func clipboardCopy(source: TerminalView, content: Data) {}
    func clipboardRead(source: TerminalView) -> Data? { nil }
    func hostCurrentDirectoryUpdate(source: TerminalView, directory: String?) {}
    func scrolled(source: TerminalView, position: Double) {}
    func bell(source: TerminalView) {}
    func iTermContent(source: TerminalView, content: ArraySlice<UInt8>) {}
    func rangeChanged(source: TerminalView, startY: Int, endY: Int) {}
}
