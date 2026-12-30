import SwiftUI

/// One command for several tabs: which tabs, what was run, and what came of it on each.
@MainActor
final class MultiCommand: ObservableObject {
    enum Outcome: Equatable { case notStarted, completed, completedWithoutStatus, failed(String), unknown, cancelled, lost }

    struct Result: Equatable {
        var text = ""
        var output = ""
    }

    static let pageSize = 9
    private static let outputLimit = 16_384

    private let workspace: Workspace
    @Published private(set) var page = 0
    @Published private(set) var selected: Set<UUID> = []
    @Published private(set) var results: [UUID: Result] = [:]
    @Published var draft = ""
    @Published private(set) var isRunning = false
    @Published private(set) var canStop = false
    @Published private(set) var status = ""
    @Published private(set) var focusRequest = 0
    private var stops: [UUID: () -> Void] = [:]
    private var isStopped = false

    init(_ workspace: Workspace) { self.workspace = workspace }

    // MARK: Targets

    var sessions: [TerminalSession] { workspace.ordered }
    var pages: Int { max(1, (sessions.count + Self.pageSize - 1) / Self.pageSize) }
    var shown: [TerminalSession] { Array(sessions.dropFirst(page * Self.pageSize).prefix(Self.pageSize)) }
    var targets: [TerminalSession] { shown.filter { selected.contains($0.id) && Self.canRun($0) } }

    static func canRun(_ session: TerminalSession) -> Bool {
        if session.isTelnet { return false }
        return session.ssh.map(\.isConnected) ?? (session.state == .open)
    }

    static func isProduction(_ session: TerminalSession) -> Bool {
        session.ssh?.request.environment == .production || session.ssh?.request.tags.contains { tag in
            let tag = tag.trimmed.lowercased()
            return tag == "prod" || tag == "production" || tag.hasPrefix("prod-") || tag.hasPrefix("prod_")
        } == true
    }

    static func identity(_ session: TerminalSession) -> String { session.endpoint }

    /// Where an SSH exec arrives: the account on the server and the way there.
    private struct Place: Hashable {
        var server: Endpoint, user: String, route: HostRoute.Kind
        var gate = "", gateUser = "", command = "", proxyResolves = false

        init(_ target: SSHTarget) {
            (server, user, route) = (target.login.endpoint, target.login.user, target.route.kind)
            switch target.route {
            case .direct: break
            case .http(let proxy), .socks4(let proxy), .socks5(let proxy):
                // The same name can be another server when the proxy looks it up instead of this Mac.
                (gate, gateUser, proxyResolves) = ("\(proxy.host.trimmed.lowercased()):\(proxy.port)", proxy.user, proxy.resolvesNames)
            case .jump(let login): (gate, gateUser) = (login.endpoint.description, login.user)
            case .command(let text): command = text
            }
        }
    }

    /// Several SSH tabs with the same account on the same server by the same way would each run the command there, so only the
    /// first of them does. What a terminal gets typed belongs to the program in front of each tab, also when two tabs look alike.
    static func once(_ sessions: [TerminalSession]) -> [TerminalSession] {
        var seen = Set<Place>()
        return sessions.filter { session in
            guard let target = session.ssh?.request.target else { return true }
            return seen.insert(Place(target)).inserted
        }
    }

    /// Two tabs that look alike get the number of their place.
    func suffix(_ session: TerminalSession) -> String {
        let key = { (session: TerminalSession) in session.name + "\n" + Self.identity(session) }
        guard sessions.count(where: { key($0) == key(session) }) > 1, let index = sessions.firstIndex(where: { $0 === session }) else { return "" }
        return " #\(index + 1)"
    }

    func title(_ session: TerminalSession) -> String { session.name + suffix(session) }

    func select(_ session: TerminalSession, _ isOn: Bool) {
        if isOn, Self.canRun(session), shown.contains(where: { $0 === session }) { selected.insert(session.id) } else { selected.remove(session.id) }
    }

    func selectPage() { selected = Set(shown.filter(Self.canRun).map(\.id)) }
    func clearSelection() { selected = [] }

    func move(_ offset: Int) {
        let next = min(max(page + offset, 0), pages - 1)
        guard next != page else { return }
        (page, selected) = (next, [])
    }

