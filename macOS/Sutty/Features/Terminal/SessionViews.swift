import SwiftTerm
import SwiftUI
import UniformTypeIdentifiers

private struct TerminalsAreCoveredKey: EnvironmentKey { static let defaultValue = false }

extension EnvironmentValues {
    /// Whether a page lies over the terminals.
    var terminalsAreCovered: Bool {
        get { self[TerminalsAreCoveredKey.self] }
        set { self[TerminalsAreCoveredKey.self] = newValue }
    }
}

/// Puts the terminal of a session into the window. The view itself belongs to the session.
struct TerminalHost: NSViewRepresentable {
    let view: TerminalSurface
    @Environment(\.terminalsAreCovered) private var isCovered

    final class Holder: NSView {
        var color = NSColor.black { didSet { if color != oldValue { needsDisplay = true } } }
        override func draw(_ dirtyRect: NSRect) {
            color.setFill()
            // A view may be asked to draw beyond its own edges, where the header is.
            bounds.intersection(dirtyRect).fill()
        }
        override func resizeSubviews(withOldSize oldSize: NSSize) { subviews.forEach { $0.frame = bounds } }
    }

    func makeNSView(context: Context) -> Holder { Holder() }

    func updateNSView(_ holder: Holder, context: Context) {
        holder.color = view.nativeBackgroundColor
        // SwiftTerm accepts the keyboard whenever it is offered, such as by the Tab key. A hidden view is never offered it.
        if view.isHidden != isCovered {
            view.isHidden = isCovered
            if !isCovered { view.needsDisplay = true }
        }
        guard view.superview !== holder else { return }
        holder.subviews.forEach { $0.removeFromSuperview() }
        view.removeFromSuperview()
        view.frame = holder.bounds
        holder.addSubview(view)
    }
}

/// What a pane shows for its selected tab.
struct SessionContent: View {
    @ObservedObject var session: TerminalSession
    let model: AppModel

    var body: some View {
        if let ssh = session.ssh { SSHSessionView(session: session, ssh: ssh, model: model) } else { LocalSessionView(session: session, model: model) }
    }
}

/// The name of a tab's endpoint, and the folder its shell is in.
private struct EndpointLine: View {
    let title: String
    let path: String
    var size: CGFloat = 11
    var weight = Font.Weight.regular
    var role = Palette.Role.textMuted
    @Environment(\.palette) private var palette

    var body: some View {
        HStack(spacing: 8) {
            Text(verbatim: title).font(.system(size: size, weight: weight, design: .monospaced)).foregroundStyle(palette[role])
                .truncationMode(.middle).layoutPriority(1)
            if !path.isEmpty {
                Text(verbatim: "│").font(.system(size: size)).foregroundStyle(palette[.textFaint])
                Text(verbatim: path).font(.system(size: size)).foregroundStyle(palette[.textMuted]).truncationMode(.middle).help(path)
            }
        }
        .lineLimit(1)
    }
}

/// The button in the accent color that copies the text on the screen.
private struct CopyScreenButton: View {
    let session: TerminalSession
    /// Where the button is, for the bubble that answers under it.
    @State private var place = ViewPlace()
    @Environment(\.palette) private var palette

    var body: some View {
        Button { session.copyScreen(under: place.view) } label: {
            Image(systemName: "doc.on.doc").font(.system(size: 13)).foregroundStyle(palette[.accentForeground]).frame(width: 30, height: 30)
                .background(palette.accentGradient, in: RoundedRectangle(cornerRadius: 8)).background { PlaceReader(place: place) }.contentShape(Rectangle())
        }
        .buttonStyle(.plain).named(T("현재 화면 텍스트 복사", "Copy visible screen text")).accessibilityIdentifier("copyScreen")
    }
}

