import AppKit
import SwiftTerm

/// One tab: a terminal view and what it is connected to. The view belongs to this session for
/// its whole life, so what is typed in it can never reach another session.
@MainActor
final class TerminalSession: ObservableObject, Identifiable {
    enum Kind: Equatable {
        case local
        case bash
        /// A program with its arguments, as typed into the one-line field.
        case command(LaunchCommand, name: String)
        case ssh(SSHRequest)
        case telnet(Endpoint)
    }

    enum State: Equatable {
        case closed, opening, open
        case failed(String)
        /// It had been open, and the user did not end it, as far as can be told.
        case disconnected(String)
    }

    /// What is beside the terminal of an SSH session.
    enum Section: Equatable { case files, commands, tunnels }

    let id = UUID()
    let view = TerminalSurface()
    let kind: Kind
    let ssh: SSHSession?
    let runner: CommandRunner?
    let transcript = TranscriptRecorder()

    @Published private(set) var state = State.closed
    @Published private(set) var title = TerminalTitle()
    @Published private(set) var remoteHost = ""
    /// The folder of the shell on this Mac.
    @Published private(set) var localFolder = ""
    private var folderTask: Task<Void, Never>?
    private let heard = TranscriptRecorder()
    private var hearing: Task<Void, Never>?
    @Published private(set) var size: TerminalSize
    @Published private(set) var isRecording = false
    @Published private(set) var hasTranscript = false
    @Published var section: Section?
    @Published var isReconnecting = false
    /// When the shell opened, for the time in the information row.
    @Published private(set) var opened: Date?

    /// The saved host of a Telnet tab. An SSH tab has it in its request.
    var telnetHostID: String?
    /// Another program opened the tab and waits for it.
    var hasCaller = false
    /// When Return or Control-D last went to the shell. Nothing else about what is typed is kept.
    private var submitted: Date?
    /// Shorter than any idle limit in use, such as TMOUT=5. A shell that takes longer to end only leaves its tab open.
    private static let logoutWindow: TimeInterval = 3

    /// The program ended by itself. The value tells if the tab may close: the shell had been open.
    var onEnded: () -> Void = {}
    /// The name in the saved hosts can change while the tab is open.
    @Published var displayName = ""

    /// How the server of this tab writes its text. A new tab has the one of the settings. Changing it changes only this tab,
    /// and only what arrives and what is typed from then on: the screen and what was scrolled away stay as they are.
    @Published var encoding = TerminalEncoding.utf8 {
        // A character that the old one had only half of does not go on in the new one.
        didSet { if encoding != oldValue { decoder = TextDecoder(encoding) } }
    }
    private var decoder = TextDecoder(.utf8)
    /// Only a server has an encoding of its own. A shell of this Mac writes UTF-8.
    var hasEncoding: Bool { ssh != nil || isTelnet }

    /// Others that read the output as it comes, such as Multi Command.
    var taps: [UUID: (ArraySlice<UInt8>) -> Void] = [:]

    private let configuration: ShellConfiguration?
    private var backend: TerminalBackend?
    private var isClosed = false
    private var opening: CheckedContinuation<Bool, Never>?
    private(set) lazy var files: FileBrowser? = ssh.map { FileBrowser($0, title: { [weak self] in self?.name ?? "" }) }

    init(_ kind: Kind) {
        // Only the connection gets the secrets, and drops them once it has been tried.
        if case .ssh(let request) = kind { self.kind = .ssh(request.withoutSecrets) } else { self.kind = kind }
        let readsProfile = SettingsStore.shared.current.loadLocalShellProfile
        switch kind {
        case .local: (ssh, runner, configuration) = (nil, nil, .current(readsProfile: readsProfile))
        case .bash: (ssh, runner, configuration) = (nil, nil, .bash(readsProfile: readsProfile))
        case .command(let command, let name):
            (ssh, runner, configuration) = (nil, nil, command.configuration)
            displayName = name
        case .ssh(let request):
            let session = SSHSession(request)
            (ssh, runner, configuration) = (session, CommandRunner(session), nil)
            displayName = request.displayName
        case .telnet: (ssh, runner, configuration) = (nil, nil, nil)
        }
        size = TerminalSize(columns: view.getTerminal().cols, rows: view.getTerminal().rows)
        if hasEncoding {
            encoding = .standard
            decoder = TextDecoder(encoding)
        }
        runner?.encoding = { [weak self] in self?.encoding ?? .utf8 }
        view.terminalDelegate = self
        view.canPaste = { [weak self] in self?.state == .open }
        transcript.onFull = { [weak self] in self?.updateTranscript() }
        ssh?.onLost = { [weak self] in self?.lost($0) }
    }