    /// A tab opened, closed or changed its state. What cannot be a target any more is not selected.
    func refresh() {
        if page >= pages { (page, selected) = (pages - 1, []) }
        let able = Set(shown.filter(Self.canRun).map(\.id)), open = Set(sessions.map(\.id))
        if !selected.isSubset(of: able) { selected.formIntersection(able) }
        if results.keys.contains(where: { !open.contains($0) }) { results = results.filter { open.contains($0.key) } }
        objectWillChange.send()
    }

    // MARK: Running

    /// Takes the keyboard to the command field.
    func focus() { focusRequest += 1 }

    func runDraft() {
        let command = Self.normalized(draft)
        guard !command.isEmpty else { return }
        Task { await run(command, fromDraft: true) }
    }

    static func normalized(_ text: String) -> String { text.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n").trimmed }

    /// Returns whether the user approved it.
    @discardableResult
    func run(_ command: String, fromDraft: Bool = false) async -> Bool {
        guard !isRunning else {
            status = T("이미 다른 브로드캐스트가 실행 중입니다.", "Another broadcast is already running.")
            return false
        }
        (isRunning, isStopped, status) = (true, false, T("대상과 명령 확인 중…", "Reviewing targets and command…"))
        defer { (isRunning, canStop) = (false, false) }
        guard let (targets, encodings, skipped) = await approve(command) else { return false }
        if fromDraft, Self.normalized(draft) == command { draft = "" }
        for target in skipped { results[target.id] = Result(text: T("중복 SSH · 실행 제외", "Duplicate SSH · skipped")) }
        canStop = true
        status = T("승인한 대상 \(targets.count)개 실행 중 · 끝나거나 취소할 때까지 대기", "Running on \(targets.count) approved targets · waiting until they end or you cancel")
        for target in targets { results[target.id] = Result(text: T("대기", "waiting"), output: header(target, command)) }
        await withTaskGroup(of: Void.self) { group in
            for (target, encoding) in zip(targets, encodings) { group.addTask { await self.run(command, on: target, encoding) } }
        }
        status = T("대상별 응답 대기가 끝났습니다. 결과·종료 코드·미확정 상태를 확인하세요. 자동 재실행하지 않습니다.",
                   "Finished waiting for each target. Check results, exit codes and uncertain outcomes. No automatic replay.")
        return true
    }

    func stop() {
        guard canStop else { return }
        (canStop, isStopped) = (false, true)
        stops.values.forEach { $0() }
    }

    private func header(_ session: TerminalSession, _ command: String) -> String {
        suffix(session).isEmpty ? "$ \(command)" : "\(title(session)) · \(Self.identity(session))\n$ \(command)"
    }

    /// - Parameter encoding: The one that the tab had when the user approved it. A later change is for later commands.
    private func run(_ command: String, on session: TerminalSession, _ encoding: TerminalEncoding) async {
        results[session.id]?.text = T("실행 중", "running")
        let head = header(session, command)
        // Only this target reads it otherwise. The others get the command.
        let canBeSent = encoding.encode(Array(command.utf8)) != nil
        var (outcome, output) = isStopped || !canBeSent ? (.notStarted, canBeSent ? "" : encoding.refusal) : await wait(for: session, command, encoding)
        if outcome == .unknown || outcome == .cancelled {
            output += "\n" + T("대기를 끝냈지만 작업 종료는 확인되지 않았습니다. 대상 서버·터미널에서 결과를 확인한 뒤 다음 실행을 결정하세요. 자동 재실행하지 않습니다.",
                               "Stopped waiting; termination is unconfirmed. Check the target server or terminal before deciding to run again. No automatic replay.")
        }
        if outcome == .lost {
            output += "\n" + T("연결이나 터미널이 끊겨 작업 종료를 확인하지 못했습니다. 대상 서버·터미널에서 결과를 확인한 뒤 다음 실행을 결정하세요. 자동 재실행하지 않습니다.",
                               "The connection or terminal was lost; termination is unconfirmed. Check the target server or terminal before deciding to run again. No automatic replay.")
        }
        if output.trimmed.isEmpty { output = T("(출력 없음)", "(no output)") }
        if output.count > Self.outputLimit { output = output.prefix(Self.outputLimit) + "\n" + T("[출력 잘림]", "[output truncated]") }
        let text = switch outcome {
        case .notStarted: T("미실행", "not started")
        case .completed: T("완료 · exit 0", "complete · exit 0")
        case .completedWithoutStatus: T("완료 · 종료 코드 미확인", "complete · exit code unknown")
        case .failed(let reason): T("실패", "failed") + " · \(reason)"
        case .cancelled: T("취소 요청 · 종료 미확인", "cancellation requested · termination unknown")
        case .unknown: T("응답 불명 · 확인 필요", "response unknown · check target")
        case .lost: T("연결 끊김 · 종료 미확인", "disconnected · termination unknown")
        }
        guard workspace.sessions[session.id] != nil else { return }
        results[session.id] = Result(text: text, output: "\(head)\n\n\(output)")
    }

    /// Ends with the answer, when the user stops waiting, or when the connection or terminal is lost. There is no time limit:
    /// a command that takes long goes on, and only the user ends it.
    private func wait(for session: TerminalSession, _ command: String, _ encoding: TerminalEncoding) async -> (Outcome, String) {
        await withCheckedContinuation { continuation in
            var isOver = false
            var work: Task<Void, Never>?
            @MainActor func end(_ outcome: Outcome, _ output: String = "") {
                guard !isOver else { return }
                isOver = true
                stops[session.id] = nil
                work?.cancel()
                continuation.resume(returning: (outcome, output))
            }
            stops[session.id] = { end(.cancelled) }
            work = Task {
                do {
                    let result = try await Self.execute(command, on: session, encoding)
                    let outcome: Outcome = if result.signal == "CANCELLED" { .unknown } else if result.isSuccess { .completed }
                        else if let status = result.status { .failed("exit \(status)") } else if let signal = result.signal, !signal.isEmpty { .failed(signal) }
                        else { .completedWithoutStatus }
                    end(outcome, result.combined)
                } catch { end(.lost, error.localizedDescription) }
            }
        }
    }

    /// On a server on a channel of its own. In another terminal by typing, with marks around the output.
    /// - Parameter encoding: Only for a server. Without it, the one that the tab has now.
    static func execute(_ command: String, on session: TerminalSession, _ encoding: TerminalEncoding? = nil) async throws -> CommandResult {
        if let ssh = session.ssh {
            guard let connection = ssh.connection, ssh.isConnected else { throw InvalidValue(T("연결되어 있지 않습니다.", "Not connected.")) }
            return try await connection.execute(command, encoding: encoding ?? session.encoding)
        }
        guard session.state == .open else { throw InvalidValue(T("터미널이 열려 있지 않습니다.", "The terminal is not open.")) }
        let capture = BroadcastCapture(), tap = UUID()
        session.taps[tap] = { capture.feed($0) }
        session.type(capture.input(command))
        let closing = Task { [weak session] in
            while !Task.isCancelled, session?.state == .open { try? await Task.sleep(for: .milliseconds(500)) }
            if !Task.isCancelled { capture.finish(nil) }
        }
        defer { closing.cancel() }
        let output = await withTaskCancellationHandler { await capture.wait() } onCancel: {
            Task { @MainActor in
                // The program may still be running. Two seconds later the capture ends with what came until then.
                if session.state == .open { session.type("\u{3}") }
                try? await Task.sleep(for: .seconds(2))
                capture.finish(capture.partial)
            }
        }
        session.taps[tap] = nil
        guard let output else { throw InvalidValue(T("터미널이 닫혔습니다.", "The terminal closed.")) }
        return CommandResult(output: output)
    }

    // MARK: Approval

    /// - Returns: Where the command runs, what each of those reads and writes, and the checked tabs that another one stands for.
    private func approve(_ command: String) async -> ([TerminalSession], [TerminalEncoding], [TerminalSession])? {
        status = T("실행하지 않았습니다. 초안을 유지합니다.", "Not executed. Draft retained.")
        let checked = self.targets, targets = Self.once(checked)
        let skipped = checked.filter { tab in !targets.contains { $0 === tab } }
        guard !command.trimmed.isEmpty, !command.contains("\0") else {
            status = T("명령이 비어 있거나 NUL 문자를 포함합니다. 초안을 확인하세요.", "The command is empty or contains NUL. Check the retained draft.")
            return nil
        }
        guard !targets.isEmpty else {
            await DialogCenter.shared.tell(T("대상 세션 없음", "No target sessions"),
                T("체크된 대상이 없습니다. 연결된 SSH 또는 실행 중인 터미널을 선택하세요.", "No targets are checked. Select connected SSH sessions or running terminals."))
            return nil
        }
        let connections = targets.map { $0.ssh?.connection }, encodings = targets.map { $0.isRemote ? $0.encoding : .utf8 }
        let lines = targets.map { "\(Self.isProduction($0) ? "[PROD] " : "")[\($0.isRemote ? "SSH exec" : T("터미널 입력", "Terminal input"))] \(title($0)) · \(Self.identity($0))" }
        let typed = targets.count { !$0.isRemote }
        let consent = Box(typed == 0)
        let answer = await DialogCenter.shared.ask(T("일괄 실행 대상·명령 확인", "Review broadcast targets and command"),
                                                   primary: T("\(targets.count)개 대상 승인", "Approve \(targets.count) targets"), width: 560, isPrimaryEnabled: { consent.value }) {
            VStack(alignment: .leading, spacing: 10) {
                DialogText(T("현재 페이지에서 선택한 대상 \(targets.count)개\nSSH exec \(targets.count - typed)개 · 터미널 입력 \(typed)개",
                             "\(targets.count) targets selected on this page\nSSH exec \(targets.count - typed) · terminal input \(typed)"))
                DialogText(lines.joined(separator: "\n"))
                if !skipped.isEmpty {
                    Note(T("같은 계정·호스트·포트·경로의 SSH 탭은 첫 번째 탭에서 한 번만 실행합니다. 제외한 탭 \(skipped.count)개",
                           "SSH runs once per user, host, port and route using the first selected tab. Skipped \(skipped.count) duplicate tab(s)."),
                         .statusAmber, size: 13)
                }
                DialogText(T("SSH exec 대상은 서버의 기본 작업 폴더에서 독립 실행하며 터미널의 cd·환경변수·sudo 상태를 공유하지 않습니다. 명령이 끝나거나 취소할 때까지 기다리며, 취소·연결 끊김이 작업 종료를 보장하지 않습니다.",
                             "SSH exec targets run independently in the server's default directory without sharing terminal cd, environment, or sudo state. Waits until the command ends or you cancel; cancellation or a lost connection does not guarantee termination."))
                MonoBlock(command)
                if typed > 0 {
                    Note(T("고급: 터미널 입력은 현재 전경 프로그램에 명령·Enter와 앞뒤 echo 출력 표시자를 보냅니다. vim·top·인증 입력 대기 중이면 그 프로그램에 입력될 수 있습니다. 실제 원격 서버와 셸 프롬프트를 직접 확인하세요. 결과는 sh·bash·zsh 문법을 쓰는 셸에서만 읽을 수 있고, 다른 셸이나 프로그램에서는 결과를 읽지 못해 취소할 때까지 기다릴 수 있습니다. 종료 코드는 확인할 수 없고 취소하면 Ctrl+C를 보낼 수 있으며, 작업 종료는 보장하지 않습니다.",
                           "Advanced: terminal input sends the command, Enter, and surrounding echo output markers to the foreground program. In vim, top, or an authentication prompt, that program may receive the input. Verify the actual remote server and shell prompt yourself. The output can be read only from shells with the syntax of sh, bash or zsh; with others the wait can last until you cancel. Exit codes are unavailable. Cancellation may send Ctrl+C and does not guarantee termination."),
                         .statusAmber, size: 13)
                    BoxCheck(box: consent, label: T("선택한 터미널 \(typed)개의 셸 프롬프트와 대상을 확인했으며 이번 입력 전송을 승인합니다.",
                                                     "I checked the shell prompt and target of all \(typed) selected terminals and approve this input transmission."))
                }
            }
        }
        guard answer == .primary, consent.value else { return nil }
        // A tab that was left out still names a production server that the command reaches.
        let production = checked.filter(Self.isProduction)
        if !production.isEmpty {
            let names = production.map { "\(title($0)) · \(Self.identity($0))" }.joined(separator: "\n")
            let answer = await DialogCenter.shared.ask(T("PROD 브로드캐스트 확인", "Confirm PROD broadcast"),
                                                       primary: T("\(targets.count)개 세션에서 실행", "Run on \(targets.count) sessions"), width: 520) {
                VStack(alignment: .leading, spacing: 10) {
                    Note(T("PROD 태그가 있는 \(production.count)개 세션이 포함되어 있습니다.", "This broadcast includes \(production.count) session(s) tagged PROD."), .statusRed, size: 13).fontWeight(.semibold)
                    Note(names, size: 13)
                    MonoBlock(command)
                }
            }
            guard answer == .primary else { return nil }
        }
        // The user read about these very connections. A tab that reconnected meanwhile may be another shell.
        guard zip(targets, connections).allSatisfy({ target, connection in
            workspace.sessions[target.id] === target && Self.canRun(target) && target.ssh?.connection === connection
        }) else {
            status = T("대상이 닫혔거나 연결 상태가 바뀌었습니다. 실행하지 않았습니다. 초안을 유지합니다.",
                       "A target closed or its connection changed. Nothing was executed. Draft retained.")
            return nil
        }
        return (targets, encodings, skipped)
    }
}

// MARK: - Grid

/// The tabs as cells, nine on a page.
struct MultiSessionGrid: View {
    @ObservedObject var workspace: Workspace
    @ObservedObject var multi: MultiCommand
    @Environment(\.palette) private var palette