/// The encoding of this tab's server. Another one changes only this tab, and only what comes and goes from then on.
private struct EncodingMenu: View {
    @ObservedObject var session: TerminalSession
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    var body: some View {
        Menu {
            ForEach(TerminalEncoding.allCases, id: \.self) { encoding in
                Toggle(isOn: Binding(get: { session.encoding == encoding }, set: { if $0 { session.encoding = encoding } })) {
                    Text(verbatim: encoding.rawValue + (encoding.rawValue == settings.current.terminalEncoding ? T(" · 기본값", " · default") : ""))
                }
            }
        } label: {
            HStack(spacing: 4) {
                Text(verbatim: session.encoding.rawValue).font(.system(size: 10.5, design: .monospaced)).lineLimit(1).fixedSize()
                Image(systemName: "chevron.down").font(.system(size: 8, weight: .semibold))
            }
            .foregroundStyle(palette[.textMuted]).padding(.horizontal, 8).frame(height: 30)
            .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.inputBorder])).contentShape(Rectangle())
        }
        .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).fixedSize()
        .named(T("이 탭의 문자 인코딩", "Character encoding of this tab")).accessibilityIdentifier("encodingMenu")
    }
}

/// A terminal with the open tools beside it, or below it in a narrow pane.
private struct TerminalWithTools<Terminal: View, Tools: View>: View {
    let space: CGSize
    let section: TerminalSession.Section?
    @ViewBuilder let terminal: Terminal
    @ViewBuilder let tools: (TerminalSession.Section) -> Tools
    @Environment(\.palette) private var palette

    var body: some View {
        let isStacked = space.width < 960
        let layout = isStacked ? AnyLayout(VStackLayout(spacing: 0)) : AnyLayout(HStackLayout(spacing: 0))
        let total = isStacked ? space.height : space.width
        layout {
            terminal.frame(maxWidth: .infinity, maxHeight: .infinity)
            if let section {
                tools(section)
                    .frame(width: isStacked ? nil : min(640, total / 2.4), height: isStacked ? (total - 56) / 2.4 : nil)
                    .background(palette[.sidePanelBg])
                    .overlay(alignment: isStacked ? .top : .leading) {
                        Rectangle().fill(palette[.shellBorder]).frame(width: isStacked ? nil : 1, height: isStacked ? 1 : nil)
                    }
            }
        }
    }
}

private struct CloseToolsRow: View {
    let session: TerminalSession
    let model: AppModel

    var body: some View {
        HStack {
            Spacer()
            Button { model.show(nil, of: session) } label: {
                Image(systemName: "xmark").font(.system(size: 12, weight: .medium)).frame(width: 37, height: 26)
            }
            .buttonStyle(.sutty(.icon, height: nil)).named(T("보조 패널 닫기", "Close tool panel"))
        }
        .padding(.horizontal, 12).padding(.vertical, 6)
    }
}

/// The one line above every terminal: what the tab is, its folder, its state, the encoding, the way back to a lost server
/// and the button that copies the screen, in this order. A narrow pane drops what the dot of the tab or the pill also says.
private struct SessionRow<Action: View>: View {
    @ObservedObject var session: TerminalSession
    let width: CGFloat
    let symbol: String
    let subtitle: String
    let explanation: String
    let state: (label: String, tone: Pill.Tone)
    let status: String
    var failure: String?
    var copies = true
    @ViewBuilder let action: Action
    @Environment(\.palette) private var palette

    var body: some View {
        // A lost or failed tab always says so, and makes room for it.
        let isLost = state.tone == .red
        // The narrowest panes have room for the state and the way back only. The tab above still names the server.
        let isTight = isLost && width < 300
        return HStack(spacing: isTight ? 6 : 10) {
            if !isLost || width >= 360 { Image(systemName: symbol).font(.system(size: 15)).foregroundStyle(palette[.accentTeal]) }
            if isTight { Spacer(minLength: 0) } else {
                VStack(alignment: .leading, spacing: 1) {
                    EndpointLine(title: session.headerTitle, path: session.folder, size: 11.5, weight: .semibold, role: .textPrimary)
                    if !session.isRemote, session.folder.isEmpty, width >= 360 {
                        Text(verbatim: subtitle).font(.system(size: 9.5)).foregroundStyle(palette[.textMuted]).lineLimit(1)
                    }
                }
                .help(explanation).frame(maxWidth: .infinity, alignment: .leading)
            }
            // It gets its room before the name does, or a narrow pane would cut off half of the word.
            if isLost || width >= 460 { Pill(state.label, state.tone).help(failure ?? state.label).minimumScaleFactor(0.7).layoutPriority(1) }
            if session.isRecording {
                Text(verbatim: isTight ? "●" : T("● 기록 중", "● Recording")).accessibilityLabel(T("기록 중", "Recording")).font(.system(size: 10.5)).foregroundStyle(palette[.statusRed]).lineLimit(1).fixedSize()
            }
            if width >= (isLost ? 460 : 360) {
                Text(verbatim: status).font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[state.tone.role]).lineLimit(1).fixedSize()
            }
            if copies, session.hasEncoding, !isLost || width >= 400 { EncodingMenu(session: session) }
            action.fixedSize()
            if copies { CopyScreenButton(session: session) }
        }
        .padding(.horizontal, isTight ? 8 : 14).padding(.vertical, 7).background(palette[.terminalBg])
        .overlay(alignment: .top) { Line(role: .divider) }.overlay(alignment: .bottom) { Line(role: .divider) }
    }
}