    // MARK: Names

    var isRemote: Bool { ssh != nil }
    var isTelnet: Bool { if case .telnet = kind { true } else { false } }

    /// What the tab is called, and its tooltip.
    var identity: (label: String, tooltip: String) {
        switch kind {
        case .local: (configuration?.name ?? "", configuration?.path ?? "")
        case .bash: ("bash", configuration?.path ?? "")
        case .command(let command, let name): (name.isEmpty ? command.name : name, command.text)
        case .ssh(let request):
            TerminalTitle.tab(endpoint: request.target.login.endpoint.description, name: customName(request), remoteHost: remoteHost)
        case .telnet(let endpoint): TerminalTitle.tab(endpoint: endpoint.description, name: displayName.trimmed, remoteHost: remoteHost)
        }
    }

    var name: String { identity.label }

    static let machine = Host.current().localizedName ?? ProcessInfo.processInfo.hostName

    /// Who is signed in where.
    var endpoint: String {
        switch kind {
        case .ssh(let request): request.identity
        case .telnet(let endpoint): endpoint.description
        case .local, .bash, .command: "\(NSUserName())@\(Self.machine)"
        }
    }

    /// A name that only repeats user@server is not one.
    private func customName(_ request: SSHRequest) -> String {
        let login = request.target.login
        return displayName.trimmed.lowercased() == "\(login.user)@\(login.endpoint.host)".lowercased() ? "" : displayName.trimmed
    }

    // MARK: Life

    /// Starts a program on this Mac or a Telnet connection.
    func start() {
        guard ssh == nil, backend == nil, !isClosed else { return }
        state = .opening
        measure()
        if let configuration {
            do {
                backend = try LocalShell(configuration, size: size, onOutput: output) { [weak self] in self?.receive(.ended(.exited($0))) }
                opened = .now
                state = .open
            } catch { state = .failed(error.localizedDescription) }
        } else if case .telnet(let endpoint) = kind {
            backend = TelnetConnection(endpoint, size: size, keepAlive: SettingsStore.shared.current.defaultKeepAliveSeconds, onOutput: output) { [weak self] in self?.receive($0) }
        }
    }

    /// Signs in, opens the shell if there is to be one, and looks for SFTP.
    func connect(_ questions: SSHQuestions) async throws {
        guard let ssh, !isClosed else { throw ConnectionFailure.cancelled }
        let login = ssh.request.target.login
        runner?.note("Connecting to \(login.endpoint) as \(login.user)@\(login.endpoint.host) ...")
        do { try await ssh.connect(questions) } catch {
            runner?.note("Connection failed: \(error.localizedDescription)")
            throw error
        }
        runner?.note("Connected.")
        guard let connection = ssh.connection, !isClosed else { throw ConnectionFailure.cancelled }
        if ssh.request.mode != .filesOnly {
            ssh.note(.terminal, .running)
            let isOpen = await openShell(on: connection)
            ssh.note(.terminal, isOpen ? .succeeded : .failed(ConnectionFailure.shell.code))
            if !isOpen { ssh.log("PTY", ConnectionFailure.shell) }
        } else { ssh.note(.terminal, .skipped) }
        if ssh.request.mode != .terminalOnly { await openFiles(on: connection) } else { ssh.note(.sftp, .skipped) }
        guard !isClosed, ssh.isConnected else { throw ssh.failure ?? .cancelled }
    }

    private func openShell(on connection: SSHConnection) async -> Bool {
        state = .opening
        measure()
        return await withCheckedContinuation { continuation in
            opening = continuation
            backend = SSHShell(connection, size: size, erase: view.backspaceSendsControlH ? 0x08 : 0x7F, isUTF8: encoding == .utf8,
                               onOutput: output) { [weak self] in self?.receive($0) }
        }
    }

