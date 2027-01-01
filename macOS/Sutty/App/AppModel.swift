import AppKit
import Combine
import SwiftUI

enum AppInfo {
    /// With the name of a test build, such as 1.0.0-pre.1. macOS itself knows only the number.
    static let version = name(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.0.0",
                              prerelease: Bundle.main.object(forInfoDictionaryKey: "SuttyPrerelease") as? String ?? "")
    static func name(_ number: String, prerelease: String) -> String { prerelease.isEmpty ? number : "\(number)-\(prerelease)" }
    static let build = Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? ""
    static let system: String = {
        let system = ProcessInfo.processInfo.operatingSystemVersion
        return "\(system.majorVersion).\(system.minorVersion).\(system.patchVersion)"
    }()
    /// The app is built for Apple silicon only.
    static let architecture = "arm64"
}

/// What the window shows and what its buttons do.
@MainActor
final class AppModel: ObservableObject {
    static let shared = AppModel()

    /// The pages of the rail, in its order. Without a page the window shows only the tabs.
    enum Page: Int, CaseIterable {
        case home = 1, hosts, transfers, commands, assistant, multi, settings

        @MainActor var title: String {
            switch self {
            case .home: T("홈", "Home")
            case .hosts: T("호스트", "Hosts")
            case .transfers: T("전송", "Transfers")
            case .commands: T("명령", "Commands")
            case .assistant: T("AI 채팅", "AI Chat")
            case .multi: T("다중 명령", "Multi Command")
            case .settings: T("설정", "Settings")
            }
        }

        var symbol: String {
            switch self {
            case .home: "house"
            case .hosts: "server.rack"
            case .transfers: "arrow.up.to.line"
            case .commands: "bolt"
            case .assistant: "text.bubble"
            case .multi: "books.vertical"
            case .settings: "gearshape"
            }
        }
    }

    struct FailedAttempt {
        let date: Date, failure: ConnectionFailure, route: HostRoute.Kind, method: AuthMethod, correlation: String
    }

    static let windowID = NSUserInterfaceItemIdentifier("main")

    let workspace = Workspace()
    let hosts = HostList()
    let home = ConnectionForm()
    let settings = SettingsStore.shared
    private(set) lazy var multi = MultiCommand(workspace)
    private(set) lazy var chats = Chats { [workspace] in
        struct NoTerminal: Error {}
        guard let session = workspace.activeSession, session.state == .open, let picture = session.view.picture else { throw NoTerminal() }
        return picture
    }

    @Published private(set) var page: Page?
    @Published var settingsSection = SettingsSection.appearance
    /// Whether the log in the settings is open.
    @Published var showsLogs = false
    /// The width the user gave the panel. The window may have less room for it.
    @Published var panelWidth: CGFloat
    @Published var showsNewTabMenu = false
    private(set) var isQuitting = false
    /// Whether the window has restored its tabs, so that the snapshot may be written.
    private var isReady = false
    private var isRestoring = false
    /// Local tabs that opened while the app starts. Their programs wait until the panel has its place.
    private var waitingTabs: [TerminalSession] = []
    private(set) var hasStarted = false
    /// The last connection that failed, for the support bundle.
    var lastFailure: FailedAttempt?

    private static let noSession = UUID()
    private var localFiles: [UUID: LocalFiles] = [:]
    private var launches: [UUID: LaunchRun] = [:]
    // The state of `AppModel+Launch`.
    var launchTask: Task<Void, Never>?
    var launchedCommand: Task<CommandResult, Error>?
    var waitingLaunches = 0
    var openingLaunches = 0
    var hasLaunchedHost = false
    private var settingsWatch: AnyCancellable?
    private var snapshotTask: Task<Void, Never>?
    private var panelTask: Task<Void, Never>?

    init() {
        panelWidth = CGFloat(settings.current.rightPanelWidth)
        workspace.canFocus = { [weak self] in
            guard let self, !coversTerminals else { return false }
            // While another app is in front there is no key window, but a field of the page still has the keyboard.
            let windows = [NSApp.keyWindow, workspace.activeSession?.view.window]
            return DialogCenter.shared.current == nil && (page == nil || !windows.contains { $0?.firstResponder is NSTextView })
        }
        workspace.onChange = { [weak self] in self?.workspaceChanged() }
        workspace.onAutoClose = { [weak self] in self?.closedByItself($0) }
        // The new value is not in place yet when this is called.
        settingsWatch = settings.$current.scan((settings.current, settings.current)) { ($0.1, $1) }.dropFirst()
            .receive(on: DispatchQueue.main).sink { [weak self] in self?.settingsChanged(from: $0.0, to: $0.1) }
    }