// MARK: - This Mac and Telnet

struct LocalSessionView: View {
    @ObservedObject var session: TerminalSession
    let model: AppModel
    @Environment(\.palette) private var palette

    var body: some View {
        GeometryReader { space in
            TerminalWithTools(space: space.size, section: session.section) { content(space.size.width) } tools: { tools($0) }
        }
        .background(palette[.terminalBg])
    }

    /// The tools that were open when the user came from an SSH tab, as far as they work without a server.
    private func tools(_ section: TerminalSession.Section) -> some View {
        VStack(spacing: 0) {
            CloseToolsRow(session: session, model: model)
            switch section {
            case .files: LocalBrowserView(files: model.localFiles(for: session), shellFolder: session.localFolder.isEmpty ? nil : session.localFolder)
            case .commands: CommandPanel(target: session, model: model).padding(14)
            case .tunnels: Note(T("터널은 SSH 탭에서만 사용할 수 있습니다.", "Tunnels are available only in SSH tabs."), size: 12).padding(14)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
    }

    private func content(_ width: CGFloat) -> some View {
        VStack(spacing: 0) {
            SessionRow(session: session, width: width, symbol: session.isTelnet ? "network" : "terminal", subtitle: subtitle, explanation: explanation,
                       state: Self.state(of: session), status: status, failure: failure) {
                if model.canReconnect(session) || session.isReconnecting {
                    Button(session.isReconnecting ? T("재연결 중…", "Reconnecting…") : T("재연결", "Reconnect")) { Task { await model.reconnect(session) } }
                        .buttonStyle(.sutty(.standard, height: 26)).disabled(session.isReconnecting).help(T("새 Telnet 연결로 재연결", "Reconnect with a new Telnet connection"))
                }
            }
            if let failure { Note(failure, .statusRed, size: 12).padding(12) }
            TerminalHost(view: session.view).padding(.leading, 6).background(Color(nsColor: session.view.nativeBackgroundColor))
        }
    }

    private var failure: String? {
        switch session.state {
        case .failed(let reason), .disconnected(let reason): reason
        default: nil
        }
    }

    private var status: String {
        let transport = session.isTelnet ? "TELNET" : "PTY"
        return switch session.state {
        case .opening: T("\(transport) · 시작 중", "\(transport) · starting")
        case .open: "\(transport) \(session.size.columns)×\(session.size.rows)"
        case .failed: T("\(transport) · 오류", "\(transport) · error")
        case .disconnected: T("\(transport) · 연결 끊김", "\(transport) · disconnected")
        case .closed: T("\(transport) · 닫힘", "\(transport) · closed")
        }
    }

    private var explanation: String {
        switch session.kind {
        case .command: T("외부 프로그램 실행 탭입니다. 원격 SFTP와 터널은 연결되지 않습니다. 호스트를 가져오거나 저장한 호스트로 Sutty SSH에 연결하세요.",
                         "This tab runs an external program. Remote SFTP and tunnels are not connected. Import a host or connect to a saved host with Sutty SSH.")
        case .telnet: ""
        default: subtitle
        }
    }

    private var subtitle: String {
        switch session.kind {
        case .local, .bash: T("로컬 Mac · \(session.endpoint) · 로컬 파일", "Local Mac · \(session.endpoint) · local files")
        case .command(let command, _):
            command.kind == .ssh ? T("외부 SSH · 터미널 전용", "External SSH · terminal only") : T("외부 명령 · 터미널 전용", "External command · terminal only")
        case .telnet: T("Telnet · 암호화되지 않음", "Telnet · not encrypted")
        case .ssh: ""
        }
    }

    /// Also the state of the tab in Multi Command.
    static func state(of session: TerminalSession) -> (label: String, tone: Pill.Tone) {
        switch session.state {
        case .opening: ("STARTING", .amber)
        case .open: ("RUNNING", .green)
        case .failed: ("FAILED", .red)
        case .disconnected: ("DISCONNECTED", .red)
        case .closed: ("CLOSED", .idle)
        }
    }
}

// MARK: - SSH

struct SSHSessionView: View {
    @ObservedObject var session: TerminalSession
    @ObservedObject var ssh: SSHSession
    let model: AppModel
    @State private var showsInformation = false
    @Environment(\.palette) private var palette

    private var section: TerminalSession.Section? { ssh.request.mode == .filesOnly ? .files : ssh.request.mode == .terminalOnly ? nil : session.section }

    var body: some View {
        GeometryReader { space in
            if ssh.request.mode == .filesOnly {
                VStack(spacing: 0) {
                    row(space.size.width)
                    tools(.files).background(palette[.sidePanelBg])
                }
            } else {
                TerminalWithTools(space: space.size, section: section) {
                    VStack(spacing: 0) {
                        row(space.size.width)
                        TerminalHost(view: session.view).padding(.leading, 6).background(Color(nsColor: session.view.nativeBackgroundColor))
                    }
                } tools: { tools($0) }
            }
        }
        .background(palette[.panelBg])
    }

    // MARK: Row

    /// The same line as above a terminal of this Mac. What else can be seen and done is in its context menu.
    private func row(_ width: CGFloat) -> some View {
        let state = Self.state(of: session, ssh)
        return SessionRow(session: session, width: width, symbol: "terminal", subtitle: "", explanation: session.headerTitle,
                          state: (state.label, state.tone), status: state.status, failure: state.failure, copies: ssh.request.mode != .filesOnly) {
            if model.canReconnect(session) || session.isReconnecting {
                Button(session.isReconnecting ? T("재연결 중…", "Reconnecting…") : T("재연결", "Reconnect")) { Task { await model.reconnect(session) } }
                    .buttonStyle(.sutty(.standard, height: 26)).disabled(session.isReconnecting).help(T("새 SSH 셸로 재연결", "Reconnect to a new SSH shell"))
            }
        }
        .contentShape(Rectangle())
        .contextMenu {
            Button(T("SSH 연결 정보", "SSH connection information")) { showsInformation = true }
                .disabled(!ssh.isConnected && ssh.request.target.route.kind != .jump)
            if ssh.request.mode != .filesOnly {
                Divider()
                TranscriptItems(session: session)
            }
        }
        .popover(isPresented: $showsInformation, arrowEdge: .bottom) { ConnectionInformation(ssh: ssh).environment(\.palette, palette) }
    }

    /// The connection first, then the terminal on it. Also the state of the tab in Multi Command.
    static func state(of session: TerminalSession, _ ssh: SSHSession) -> (label: String, tone: Pill.Tone, status: String, failure: String?) {
        let transport = ssh.request.mode == .filesOnly ? "SFTP" : "PTY"
        let starting = ("STARTING", Pill.Tone.amber, T("\(transport) · 시작 중", "\(transport) · starting"), nil as String?)
        let closed = ("CLOSED", Pill.Tone.idle, T("\(transport) · 닫힘", "\(transport) · closed"), nil as String?)
        func failed(_ reason: String?) -> (String, Pill.Tone, String, String?) { ("FAILED", .red, T("\(transport) · 오류", "\(transport) · error"), reason) }
        func lost(_ reason: String?) -> (String, Pill.Tone, String, String?) {
            ("DISCONNECTED", .red, T("\(transport) · 연결 끊김", "\(transport) · disconnected"), reason)
        }
        switch ssh.state {
        case .connecting: return starting
        // One that had worked did not fail to connect.
        case .failed: return ssh.connected == nil ? failed(ssh.failure?.localizedDescription) : lost(ssh.failure?.localizedDescription)
        case .disconnecting, .disconnected:
            if case .disconnected(let reason) = session.state { return lost(reason) }
            return closed
        case .connected:
            if ssh.request.mode == .filesOnly {
                return switch ssh.files {
                case .ready: ("RUNNING", .green, "SFTP", nil)
                case .unavailable: failed(ssh.filesError?.text)
                default: starting
                }
            }
            return switch session.state {
            case .opening: starting
            case .open: ("RUNNING", .green, "PTY \(session.size.columns)×\(session.size.rows)", nil)
            case .failed(let reason): failed(reason)
            case .disconnected(let reason): lost(reason)
            case .closed: closed
            }
        }
    }

    // MARK: Tools

    private func tools(_ section: TerminalSession.Section) -> some View {
        VStack(spacing: 0) {
            if ssh.request.mode == .integrated { CloseToolsRow(session: session, model: model) }
            switch section {
            case .files:
                if let files = session.files { FileBrowserView(files, name: session.displayName) { path in Task { await model.offerDirectory(path, of: session) } } }
            case .commands:
                if let runner = session.runner {
                    GeometryReader { space in
                        VStack(spacing: 0) {
                            CommandPanel(target: session, model: model).padding(14).frame(height: space.size.height * 0.4)
                                .overlay(alignment: .bottom) { Line() }
                            CommandRunnerView(runner: runner, ssh: ssh, session: session, model: model)
                        }
                    }
                }
            case .tunnels: TunnelsView(ssh: ssh)
            }
        }
    }
}

extension AppModel {
    /// A shell of a session is never typed into without the user, so the way to a folder goes to the clipboard.
    func offerDirectory(_ path: String, of session: TerminalSession) async {
        guard let ssh = session.ssh, ssh.request.mode == .integrated else { return }
        guard path.hasPrefix("/"), !path.hasControlCharacters else {
            return await DialogCenter.shared.tell(T("경로 확인", "Check path"),
                                                  T("제어 문자가 없는 원격 절대 경로를 선택하세요.", "Choose an absolute remote path without control characters."))
        }
        let command = "cd -- \(Shell.quote(path))"
        let answer = await DialogCenter.shared.ask(T("터미널에서 열기", "Open in terminal"), primary: T("복사 후 터미널 보기", "Copy and show terminal"), close: T("닫기", "Close")) {
            VStack(alignment: .leading, spacing: 12) {
                Title(ssh.request.identity, size: 13)
                DialogText(T("아래 POSIX 셸 명령을 복사해 사용할 수 있습니다. vim·top 등에서 나온 뒤 셸 프롬프트에 직접 붙여넣고 Enter로 실행하세요. 다른 셸에서는 경로 이동 구문을 확인하세요.",
                             "Copy this POSIX shell command. Leave vim, top, or other programs, paste it at a shell prompt, then press Enter yourself. Check directory syntax if using a different shell."))
                MonoBlock(command)
            }
        }
        guard answer == .primary, workspace.sessions[session.id] != nil else { return }
        Clipboard.copy(command)
        choose(session.id)
        show(nil, of: session)
    }
}

private struct ConnectionInformation: View {
    @ObservedObject var ssh: SSHSession
    @State private var isCopied = false
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Title(T("SSH 연결 정보", "SSH connection information"), size: 15)
            if case .jump(let jump) = ssh.request.target.route {
                Title(T("연결 경로 · 베타", "Connection route · Beta"), size: 12)
                Note("\(T("내 Mac", "This Mac")) → \(jump.endpoint) → \(ssh.request.target.login.endpoint)", .textPrimary).textSelection(.enabled)
            }
            Note(T("주 SSH 전송의 핸드셰이크 결과입니다. SFTP는 같은 연결의 별도 채널을 사용합니다.",
                   "Handshake results for the SSH transport. SFTP uses a channel of its own on the same connection."))
            ScrollView {
                Text(verbatim: lines).font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(8)
            }
            .frame(height: 230).background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
            HStack {
                if isCopied { Note(T("복사됨", "Copied"), .statusGreen, size: 10.5) }
                Spacer()
                Button(T("복사", "Copy")) {
                    Clipboard.copy(lines)
                    isCopied = true
                }
                .buttonStyle(.sutty(.standard, height: 28)).disabled(ssh.agreement == nil || !ssh.isConnected)
            }
        }
        .padding(16).frame(width: 452).background(palette[.cardBg])
    }