    private func openFiles(on connection: SSHConnection) async {
        guard let ssh else { return }
        ssh.setFiles(.connecting)
        ssh.note(.sftp, .running)
        do {
            try await files?.open(on: connection)
            guard ssh.isConnected else { return }
            ssh.setFiles(.ready)
            ssh.note(.sftp, .succeeded)
        } catch {
            guard ssh.isConnected else { return }
            let failure = error as? ConnectionFailure ?? .sftp(error.localizedDescription)
            ssh.setFiles(.unavailable, error: failure.reason)
            ssh.note(.sftp, .failed(failure.code))
            ssh.log("SFTP", failure)
        }
    }

    private var output: (ArraySlice<UInt8>) -> Void {
        { [weak self] received in
            guard let self else { return }
            // From here on everything reads UTF-8: the screen, the record and whoever listens.
            let decoded: [UInt8]? = encoding == .utf8 ? nil : decoder.decode(received)
            let bytes = decoded.map { $0[...] } ?? received
            view.feed(byteArray: bytes)
            transcript.add(bytes)
            if transcript.hasText != hasTranscript { updateTranscript() }
            for tap in taps.values { tap(bytes) }
            if configuration != nil { lookForFolder() }
            if view.readsOutput, NSWorkspace.shared.isVoiceOverEnabled { announce(bytes) }
        }
    }

    /// Reads what a program wrote, once it pauses. Colors and cursor movement are left out.
    private func announce(_ bytes: ArraySlice<UInt8>) {
        if !heard.isRecording { heard.start() }
        heard.add(bytes)
        hearing?.cancel()
        hearing = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(300))
            guard let self, !Task.isCancelled else { return }
            heard.stop()
            let text = heard.text.trimmed
            guard !text.isEmpty, view.window?.firstResponder === view else { return }
            NSAccessibility.post(element: view, notification: .announcementRequested,
                                 userInfo: [.announcement: String(text.suffix(2000)), .priority: NSAccessibilityPriorityLevel.medium.rawValue])
        }
    }

    /// Asks the system where the shell of a local tab is, once it has stopped writing. zsh and bash do not tell by themselves.
    private func lookForFolder() {
        folderTask?.cancel()
        folderTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(250))
            guard let self, !Task.isCancelled, let folder = (backend as? LocalShell)?.folder, folder != localFolder else { return }
            localFolder = folder
        }
    }

    /// The folder to show: what the title tells, or where the local shell is.
    var folder: String { title.directory.isEmpty ? localFolder : title.directory }

    private func measure() { size = TerminalSize(columns: view.getTerminal().cols, rows: view.getTerminal().rows) }

    private func receive(_ event: SSHShell.Event) {
        switch event {
        case .opened:
            opened = .now
            state = .open
            answerOpening(true)
        case .failed(let failure):
            state = .failed(failure.localizedDescription)
            answerOpening(false)
        case .ended(.lost(let reason)):
            state = opened == nil ? .failed(reason.text) : .disconnected(reason.text)
            answerOpening(false)
        case .ended(.exited(let code)):
            let wasOpen = state == .open, isLogout = isLogout(code)
            state = !wasOpen || isLogout ? .closed : .disconnected(Self.reason(code))
            title = TerminalTitle()
            answerOpening(false)
            guard wasOpen else { return }
            Task {
                // The shell was what the user wanted from the server.
                await backend?.close()
                backend = nil
                // Files go on without the shell. Breaking them off is up to the user.
                if !hasOpenFiles { await ssh?.close() }
                guard isLogout else { return }
                // What a program of the user says about its failure stays on the screen. `ssh` ends with 255 when it could not connect.
                if case .command(let command, _) = kind, let code, code == 255 || code != 0 && command.kind != .ssh { return }
                onEnded()
            }
        }
    }

    /// What is known about an end that is no certain logout. Nothing is guessed.
    private static func reason(_ code: Int32?) -> String {
        if let code, code != 0 {
            return T("셸이 종료 코드 \(code)(으)로 끝났습니다. 탭과 출력을 유지합니다.", "The shell ended with exit code \(code). The tab and its output stay.")
        }
        return T("서버가 세션을 끝냈습니다. 로그아웃인지 시간 초과인지 확인할 수 없어 탭과 출력을 유지합니다.",
                 "The server ended the session. It is not known whether this was a logout or a timeout, so the tab and its output stay.")
    }

    /// Only a shell whose server says that it ended well, with status 0, can have been left by the user. Telnet never says so.
    /// An idle shell can end in the same way, so the end also has to follow Return or Control-D at once. Neither is enough alone.
    private func isLogout(_ code: Int32?) -> Bool {
        guard hasEncoding else { return true }
        // Whoever waits for a tab that nobody typed into gets its end.
        if hasCaller, submitted == nil { return true }
        guard code == 0, let submitted else { return false }
        return Date.now.timeIntervalSince(submitted) <= Self.logoutWindow
    }

    /// Whether transfers or edited files need the connection. Closing the tab then asks first.
    var hasOpenFiles: Bool {
        guard let files, ssh?.isConnected == true else { return false }
        return files.hasActiveTransfers || !files.edits.isEmpty || MultiTransfers.shared.isTarget(id)
    }

    private func answerOpening(_ isOpen: Bool) {
        opening?.resume(returning: isOpen)
        opening = nil
    }

    private func lost(_ failure: ConnectionFailure) {
        runner?.note("Connection failed: \(failure.localizedDescription)")
        state = opened == nil ? .failed(failure.localizedDescription) : .disconnected(failure.localizedDescription)
        answerOpening(false)
        files?.disconnected()
        let old = backend
        backend = nil
        Task { await old?.close() }
    }

    func close() async {
        guard !isClosed else { return }
        isClosed = true
        taps = [:]
        runner?.close()
        answerOpening(false)
        await backend?.close()
        backend = nil
        files?.close()
        await ssh?.close()
        if state != .closed { state = .closed }
    }

    // MARK: Use

    /// Types into the terminal, as if the user did. False if there is nothing to type to.
    @discardableResult
    func type(_ text: String) -> Bool {
        guard state == .open else { return false }
        write(Array(text.utf8))
        return true
    }

    /// Sends what was typed or pasted, as this server reads text. A character that it cannot read is not replaced by another:
    /// nothing is sent, and the user is told.
    private func write(_ data: [UInt8]) {
        guard let sent = encoding.encode(data) else {
            return Notices.shared.show(encoding.refusal)
        }
        guard let backend else { return }
        backend.write(sent)
        // What was refused never reached the shell and cannot have ended it.
        if data.contains(where: { [0x0D, 0x0A, 0x04].contains($0) }) { submitted = .now }
    }

    func copyScreen() {
        let text = view.visibleText
        // A blank screen leaves the clipboard alone.
        guard !text.isEmpty else { return Notices.shared.show(T("복사할 출력이 없습니다.", "There is no output to copy.")) }
        Clipboard.copy(text)
        Notices.shared.show(T("복사되었습니다.", "Copied."), seconds: 1)
    }

    func startTranscript() { transcript.start(); updateTranscript() }
    func stopTranscript() { transcript.stop(); updateTranscript() }
    func clearTranscript() { transcript.clear(); updateTranscript() }
    private func updateTranscript() { (isRecording, hasTranscript) = (transcript.isRecording, transcript.hasText) }
}