    private static let spacing: CGFloat = 8

    var body: some View {
        let shown = multi.shown, able = shown.filter(MultiCommand.canRun), selected = multi.targets.count
        VStack(alignment: .leading, spacing: 10) {
            FlowLayout(spacing: 10) {
                Title(T("다중 명령", "Multi command"), size: 15)
                Pill(T("현재 페이지 \(selected) / \(able.count)개 선택 · 열린 탭 \(multi.sessions.count)개", "\(selected) / \(able.count) selected on this page · \(multi.sessions.count) open tabs"),
                     .selection, size: 11)
                Note(T("· SSH exec / 터미널 입력 방식 확인 후 실행", "· review SSH exec / terminal input modes before execution"))
            }
            VStack(alignment: .leading, spacing: 6) {
                FlowLayout(spacing: 8) {
                    Button(T("현재 페이지 선택", "Select page")) { multi.selectPage() }.disabled(selected >= able.count)
                        .help(T("현재 페이지의 연결된 SSH와 실행 중인 터미널을 모두 선택합니다.", "Select all connected SSH sessions and running terminals on this page."))
                    Button(T("전체 해제", "Clear all")) { multi.clearSelection() }.disabled(selected == 0)
                        .help(T("선택한 대상을 모두 해제합니다.", "Clear all selected targets."))
                    if multi.pages > 1 {
                        HStack(spacing: 8) {
                            IconButton("chevron.left", T("이전 세션 페이지", "Previous session page"), size: 30) { multi.move(-1) }.disabled(multi.page == 0)
                            Note(T("\(multi.page + 1) / \(multi.pages) 페이지", "Page \(multi.page + 1) / \(multi.pages)"), size: 12)
                            IconButton("chevron.right", T("다음 세션 페이지", "Next session page"), size: 30) { multi.move(1) }.disabled(multi.page + 1 >= multi.pages)
                        }
                    }
                }
                .buttonStyle(.sutty)
                let local = able.count { !$0.isRemote }
                Note(T("선택 가능: Sutty SSH \(able.count - local)개 · 로컬/외부 터미널 \(local)개. 터미널 입력은 실행 전 별도 승인이 필요합니다. 미연결 \(shown.count - able.count)개는 제외됩니다.",
                       "Available: \(able.count - local) Sutty SSH · \(local) local/external terminals. Terminal input needs separate approval before execution. Excludes \(shown.count - able.count) disconnected tabs.")
                    + (multi.pages > 1 ? "\n" + T("페이지를 바꾸면 대상 선택이 해제됩니다.", "Changing pages clears the target selection.") : ""))
            }
            GeometryReader { space in
                let cell = CGSize(width: max(190, ((space.size.width - 2 * Self.spacing) / 3).rounded(.down)), height: max(210, ((space.size.height - 2 * Self.spacing) / 3).rounded(.down)))
                ScrollView([.horizontal, .vertical]) {
                    Grid(horizontalSpacing: Self.spacing, verticalSpacing: Self.spacing) {
                        ForEach(0..<3) { row in
                            GridRow {
                                ForEach(0..<3) { column in
                                    let index = row * 3 + column
                                    Group {
                                        if index < shown.count { MultiCell(session: shown[index], multi: multi) } else {
                                            Text(verbatim: T("비어 있음", "empty")).font(.system(size: 12)).foregroundStyle(palette[.textMuted])
                                                .frame(maxWidth: .infinity, maxHeight: .infinity)
                                                .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
                                        }
                                    }
                                    .frame(width: cell.width, height: cell.height)
                                }
                            }
                        }
                    }
                }
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 12).background(palette[.panelBg])
        .onAppear(perform: multi.refresh)
        .onChange(of: workspace.sessions.count) { multi.refresh() }
    }
}

private struct MultiCell: View {
    @ObservedObject var session: TerminalSession
    @ObservedObject var multi: MultiCommand