    private var lines: String {
        guard let info = ssh.agreement else { return T("연결 뒤 SSH 협상 정보를 확인할 수 있습니다.", "SSH negotiation details are available after connecting.") }
        func value(_ text: String) -> String { text.trimmed.isEmpty ? T("표시되지 않음", "Not reported") : text }
        return ["\(T("서버 식별", "Server identification")): \(value(info.serverVersion))",
                "\(T("클라이언트 식별", "Client identification")): \(value(info.clientVersion))",
                "KEX: \(value(info.keyExchange))",
                "\(T("호스트 키 알고리즘", "Host-key algorithm")): \(value(info.hostKeyAlgorithm))",
                "\(T("호스트 키 지문", "Host-key fingerprint")): \(value(info.hostKeyFingerprint))",
                "\(T("암호화 (클라이언트 → 서버)", "Cipher (client → server)")): \(value(info.cipherOut))",
                "\(T("암호화 (서버 → 클라이언트)", "Cipher (server → client)")): \(value(info.cipherIn))",
                "MAC (\(T("클라이언트 → 서버", "client → server"))): \(value(info.macOut))",
                "MAC (\(T("서버 → 클라이언트", "server → client"))): \(value(info.macIn))",
                "\(T("압축 (클라이언트 → 서버)", "Compression (client → server)")): \(value(info.compressionOut))",
                "\(T("압축 (서버 → 클라이언트)", "Compression (server → client)")): \(value(info.compressionIn))"].joined(separator: "\n")
    }
}