extension TerminalSession: @preconcurrency TerminalViewDelegate {
    func send(source: TerminalView, data: ArraySlice<UInt8>) {
        // Before a server has let the user in there is nothing to type to.
        guard state == .open else { return }
        view.clearBlock()
        var data = Array(data)
        if SettingsStore.shared.current.terminalHomeEndSendsTilde {
            // Home and End as the codes some older systems expect.
            if data == [0x1B, 0x5B, 0x48] || data == [0x1B, 0x4F, 0x48] { data = Array("\u{1B}[1~".utf8) }
            if data == [0x1B, 0x5B, 0x46] || data == [0x1B, 0x4F, 0x46] { data = Array("\u{1B}[4~".utf8) }
        }
        write(data)
    }

    func sizeChanged(source: TerminalView, newCols: Int, newRows: Int) {
        let changed = TerminalSize(columns: newCols, rows: newRows)
        view.clearBlock()
        backend?.resize(to: changed)
        // The view reports this while SwiftUI lays it out, when state must not change.
        DispatchQueue.main.async { [weak self] in self?.size = changed }
    }

    func setTerminalTitle(source: TerminalView, title: String) {
        self.title = TerminalTitle(title)
        // The first name stays: later ones can come from a login to a further machine.
        if remoteHost.isEmpty { remoteHost = self.title.host }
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
    func scrolled(source: TerminalView, position: Double) { view.placeBlock() }
    func bell(source: TerminalView) {}
    func iTermContent(source: TerminalView, content: ArraySlice<UInt8>) {}
    func rangeChanged(source: TerminalView, startY: Int, endY: Int) {}
}