    var body: some View {
        if let ssh = session.ssh { Remote(session: session, ssh: ssh, multi: multi) } else { MultiCellContent(session: session, multi: multi, state: local) }
    }

    private var local: (String, Palette.Role) {
        switch session.state {
        case .opening: (T("시작 중…", "starting…"), .statusAmber)
        case .open: (T("로컬 · 실행 중", "local · running"), .statusGreen)
        case .failed: (T("로컬 · 실패", "local · failed"), .statusRed)
        case .disconnected: (T("연결 끊김", "disconnected"), .statusRed)
        case .closed: (T("로컬 · 닫힘", "local · closed"), .statusIdle)
        }
    }

    private struct Remote: View {
        @ObservedObject var session: TerminalSession
        @ObservedObject var ssh: SSHSession
        @ObservedObject var multi: MultiCommand

        private var state: (String, Palette.Role) {
            switch ssh.state {
            case .connecting: (T("연결 중…", "connecting…"), .statusAmber)
            case .connected: (T("연결됨", "connected"), .statusGreen)
            case .disconnecting: (T("연결 종료 중…", "disconnecting…"), .statusAmber)
            case .disconnected: (T("연결 끊김", "disconnected"), .statusIdle)
            case .failed: (T("실패", "failed"), .statusRed)
            }
        }