    /// Open screens follow the settings at once. Views read the language and the theme by themselves.
    private func settingsChanged(from old: AppSettings, to new: AppSettings) {
        guard !isQuitting else { return }
        func isChanged<Value: Equatable>(_ paths: KeyPath<AppSettings, Value>...) -> Bool { paths.contains { old[keyPath: $0] != new[keyPath: $0] } }
        if isChanged(\.theme, \.terminalTheme, \.terminalFontFamily, \.terminalCursorStyle, \.language) || isChanged(\.terminalFontSize, \.terminalScrollbackLines)
            || isChanged(\.terminalCursorBlink, \.terminalContrastCorrection, \.terminalBackspaceSendsControlH, \.terminalScreenReaderMode) {
            for session in workspace.sessions.values { session.view.apply(new) }
        }
        home.applyDefaults(port: isChanged(\.defaultSshPort), keepAlive: isChanged(\.defaultKeepAliveSeconds))
        if isChanged(\.historyRetentionDays) { hosts.reload() }
        if isChanged(\.restoreWorkspaceOnStartup) { if new.restoreWorkspaceOnStartup { saveSnapshot() } else { WorkspaceSnapshot().save() } }
        // Elsewhere the panel and the window lead and the settings follow.
        guard page == .settings else { return }
        if isChanged(\.rightPanelWidth) { panelWidth = CGFloat(new.rightPanelWidth) }
        if isChanged(\.mainWindowWidth, \.mainWindowHeight), new.mainWindowWidth > 0 || new.mainWindowHeight > 0,
           let window = NSApp.windows.first(where: { $0.identifier == Self.windowID }), !window.styleMask.contains(.fullScreen) {
            // A side that is still automatic keeps what the window has now.
            let now = window.contentLayoutRect.size
            window.setContentSize(NSSize(width: new.mainWindowWidth > 0 ? CGFloat(new.mainWindowWidth) : now.width,
                                         height: new.mainWindowHeight > 0 ? CGFloat(new.mainWindowHeight) : window.frame.height))
        }
    }

    // MARK: - Pages

    /// Multi Command and the settings lie over the terminals. They run on, but take no keys and no clicks.
    var coversTerminals: Bool { page == .multi || page == .settings }
    /// These pages take the place of the sessions below the tabs, so nothing may happen to a session that the user does not see.
    var hidesTabs: Bool { coversTerminals }

    /// The button in the rail. On an open page it closes the page.
    func toggle(_ page: Page) { if self.page == page { closePage() } else { open(page) } }

    func open(_ page: Page) {
        guard self.page != page else { return }
        // The syllable that is being composed goes to the terminal before a field of the page takes the keyboard.
        workspace.activeSession?.view.commitComposition()
        leavePage()
        self.page = page
        // A page and the tools of a session use the same place.
        workspace.closeSections()
        if page == .home { home.moveFocus(to: home.host.isEmpty ? .host : home.focus) }
        if page == .hosts { hosts.reload() }
        if page == .multi { multi.clearSelection() }
        if hidesTabs { workspace.releaseKeyboard() }
        panelChanged()
    }

    func openHostsAndSearch() {
        toggle(.hosts)
        if page == .hosts { hosts.searchCount += 1 }
    }

    func openSettings(_ section: SettingsSection) {
        settingsSection = section
        open(.settings)
    }

    func closePage() {
        guard page != nil else { return }
        leavePage()
        page = nil
        if workspace.sessions.isEmpty, !isQuitting { page = .home }
        panelChanged()
        workspace.focusActive()
    }

    private func leavePage() {
        if page == .home { home.clearSecrets() }
        if page == .settings { settings.save() }
    }

    /// Shows the tabs, with what the selected one had open beside it.
    func showSession() { if page != nil { leavePage(); page = nil; panelChanged() } }