/// Records what the terminal shows, in memory, until the user saves it. These are items of a menu.
private struct TranscriptItems: View {
    @ObservedObject var session: TerminalSession

    var body: some View {
        Group {
            Button(T("이 탭 기록 시작…", "Start recording this tab…")) { Task { if await confirm(T("이 탭 기록 시작…", "Start recording this tab…")) { session.startTranscript() } } }
                .disabled(session.isRecording || session.hasTranscript)
            Button(T("기록 중지", "Stop recording")) { session.stopTranscript() }.disabled(!session.isRecording)
            Button(T("기록 저장…", "Save recording…")) { Task { await save(T("기록 저장…", "Save recording…")) { session.transcript.text } } }
                .disabled(!session.hasTranscript || session.isRecording)
            Button(T("선택한 텍스트 저장…", "Save selected text…")) { Task { await save(T("선택한 텍스트 저장…", "Save selected text…")) { session.view.selectedText ?? "" } } }
            Button(T("메모리에서 기록 삭제", "Discard recording from memory")) { session.clearTranscript() }.disabled(!session.hasTranscript && !session.isRecording)
        }
    }

    private func confirm(_ title: String) async -> Bool {
        await DialogCenter.shared.ask(title, T("화면에 표시된 원격 출력에 비밀 정보가 포함될 수 있습니다. 최대 1백만 UTF-16 단위를 기록합니다. 저장 시 개인 로컬 폴더를 선택하세요.",
                                               "Visible remote output can contain secrets. Recording stops at 1,048,576 UTF-16 units. Choose a private local folder when saving."),
                                      primary: T("계속", "Continue")) == .primary
    }