        var body: some View { MultiCellContent(session: session, multi: multi, state: state) }
    }
}

private struct MultiCellContent: View {
    let session: TerminalSession
    /// Observed here too: what this view is given stays the same when the selection or a result changes.
    @ObservedObject var multi: MultiCommand
    let state: (String, Palette.Role)
    @Environment(\.palette) private var palette

    private var help: String {
        let canRun = MultiCommand.canRun(session)
        if canRun, !session.isRemote {
            return T("선택할 수 있습니다. 실행 시 전경 프로그램으로 문자열·Enter와 출력 표시자를 보냅니다. 셸 프롬프트를 직접 확인하고 별도로 승인해야 합니다.",
                     "Selectable. Execution sends text, Enter, and output markers to the foreground program. Check the shell prompt yourself and explicitly approve terminal input.")
        }
        if canRun {
            return T("독립 SSH 명령 실행 · 터미널의 cd·환경변수·sudo 상태를 공유하지 않습니다.", "Independent SSH execution · terminal cd, environment and sudo state are not shared.")
        }
        if session.isTelnet { return T("Telnet 탭에는 명령 일괄 전송을 사용할 수 없습니다.", "Batch commands are unavailable on Telnet tabs.") }
        return session.isRemote ? T("원래 Sutty SSH 호스트에 연결한 뒤 선택하세요.", "Connect the original Sutty SSH host before selecting it.")
            : T("실행 중인 터미널 탭을 선택하세요.", "Select a running terminal tab.")
    }