    /// A new tab leaves the open page beside it, as only the user closes that. A page that hides the tabs makes way.
    /// The keyboard goes to the new tab, also from a field of the page.
    func makeWayForNewTab() {
        if hidesTabs { showSession() }
        guard let window = NSApp.windows.first(where: { $0.identifier == Self.windowID }), window.firstResponder is NSTextView else { return }
        window.makeFirstResponder(nil)
    }

    /// The tools of the selected SSH session.
    func show(_ section: TerminalSession.Section?, of session: TerminalSession? = nil) {
        guard let session = session ?? workspace.activeSession else { return }
        showSession()
        session.section = session.isRemote ? section : nil
        if section == nil { workspace.focusActive() }
        panelChanged()
    }

    /// ⌥⌘1 to ⌥⌘9, in the order of the rail and then the tools of the session.
    func navigate(_ number: Int) {
        switch number {
        case 2: openHostsAndSearch()
        case 8:
            guard workspace.activeSession != nil else { return }
            show(nil)
        case 9:
            if workspace.activeSession?.isRemote == true {
                // The field of a page that closes would keep the keyboard. One of the files themselves does keep it.
                let comesFromPage = page != nil
                show(.files)
                if comesFromPage { workspace.focusActive() }
            } else if page != .transfers { open(.transfers) }
        default: if let page = Page(rawValue: number) { toggle(page) }
        }
    }

    // MARK: Panel