    private func save(_ title: String, _ text: () -> String) async {
        guard await confirm(title) else { return }
        let text = text()
        guard !text.isEmpty else { return await DialogCenter.shared.tell(title, T("저장할 텍스트가 없습니다.", "There is no text to save.")) }
        let panel = NSSavePanel()
        let stamp = DateFormatter()
        stamp.locale = Locale(identifier: "en_US_POSIX")
        stamp.dateFormat = "yyyyMMdd-HHmmss"
        panel.nameFieldStringValue = "sutty-\(stamp.string(from: .now)).txt"
        panel.allowedContentTypes = [.plainText]
        guard panel.runModal() == .OK, let file = panel.url else { return }
        do { try Data(text.utf8).write(to: file, options: .atomic) } catch {
            await DialogCenter.shared.tell(title, T("기록 작업에 실패했습니다. 선택 크기, 터미널 상태와 저장 위치를 확인하세요.",
                                                    "Transcript action failed. Check the selection size, terminal state and save location."))
        }
    }
}

// MARK: - Tunnels

struct TunnelsView: View {
    @ObservedObject var ssh: SSHSession
    @Environment(\.palette) private var palette

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                Title(T("세션 터널", "Session tunnels"), size: 18)
                Note(T("Local / SOCKS는 이 Mac에서, Remote는 SSH 서버에서 수신합니다. 세션 종료 시 모두 해제됩니다. 여기서 추가한 터널은 이번 세션에만 유지됩니다.",
                       "Local / SOCKS listen on this Mac; Remote listens on the SSH server. All close with the session. Tunnels added here last only for this session."), size: 12)
                Button(T("터널 추가…", "Add tunnel…")) { Task { await add() } }.buttonStyle(.sutty)
                    .disabled(!ssh.isConnected || ssh.tunnels.count >= SSHSession.maximumTunnels)
                    .help(!ssh.isConnected ? T("SSH 연결 후 추가할 수 있습니다.", "Connect SSH before adding a tunnel.")
                        : ssh.tunnels.count >= SSHSession.maximumTunnels ? T("세션당 터널 32개 한도입니다.", "The session limit is 32 tunnels.")
                        : T("이번 세션에만 터널 정의를 추가합니다.", "Add a tunnel definition for this session."))
                if ssh.tunnels.isEmpty {
                    Text(verbatim: T("터널이 없습니다. 로컬 서비스, 데이터베이스 또는 SOCKS 연결을 추가하세요.", "No tunnels. Add a local service, database, or SOCKS connection."))
                        .font(.system(size: 12)).foregroundStyle(palette[.textMuted]).multilineTextAlignment(.center).frame(maxWidth: .infinity).padding(.top, 24)
                }
                ForEach(ssh.tunnels) { tunnel in card(tunnel) }
            }
            .padding(12).frame(maxWidth: 840, alignment: .leading)
        }
    }

    private func description(_ rule: HostTunnel) -> String {
        rule.kind == .dynamic ? "SOCKS   \(rule.bindHost):\(rule.bindPort)"
            : "\(rule.kind.rawValue.uppercased())   \(rule.bindHost):\(rule.bindPort) → \(rule.destinationHost):\(rule.destinationPort)"
    }

    private func card(_ tunnel: Tunnel) -> some View {
        let (text, role): (String, Palette.Role) = switch tunnel.state {
        case .running where tunnel.error != nil: (T("오류 · 수신 포트는 열려 있음", "Error · listener is still open"), .statusRed)
        case .running: (T("수신 중", "Listening"), .statusGreen)
        case .starting: (T("시작 중…", "Starting…"), .statusAmber)
        case .stopping: (T("중지 중…", "Stopping…"), .statusAmber)
        case .failed: (T("실패 · 수신하지 않음", "Failed · not listening"), .statusRed)
        case .stopped: (T("중지됨", "Stopped"), .textMuted)
        }
        return VStack(alignment: .leading, spacing: 8) {
            Text(verbatim: description(tunnel.rule)).font(.system(size: 12, design: .monospaced)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
            Text(verbatim: text).font(.system(size: 12)).foregroundStyle(palette[role])
            switch tunnel.error {
            case .start:
                Note(T("시작할 수 없습니다. 포트 충돌, 바인드 주소와 서버의 포워딩 허용 설정을 확인한 뒤 다시 시도하세요.",
                       "Could not start. Check for a port conflict, the bind address, and server forwarding permissions, then retry."), .statusRed, size: 12)
            case .connection:
                Note(T("터널 연결 오류가 발생했습니다. 목적지 주소·포트와 서버 접근 권한을 확인하세요. 필요하면 중지한 뒤 다시 시작하세요.",
                       "A tunnel connection failed. Check the destination address, port, and server access. Stop and restart if needed."), .statusRed, size: 12)
            case nil: EmptyView()
            }
            HStack(spacing: 8) {
                Button(T("시작 / 다시 시도", "Start / retry")) { Task { await start(tunnel) } }
                    .disabled(!ssh.isConnected || (tunnel.state != .stopped && tunnel.state != .failed))
                    .accessibilityLabel(T("터널 시작: ", "Start tunnel: ") + description(tunnel.rule))
                Button(T("중지", "Stop")) { ssh.stopTunnel(tunnel.id) }.disabled(tunnel.state != .running && tunnel.state != .starting)
                    .accessibilityLabel(T("터널 중지: ", "Stop tunnel: ") + description(tunnel.rule))
            }
            .buttonStyle(.sutty)
        }
        .card(padding: 13, radius: 8)
    }

    private func start(_ tunnel: Tunnel) async {
        if tunnel.isExposed {
            let answer = await DialogCenter.shared.ask(T("외부 포트 노출 경고", "External port exposure warning"),
                "\(ssh.request.identity)\n\n\(description(tunnel.rule))\n\n" + T(
                    "루프백 밖의 주소로 수신하면 다른 장치가 접근할 수 있습니다. Remote는 서버에서 수신하며 서버 설정에 따라 바인드가 제한될 수 있습니다. 방화벽과 접근 범위를 확인한 경우에만 시작하세요.",
                    "A listener beyond loopback may be reachable from other devices. Remote listens on the server, which may restrict the bind address. Start only after checking the firewall and intended access."),
                primary: T("위험을 이해하고 시작", "I understand, start"))
            guard answer == .primary else { return }
        }
        ssh.startTunnel(tunnel.id)
    }

    private func add() async {
        let kind = Box(HostTunnel.Kind.local), bindHost = Box("127.0.0.1"), bindPort = Box("8080"), host = Box("127.0.0.1"), port = Box("80")
        func rule() -> HostTunnel? {
            func number(_ text: String) -> Int? { Int(text.trimmed).flatMap { (1...65535).contains($0) ? $0 : nil } }
            guard let bind = number(bindPort.value), !bindHost.value.trimmed.isEmpty else { return nil }
            if kind.value == .dynamic { return try? HostTunnel(.dynamic, bindHost: bindHost.value, bindPort: bind).normalized() }
            guard let destination = number(port.value), !host.value.trimmed.isEmpty else { return nil }
            return try? HostTunnel(kind.value, bindHost: bindHost.value, bindPort: bind, destinationHost: host.value, destinationPort: destination).normalized()
        }
        let answer = await DialogCenter.shared.ask(T("세션 터널 추가", "Add session tunnel"), primary: T("추가", "Add"), standard: .primary, isPrimaryEnabled: { rule() != nil }) {
            DialogText(ssh.request.identity)
            TunnelForm(kind: kind, bindHost: bindHost, bindPort: bindPort, host: host, port: port) { rule() != nil }
        }
        guard answer == .primary, let rule = rule(), ssh.isConnected else { return }
        ssh.addTunnel(rule)
        if let tunnel = ssh.tunnels.last { await start(tunnel) }
    }
}