    var body: some View {
        let canRun = MultiCommand.canRun(session), result = multi.results[session.id]
        VStack(alignment: .leading, spacing: 5) {
            Check(multi.title(session), isOn: Binding { multi.selected.contains(session.id) } set: { multi.select(session, $0) }).fontWeight(.semibold)
                .disabled(!canRun).help(help).accessibilityIdentifier("multiTarget")
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: MultiCommand.identity(session)).font(.system(size: 11)).help(MultiCommand.identity(session))
                Text(verbatim: session.isRemote ? T("Sutty SSH · 독립 exec 실행", "Sutty SSH · independent exec") : T("터미널 입력 · 실행 전 별도 승인", "Terminal input · requires separate approval"))
                    .font(.system(size: 10)).help(help)
            }
            .foregroundStyle(palette[.textMuted]).lineLimit(1)
            ScrollView {
                Text(verbatim: result?.output ?? "").font(.system(size: 11, design: .monospaced)).foregroundStyle(palette[.textMuted]).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            FlowLayout(spacing: 6) {
                HStack(spacing: 6) {
                    Circle().fill(palette[state.1]).frame(width: 7, height: 7)
                    Text(verbatim: state.0).font(.system(size: 10.5))
                }
                if let text = result?.text, !text.isEmpty { Text(verbatim: text).font(.system(size: 10)) }
            }
            .foregroundStyle(palette[.textMuted])
        }
        .padding(10).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        .background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 8)).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
        .onChange(of: canRun) { multi.refresh() }
    }
}