    private func panelChanged() {
        guard isReady, !isQuitting else { return }
        panelTask?.cancel()
        panelTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(600))
            guard let self, !Task.isCancelled else { return }
            savePanel()
        }
    }

    private func savePanel() {
        let section = workspace.activeSession?.section
        let kind: String? = switch page {
        case .transfers: "Files"
        case .commands: "Commands"
        case .settings: nil
        case .some: ""
        case nil: section == .files ? "Files" : section == .commands ? "Commands" : section == .tunnels ? "" : nil
        }
        settings.change {
            $0.rightPanelOpen = kind != nil
            if let kind { $0.rightPanelKind = kind }
        }
    }

    func resizePanel(to width: CGFloat) {
        panelWidth = width
        panelTask?.cancel()
        panelTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(600))
            guard let self, !Task.isCancelled else { return }
            settings.change { $0.rightPanelWidth = Int(self.panelWidth) }
        }
    }

    // MARK: - Tabs

    /// The user picked a tab. An open page stays.
    func choose(_ id: UUID) {
        if page != nil { workspace.sessions[id]?.section = nil }
        workspace.select(id)
    }

    @discardableResult
    func openLocal(_ kind: TerminalSession.Kind = .local, launch: LaunchRun? = nil, prepare: (TerminalSession) -> Void = { _ in }) async -> TerminalSession? {
        guard workspace.canOpen else {
            await DialogCenter.shared.tell(T("탭 개수 제한", "Tab limit"),
                T("탭은 최대 \(Workspace.maximumTabs)개까지 열 수 있습니다. 탭을 닫고 다시 시도하세요.",
                  "You can open up to \(Workspace.maximumTabs) tabs. Close a tab and try again."))
            return nil
        }
        if isReady { makeWayForNewTab() }
        let session = workspace.add(kind)
        prepare(session)
        launch?.adopt(session)
        if isReady { session.start() } else { waitingTabs.append(session) }
        workspace.focusActive()
        return session
    }

    /// Opens a program from one line. False if there is no room for a tab.
    func open(_ command: LaunchCommand, name: String) async -> Bool {
        guard await openLocal(.command(command, name: name)) != nil else { return false }
        try? LauncherStore.shared.record(command, name: name)
        hosts.reload()
        return true
    }

    /// Opens a tab and waits until the server answers or does not. As with SSH, a host is saved only once it was reached.
    /// - Parameter old: The tab that is reconnected.
    @discardableResult
    func openTelnet(_ request: TelnetRequest, launch: LaunchRun? = nil, reconnecting old: TerminalSession? = nil) async -> TerminalSession? {
        let endpoint = request.endpoint
        if !settings.current.telnetPlaintextAcknowledged {
            let answer = await DialogCenter.shared.ask(T("Telnet은 암호화되지 않습니다", "Telnet is not encrypted"),
                "\(endpoint)\n\n" + T("Telnet은 입력한 사용자 이름과 비밀번호를 포함한 모든 내용을 네트워크에 평문으로 보냅니다. 같은 경로에 있는 누구나 읽거나 바꿀 수 있습니다. 신뢰하는 네트워크에서만 사용하세요.\n\n계속하면 이 안내는 다시 표시되지 않습니다.",
                                      "Telnet sends everything in plaintext, including any username and password you type. Anyone on the path can read or change it. Use it only on a network you trust.\n\nIf you continue, this notice is not shown again."),
                primary: T("이해했으며 연결", "I understand, connect"))
            guard answer == .primary, !isQuitting else {
                launch?.finish(.cancelled)
                return nil
            }
            settings.change { $0.telnetPlaintextAcknowledged = true }
        }
        let began = Date.now
        guard let session = await openLocal(.telnet(endpoint), launch: launch, prepare: {
            ($0.displayName, $0.telnetHostID) = (request.displayName, request.hostID)
            if let encoding = request.encoding { $0.encoding = encoding }
        }) else { return nil }
        for await state in session.$state.values where state != .opening { break }
        await reached(session, request, since: began)
        if let old, session.opened != nil, workspace.sessions[old.id] != nil, workspace.sessions[session.id] != nil { replace(old.id, with: session) }
        return session
    }

    private func reached(_ session: TerminalSession, _ request: TelnetRequest, since began: Date) async {
        let isOpen = session.opened != nil
        var id = request.hostID
        do {
            if isOpen, request.savesHost {
                // A host that was an SSH one until now leaves its sign-in behind.
                let saved = try HostStore.shared.save(request.profile, id: id, secret: nil)
                id = saved.id
                (session.displayName, session.telnetHostID) = (saved.displayName, id)
            }
            if isOpen, let id { try HostStore.shared.markConnected(id) }
            var isCancelled = false
            if !isOpen, workspace.sessions[session.id] == nil { isCancelled = true }
            try HistoryStore.shared.append(HistoryEntry(
                alias: request.displayName.isEmpty ? request.endpoint.host : request.displayName, host: request.endpoint.host, port: request.endpoint.port, tags: request.tags,
                outcome: isOpen ? .success : isCancelled ? .cancelled : .failed, milliseconds: Int(Date.now.timeIntervalSince(began) * 1000), hostID: id, isTelnet: true))
        } catch {
            await DialogCenter.shared.tell(T("호스트 저장 실패", "Could not save host"),
                T("저장 호스트나 접속 기록을 남기지 못했습니다. 연결은 그대로입니다.", "The saved host or the history could not be written. The connection is not affected."))
        }
        hosts.reload()
    }

    /// The files of this Mac, one browser per local tab.
    func localFiles(for session: TerminalSession?) -> LocalFiles {
        let id = session?.id ?? Self.noSession
        if let files = localFiles[id] { return files }
        let files = LocalFiles()
        localFiles[id] = files
        return files
    }

    func savedHost(_ host: HostProfile, for session: TerminalSession) {
        session.ssh?.saved(as: host)
        workspaceChanged()
    }

    /// A host got another name, group, tags or environment while it is open.
    func organized(_ id: String) {
        guard let host = try? HostStore.shared.host(id) else { return }
        for session in workspace.sessions.values where (session.ssh?.request.hostID ?? session.telnetHostID) == id {
            session.displayName = host.displayName
            session.ssh?.organized(as: host)
        }
    }

    func adopt(_ run: LaunchRun, for session: TerminalSession) { launches[session.id] = run }

    // MARK: Closing

    /// What would be lost with these tabs, one line per tab.
    private func losses(_ sessions: [TerminalSession]) -> [String] {
        sessions.compactMap { session in
            guard let files = session.files else { return nil }
            var parts: [String] = []
            let active = files.rows.count(where: \.isActive)
            if active > 0 { parts.append(T("전송 \(active)개", "\(active) transfer(s)")) }
            if MultiTransfers.shared.isTarget(session.id) { parts.append(T("다중 서버 전송 대상", "multi-server transfer target")) }
            if !files.edits.isEmpty { parts.append(T("편집본 있음", "open edits")) }
            if files.hasPendingEdits { parts.append(T("미반영 변경", "unapplied changes")) }
            return parts.isEmpty ? nil : "\(session.name): \(parts.joined(separator: " · "))"
        }
    }

    private func confirmClosing(_ sessions: [TerminalSession], isWindow: Bool) async -> Bool {
        var lines = losses(sessions)
        if isWindow, MultiTransfers.shared.isRunning { lines.append(T("다중 서버 전송 진행 중", "A multi-server transfer is running")) }
        guard !lines.isEmpty else { return true }
        let browsers = sessions.compactMap(\.files)
        browsers.forEach { $0.suspendsEdits = true }
        defer { browsers.forEach { $0.suspendsEdits = false } }
        let folder = NSString(string: RemoteEdit.root.path).abbreviatingWithTildeInPath
        return await DialogCenter.shared.ask(isWindow ? T("Sutty 종료", "Quit Sutty") : T("서버 연결 종료", "Close server connection"),
            lines.joined(separator: "\n") + "\n\n" + T("진행 중인 전송을 중단합니다. 외부 편집기에서 저장하지 않은 내용은 감지할 수 없으므로 먼저 저장하세요. 편집본은 아래 폴더에 보관됩니다.\n\(folder)",
                                                       "Active transfers will stop. Unsaved changes in an external editor cannot be detected, so save them first. Edited copies are kept in the folder below.\n\(folder)"),
            primary: T("중단하고 닫기", "Stop and close"), close: T("계속 작업", "Keep working")) == .primary
    }

    /// The user closes a tab. No shell is opened in its place: that was never asked for.
    func close(_ id: UUID) async {
        guard let session = workspace.sessions[id] else { return }
        if isLastLaunch(id), workspace.sessions.count == 1 { return endApp() }
        guard await confirmClosing([session], isWindow: false), workspace.sessions[id] != nil else { return }
        workspace.close(id)
        cleanUp(id)
        leftWithoutTabs()
    }

    /// ⌘W. On a page that hides the tabs it closes the page.
    func closeActive() async { if hidesTabs { closePage() } else if let id = workspace.layout.active.selected { await close(id) } else { workspace.closeActive() } }

    private func closedByItself(_ id: UUID) {
        let isLaunch = isLastLaunch(id)
        cleanUp(id)
        if isLaunch, workspace.sessions.isEmpty, !isQuitting { endApp() } else { leftWithoutTabs() }
    }

    /// Whether the window goes with its last tab. A request that is about to add a tab keeps it.
    static func quitsWithLastTab(isEnabled: Bool, incoming: Int) -> Bool { isEnabled && incoming == 0 }

    /// After a tab has closed, by hand or by itself. An empty window shows Home, or quits if the user chose that.
    private func leftWithoutTabs() {
        guard workspace.sessions.isEmpty, !isQuitting else { return }
        if Self.quitsWithLastTab(isEnabled: settings.current.closeApplicationWithLastSession, incoming: waitingLaunches + openingLaunches) {
            endApp()
        } else if Launch.mode == .host {
            closeIfIdle()
        } else if page == nil {
            open(.home)
        }
    }

    /// The window that a request opened closes with the tab of the request.
    private func isLastLaunch(_ id: UUID) -> Bool { isLaunchWindow && waitingLaunches == 0 && launches[id] != nil }

    /// A reconnected tab goes beside the old one, which stays with its output. One that never opened shows nothing worth keeping
    /// and makes way. Whoever waits for the old one now waits for the new one.
    func replace(_ old: UUID, with new: TerminalSession) {
        let keepsOld = workspace.sessions[old]?.opened != nil
        if let pane = workspace.layout.pane(of: old), let index = pane.tabs.firstIndex(of: old) { workspace.move(new.id, to: pane.id, at: keepsOld ? index + 1 : index) }
        if !keepsOld { workspace.close(old) }
        if let run = launches.removeValue(forKey: old), workspace.sessions[new.id] != nil {
            run.move(to: new)
            launches[new.id] = run
        }
        if !keepsOld { cleanUp(old) }
    }

    private func cleanUp(_ id: UUID) {
        localFiles[id] = nil
        launches.removeValue(forKey: id)?.complete()
    }

    // MARK: Panes

    func split(_ direction: SplitDirection) {
        guard !hidesTabs else { return }
        let check = workspace.splitCheck(direction)
        guard check == .allowed else { return Notices.shared.show(Self.describe(check), seconds: 3) }
        workspace.split(direction)
    }

    func mergePanes() { if !hidesTabs { workspace.merge() } }

    static func describe(_ check: PaneLayout.SplitCheck) -> String {
        switch check {
        case .allowed: ""
        case .tooManyColumns: T("좌우 최대 4열입니다.", "At most 4 columns.")
        case .tooManyRows: T("상하 최대 2행입니다.", "At most 2 rows.")
        case .tooSmall: T("분할할 공간이 부족합니다.", "Not enough space to split.")
        }
    }

    // MARK: - Starting and ending

    /// Brings back the tabs of the last time, or opens a shell.
    func start(restoresWorkspace: Bool = true) async {
        guard !hasStarted else { return }
        hasStarted = true
        if isLaunchWindow {
            isReady = true
            return await startLaunch()
        }
        // Requests of other processes wait until the tabs are back.
        let restoring = Task { if restoresWorkspace { await restore() } }
        launchTask = restoring
        serve()
        await restoring.value
        if workspace.sessions.isEmpty { await openLocal() }
        isReady = true
        let panel = settings.current
        if panel.rightPanelOpen, page == nil {
            open(panel.rightPanelKind == "Files" ? .transfers : panel.rightPanelKind == "Commands" ? .commands : .home)
        }
        // A shell that starts with more columns than the panel leaves it shows the mark of zsh for a missing line end.
        if page != nil, !waitingTabs.isEmpty {
            let area = workspace.area
            for _ in 0..<20 where workspace.area == area { try? await Task.sleep(for: .milliseconds(10)) }
        }
        for session in waitingTabs {
            workspace.fit(session)
            session.start()
        }
        waitingTabs = []
        workspaceChanged()
    }

    private func restore() async {
        let snapshot = WorkspaceSnapshot.load()
        guard settings.current.restoreWorkspaceOnStartup, !snapshot.tabs.isEmpty else { return }
        let hosts = snapshot.tabs.count(where: \.isHost)
        if settings.current.confirmWorkspaceRestore || hosts > 0 {
            let answer = await DialogCenter.shared.ask(T("이전 작업공간 복원", "Restore previous workspace"),
                T("로컬 탭 \(snapshot.tabs.count - hosts)개와 SSH 탭 \(hosts)개를 복원할까요?\n\nSSH 탭은 저장 호스트로 새 셸을 엽니다. 이전 명령을 재실행하거나 터널을 시작하지 않습니다.",
                  "Restore \(snapshot.tabs.count - hosts) local tab(s) and \(hosts) SSH tab(s)?\n\nSSH tabs open a new shell from the saved host. Earlier commands are not run again and tunnels are not started."),
                primary: T("복원", "Restore"), close: T("새로 시작", "Start fresh"))
            guard answer == .primary else {
                // Quitting closes the question too, but that is no answer.
                if !isQuitting { WorkspaceSnapshot().save() }
                return
            }
        }
        isRestoring = true
        defer { isRestoring = false }
        var opened: [(index: Int, id: UUID)] = []
        for (index, tab) in snapshot.tabs.enumerated() {
            let session = tab.isHost ? await openHost(tab.savedHostId, purpose: .restore) : await openLocal(tab.localShell == "CommandPrompt" ? .bash : .local)
            if let session, workspace.sessions[session.id] != nil { opened.append((index, session.id)) }
        }
        let selected = opened.first { $0.index == snapshot.selectedIndex } ?? opened.last { $0.index < snapshot.selectedIndex } ?? opened.first
        if let selected { workspace.select(selected.id) }
    }

    private func workspaceChanged() {
        guard isReady, !isRestoring, !isQuitting else { return }
        snapshotTask?.cancel()
        snapshotTask = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(500))
            guard let self, !Task.isCancelled else { return }
            saveSnapshot()
        }
    }

    func saveSnapshot() {
        guard isReady, !isLaunchWindow else { return }
        guard settings.current.restoreWorkspaceOnStartup else { return WorkspaceSnapshot().save() }
        var snapshot = WorkspaceSnapshot()
        for session in workspace.ordered.prefix(Workspace.maximumTabs) {
            switch session.kind {
            case .local, .bash: snapshot.tabs.append(.init(kind: "LocalTerminal", localShell: session.kind == .bash ? "CommandPrompt" : "PowerShell"))
            case .ssh:
                guard let request = session.ssh?.request, let id = request.hostID, !request.isOneTimeBastion, request.mode == .integrated else { continue }
                snapshot.tabs.append(.init(kind: "SavedHost", savedHostId: id))
            case .command, .telnet: continue
            }
            if session.id == workspace.layout.active.selected { snapshot.selectedIndex = snapshot.tabs.count - 1 }
        }
        snapshot.save()
    }

    /// Asks about work in progress, then ends every session. False if the user stays.
    func quit() async -> Bool {
        guard !isQuitting else { return true }
        if DialogCenter.shared.current != nil { DialogCenter.shared.cancelAll() }
        guard await confirmClosing(workspace.ordered, isWindow: true) else { return false }
        saveSnapshot()
        isQuitting = true
        DialogCenter.shared.cancelAll()
        home.clearSecrets()
        settings.save()
        MultiTransfers.shared.cancel()
        launchedCommand?.cancel()
        chats.close()
        await workspace.closeAll()
        for run in launches.values { run.complete() }
        launches = [:]
        return true
    }
}