private struct TunnelForm: View {
    @ObservedObject var kind: Box<HostTunnel.Kind>
    @ObservedObject var bindHost: Box<String>
    @ObservedObject var bindPort: Box<String>
    @ObservedObject var host: Box<String>
    @ObservedObject var port: Box<String>
    let isValid: () -> Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            BoxChoice(box: kind, options: [
                (.local, "Local · " + T("이 Mac에서 수신", "Listen on this Mac")), (.remote, "Remote · " + T("SSH 서버에서 수신", "Listen on SSH server")), (.dynamic, "Dynamic · SOCKS"),
            ], label: T("터널 종류", "Tunnel type"))
            HStack(spacing: 8) {
                BoxField(box: bindHost, label: T("바인드 주소", "Bind address"), focuses: false)
                BoxField(box: bindPort, label: T("수신 포트", "Listening port")).frame(width: 110)
            }
            if kind.value != .dynamic {
                HStack(spacing: 8) {
                    BoxField(box: host, label: T("목적지 주소", "Destination address"), focuses: false)
                    BoxField(box: port, label: T("목적지 포트", "Destination port"), focuses: false).frame(width: 110)
                }
            }
            if !isValid() { Note(T("주소와 포트(1–65535)를 확인하세요.", "Check the address and port (1–65535)."), .statusRed) }
        }
    }
}