// MARK: - Panel

struct MultiCommandView: View {
    @ObservedObject var multi: MultiCommand
    @ObservedObject var transfers: MultiTransfers
    @State private var folder = "/tmp"
    @State private var showsTransfers = false
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Expander(T("다중 SFTP 전송", "Multi-server SFTP transfer"), isOpen: $showsTransfers) { transfer }
            broadcast
            CommandPanel(isBroadcast: true) { command, text in
                guard await multi.run(MultiCommand.normalized(text)) else { return false }
                try? CommandLibrary.shared.countUse(command.id)
                return true
            }
            .disabled(multi.isRunning)
        }
        .padding(.horizontal, 16).padding(.top, 8).padding(.bottom, 16)
        .onAppear {
            transfers.countRestored()
            multi.focus()
        }
    }

    private var broadcast: some View {
        VStack(alignment: .leading, spacing: 8) {
            Title(T("명령 일괄 실행", "Broadcast command"), size: 15)
            TextBox(text: $multi.draft, label: T("명령 일괄 실행", "Broadcast command"), fontSize: 12, isMonospaced: true, maximumHeight: 200, isEnabled: !multi.isRunning, focusRequest: multi.focusRequest, onReturn: { line in
                let line = line.replacing(#/\s+$/#, with: "")
                if line.hasSuffix("\\") || line.hasSuffix("`") { return false }
                multi.runDraft()
                return true
            })
            .overlay(alignment: .topLeading) {
                if multi.draft.isEmpty {
                    Text(verbatim: T("선택한 SSH·터미널 대상 · Enter=실행 확인", "Selected SSH/terminal targets · Enter=review")).font(.system(size: 12))
                        .foregroundStyle(palette[.textPlaceholder]).allowsHitTesting(false).accessibilityHidden(true)
                }
            }
            .frame(minHeight: 56, alignment: .topLeading).padding(.horizontal, 10).padding(.vertical, 9)
            .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7)).overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.inputBorder]))
            Note(T("Sutty SSH는 독립 exec로 실행합니다. 로컬·외부 터미널 입력은 실행 전 별도 승인이 필요합니다. 명령이 끝나거나 취소할 때까지 기다립니다.",
                   "Sutty SSH runs independent exec. Local/external terminal input requires separate approval before execution. Waits until the command ends or you cancel."))
            Button(T("대상·명령 확인 후 실행", "Review targets and command")) { multi.runDraft() }.buttonStyle(.sutty(.accent, fills: true)).disabled(multi.isRunning)
                .help(T("동일 SSH 계정·호스트·포트·경로당 한 번 실행", "Run once per SSH user, host, port and route"))
            if multi.isRunning {
                Button(T("취소 요청 · 대기 종료", "Request cancellation · stop waiting")) { multi.stop() }.buttonStyle(.sutty(.standard, fills: true)).disabled(!multi.canStop)
                    .help(T("작업 종료는 보장되지 않습니다. 대상 서버·터미널에서 결과를 확인하세요. 자동 재실행하지 않습니다.",
                            "Termination is not guaranteed. Check the target server or terminal. No automatic replay."))
            }
            if !multi.status.isEmpty {
                HStack(alignment: .firstTextBaseline, spacing: 7) {
                    if multi.isRunning { ProgressView().controlSize(.mini) }
                    Note(multi.status, size: 10.5)
                }
            }
        }
    }

    private var transfer: some View {
        VStack(alignment: .leading, spacing: 7) {
            transferForm.disabled(transfers.isRunning)
            if transfers.isRunning {
                Button(T("전송 중단", "Stop transfers")) { transfers.cancel() }.buttonStyle(.sutty(.standard, fills: true))
                    .help(T("이미 끝난 서버의 파일은 그대로 남습니다.", "Files on servers that have finished stay there."))
            }
            Note(transfers.status ?? T("체크한 SSH 세션만 대상이 됩니다.", "Only checked SSH sessions are targeted."), size: 10.5)
            ForEach(transfers.rows) { row in MultiTransferRow(row: row) }
        }
    }

    private var transferForm: some View {
        VStack(alignment: .leading, spacing: 7) {
            Labeled(T("원격 경로 / 업로드 대상 폴더", "Remote path / upload destination")) { Field("/tmp", text: $folder, isMonospaced: true, size: 11.5) }
            Group {
                Button { upload(folders: false) } label: { Label(T("파일 업로드…", "Upload file…"), systemImage: "arrow.up.doc") }
                Button { upload(folders: true) } label: { Label(T("폴더 업로드…", "Upload folder…"), systemImage: "folder") }
                Button(T("선택 서버들에서 이 경로 다운로드…", "Download this path from selected servers…"), action: download)
                if transfers.canRetry { Button(T("실패한 서버만 재시도", "Retry failed servers only")) { Task { await transfers.retryFailed() } } }
                if transfers.restored > 0 {
                    Button(T("복원된 전송 \(transfers.restored)개 재개", "Resume \(transfers.restored) restored transfer(s)")) { Task { await transfers.resumeRestored(multi.targets) } }
                }
            }
            .buttonStyle(.sutty(.standard, fills: true))
        }
    }

    private var remote: String? {
        guard folder.trimmed.hasPrefix("/") else {
            transfers.status = T("원격 폴더는 /로 시작하는 절대 경로여야 합니다.", "The remote folder must be an absolute path beginning with /.")
            return nil
        }
        return RemotePath.normalized(folder.trimmed)
    }

    private func upload(folders: Bool) {
        guard let remote else { return }
        let panel = NSOpenPanel()
        (panel.canChooseFiles, panel.canChooseDirectories) = (!folders, folders)
        guard panel.runModal() == .OK, let file = panel.url else { return }
        Task { await transfers.start(.upload, source: file.path, destination: remote, on: multi.targets) }
    }

    private func download() {
        guard let remote else { return }
        let panel = NSOpenPanel()
        (panel.canChooseFiles, panel.canChooseDirectories, panel.canCreateDirectories) = (false, true, true)
        guard panel.runModal() == .OK, let folder = panel.url else { return }
        Task { await transfers.start(.download, source: remote, destination: folder.path, on: multi.targets) }
    }
}

private struct MultiTransferRow: View {
    @ObservedObject var row: TransferRow
    @Environment(\.palette) private var palette

    private var symbol: String { switch row.state { case .completed: "checkmark"; case .failed: "exclamationmark.circle"; case .cancelled: "xmark"; default: "arrow.up" } }

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 7) {
                Image(systemName: symbol).font(.system(size: 11)).foregroundStyle(palette[.accentTeal])
                Text(verbatim: row.job.targets[0].name).font(.system(size: 11, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1)
                Spacer(minLength: 0)
                Text(verbatim: row.percent).font(.system(size: 10)).foregroundStyle(palette[.accentTeal])
            }
            HStack(spacing: 6) {
                ProgressLine(fraction: row.fraction).frame(width: 62)
                Text(verbatim: row.details).font(.system(size: 9.5)).foregroundStyle(palette[.textMuted]).lineLimit(2)
            }
        }
        .padding(.horizontal, 8).padding(.vertical, 6).background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 7))
        .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.cardBorder]))
    }
}