/// The tabs to bring back at the next start: shells of this Mac and saved hosts, never a command or a secret.
struct WorkspaceSnapshot: Codable, Equatable {
    struct Tab: Codable, Equatable {
        var kind = "LocalTerminal"
        var savedHostId = ""
        var localShell = "PowerShell"
        var isHost: Bool { kind == "SavedHost" }
    }

    var version = 1
    var tabs: [Tab] = []
    var selectedIndex = -1
    var savedAtUtc = Date.now

    static let file = AppFolder.file("workspace.json")

    private static let coders: (JSONEncoder, JSONDecoder) = {
        let coders = (AppSettings.makeEncoder(), AppSettings.makeDecoder())
        coders.0.dateEncodingStrategy = .iso8601
        coders.1.dateDecodingStrategy = .custom { decoder in
            let text = try decoder.singleValueContainer().decode(String.self)
            return Database.date(text) ?? .now
        }
        return coders
    }()

    static func load(from file: URL = file) -> WorkspaceSnapshot {
        guard let data = try? Data(contentsOf: file), let found = try? coders.1.decode(WorkspaceSnapshot.self, from: data) else { return .init() }
        var snapshot = WorkspaceSnapshot()
        snapshot.tabs = found.tabs.prefix(Workspace.maximumTabs).compactMap { tab in
            switch tab.kind.lowercased() {
            case "localterminal": Tab(localShell: tab.localShell.lowercased() == "commandprompt" ? "CommandPrompt" : "PowerShell")
            case "savedhost" where HostProfile.isValid(id: tab.savedHostId): Tab(kind: "SavedHost", savedHostId: tab.savedHostId, localShell: "")
            default: nil
            }
        }
        snapshot.selectedIndex = snapshot.tabs.isEmpty ? -1 : min(max(found.selectedIndex, 0), snapshot.tabs.count - 1)
        return snapshot
    }

    func save(to file: URL = file) {
        if tabs.isEmpty { try? FileManager.default.removeItem(at: file) } else if let data = try? Self.coders.0.encode(self) { try? AppFolder.write(data, to: file) }
    }
}

// MARK: - Commands

extension AppModel {
    /// Runs a command of the library in this tab: on a server on a channel of its own, else in the shell.
    func run(_ command: String, in session: TerminalSession?) async {
        guard let session else {
            return await DialogCenter.shared.tell(T("활성 세션 없음", "No active session"),
                T("명령을 실행할 세션이 없습니다. 먼저 서버에 연결하세요.", "There is no session to run the command in. Connect to a server first."))
        }
        guard let runner = session.runner else {
            guard session.state == .open else {
                return await DialogCenter.shared.tell(T("명령 실행 실패", "Command failed"),
                    T("연결이 열려 있지 않아 명령을 보내지 않았습니다.", "The connection is not open, so the command was not sent."))
            }
            session.type(BroadcastCapture.line(command))
            return
        }
        // The result is shown beside the terminal, unless the user went elsewhere meanwhile.
        let page = page
        await runner.run(command)
        if self.page == page, workspace.activeSession === session { show(.commands, of: session) }
    }
}
