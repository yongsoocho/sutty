import SwiftUI

/// The first page: a new connection, and one line that opens a local terminal.
struct HomeView: View {
    @ObservedObject var form: ConnectionForm

    var body: some View {
        ScrollView {
            VStack(spacing: 12) {
                ConnectionFormView(form: form).card(.sidePanelBg)
                OneLineView().card()
            }
            .padding(12)
        }
    }
}

struct ConnectionFormView: View {
    @ObservedObject var form: ConnectionForm
    @FocusState private var focus: ConnectionForm.Input?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            VStack(alignment: .leading, spacing: 3) {
                Title(T("새 연결", "New connection"))
                Note(form.isTelnet ? T("연결 후 터미널에서 로그인합니다.", "Sign in at the terminal after connecting.")
                        : T("SSH와 SFTP를 하나의 작업 공간에서 시작합니다.", "Start SSH and SFTP in one workspace."))
            }
            Labeled(T("연결 방식", "PROTOCOL")) {
                Choice(selection: $form.isTelnet, options: [(false, "SSH"), (true, T("Telnet (암호화 안 됨)", "Telnet (not encrypted)"))], label: T("연결 방식", "Protocol"))
                    .disabled(form.isConnecting).accessibilityIdentifier("form.protocol")
            }
            Labeled(T("주소", "ADDRESS")) { input(.host, T("호스트 이름 또는 IP", "Hostname or IP"), $form.host, T("서버 주소", "Server address")) }
            HStack(spacing: 8) {
                // The server of a Telnet connection asks for a sign-in itself, in the terminal.
                if !form.isTelnet { Labeled(T("사용자", "USERNAME")) { input(.user, "root", $form.user, T("사용자 이름", "User name")) } }
                Labeled(T("포트", "PORT")) { input(.port, form.isTelnet ? "23" : "22", $form.port, T("포트", "Port")) }.frame(width: 88)
            }
            if !form.isTelnet {
                Labeled(T("인증", "AUTHENTICATION")) { methods }
                signIn
            }
            Expander(T("저장 및 분류 (선택)", "Save and organize (optional)"), isOpen: $form.isOrganizing) { organizing }
            if !form.isTelnet { Expander(T("고급 연결 옵션", "Advanced connection options"), isOpen: $form.isAdvanced) { advanced } }
            VStack(alignment: .leading, spacing: 5) {
                if let problem = form.problem { Note(problem.text, .statusRed, size: 10.5).accessibilityIdentifier("form.problem") }
                Button { submit() } label: {
                    Text(verbatim: form.isConnecting ? T("연결 중…", "Connecting…") : T("연결", "Connect")).font(.system(size: 13, weight: .semibold))
                }
                .buttonStyle(.sutty(.accent, height: 40, fills: true)).disabled(form.isConnecting).accessibilityIdentifier("form.connect")
            }
        }
        .onChange(of: form.focusCount) { focus = form.focus }
        .onAppear { if form.focusCount > 0 { DispatchQueue.main.async { focus = form.focus } } }
    }

    private func submit() { Task { await form.submit() } }

    private func input(_ field: ConnectionForm.Input, _ placeholder: String, _ text: Binding<String>, _ name: String, isSecret: Bool = false) -> some View {
        Field(placeholder, text: text, isSecret: isSecret) { submit() }
            .focused($focus, equals: field).accessibilityLabel(name).accessibilityIdentifier("form.\(field)")
    }

    // MARK: Signing in

    private var methods: some View {
        let options: [(AuthMethod, String)] = [(.password, T("비밀번호", "Password")), (.key, T("개인 키", "Private key")), (.agent, "Agent"), (.interactive, "OTP / MFA")]
        // One line from a width of 420 on: four buttons of 100.5 and three gaps of 6. Below that two lines of two,
        // whose halves end where the inputs end.
        return ViewThatFits(in: .horizontal) {
            HStack(spacing: 6) { ForEach(options, id: \.0) { method($0.0, $0.1).frame(minWidth: 100.5) } }
            VStack(spacing: 6) {
                HStack(spacing: 6) { ForEach(options.prefix(2), id: \.0) { method($0.0, $0.1) } }
                HStack(spacing: 6) { ForEach(options.suffix(2), id: \.0) { method($0.0, $0.1) } }
            }
        }
    }

    private func method(_ method: AuthMethod, _ title: String) -> some View {
        Button(title) { form.choose(method) }
            .buttonStyle(.sutty(form.method == method ? .selected : .standard, height: 34, fills: true))
            .accessibilityAddTraits(form.method == method ? .isSelected : [])
    }

    @ViewBuilder
    private var signIn: some View {
        switch form.method {
        case .password:
            input(.password, T("비밀번호", "Password"), $form.password, T("비밀번호", "Password"), isSecret: true)
        case .interactive:
            Note(T("OTP·추가 인증 질문은 연결 중 안전한 입력창으로 표시됩니다.", "OTP and additional authentication prompts appear securely while connecting."), size: 10.5)
        case .agent:
            Note(T("SSH Agent의 키를 사용합니다. 먼저 ssh-add로 키를 등록하세요.", "Uses keys from the SSH Agent. Add a key with ssh-add first."), size: 10.5)
                .card(padding: 9, radius: 7)
        case .key:
            VStack(alignment: .leading, spacing: 10) {
                Labeled(T("개인 키 파일", "PRIVATE KEY FILE")) {
                    HStack(spacing: 8) {
                        input(.keyPath, "~/.ssh/id_ed25519", $form.keyPath, T("개인 키 파일 경로", "Private-key file path"))
                        if !form.keyPaths.isEmpty {
                            IconMenu(symbol: "chevron.down", name: T("최근 개인 키", "Recent private keys"), size: 34) {
                                ForEach(form.keyPaths, id: \.self) { path in Button(path) { form.keyPath = path } }
                            }
                        }
                        Button(T("찾기", "Browse")) { form.chooseKey() }.buttonStyle(.sutty(.standard, height: 34))
                    }
                }
                Labeled(T("키 암호 (선택)", "KEY PASSPHRASE (OPTIONAL)")) {
                    input(.passphrase, T("키 암호", "Passphrase"), $form.passphrase, T("개인 키 암호", "Private-key passphrase"), isSecret: true)
                }
            }
        }
    }

    // MARK: Saving

    private var organizing: some View {
        VStack(alignment: .leading, spacing: 12) {
            Labeled(T("표시 이름", "DISPLAY NAME")) { Field("Production API", text: $form.displayName).accessibilityLabel(T("표시 이름", "Display name")) }
            VStack(alignment: .leading, spacing: 9) {
                Check(form.hostID == nil ? T("이 연결을 저장된 호스트로 보관", "Save this connection as a host")
                        : T("연결에 성공하면 저장된 호스트를 이 내용으로 갱신", "Update the saved host with these details after connecting"), isOn: $form.savesHost)
                    .disabled(form.isConnecting || form.isOneTimeBastion).accessibilityIdentifier("form.save")
                if !form.isTelnet {
                    Check(T("자격 증명을 이 Mac의 키체인에 저장", "Save the credential in this Mac's Keychain"), isOn: $form.remembersSecrets)
                        .disabled(!form.canRememberSecrets)
                }
                if form.savesHost, !form.isOneTimeBastion {
                    Labeled(T("그룹", "GROUP")) { Field("", text: $form.group).accessibilityLabel(T("그룹", "Group")) }
                    Labeled(T("환경", "ENVIRONMENT")) {
                        Choice(selection: $form.environment, options: HostEnvironment.allCases.map { ($0, $0.title) }, label: T("환경", "Environment"))
                    }
                    Check(T("즐겨찾기에 표시", "Show in favorites"), isOn: $form.isFavorite)
                }
                if !form.isTelnet {
                    Note(T("자격 증명 저장은 선택 사항입니다. 비밀정보는 설정 파일이나 호스트 데이터베이스에 기록되지 않습니다.",
                           "Credential storage is optional. Secrets are never written to settings or the host database."), size: 10.5)
                }
            }
            .card(padding: 10, radius: 8)
            Labeled(T("태그", "TAGS")) {
                FlowLayout(spacing: 7, rowSpacing: 5) {
                    ForEach(form.tags, id: \.self) { tag in
                        Button { form.removeTag(tag) } label: {
                            HStack(spacing: 6) {
                                Text(verbatim: tag).font(.system(size: 11)).foregroundStyle(palette[.accentTeal])
                                Image(systemName: "xmark").font(.system(size: 8, weight: .semibold)).foregroundStyle(palette[.textMuted])
                            }
                            .tagShape(palette, .pillBg)
                        }
                        .buttonStyle(.plain).named(T("태그 제거: \(tag)", "Remove tag: \(tag)"))
                    }
                    Button { Task { await addTag() } } label: {
                        Text(verbatim: T("+ 태그", "+ tag")).font(.system(size: 11)).foregroundStyle(palette[.textMuted]).tagShape(palette, nil)
                    }
                    .buttonStyle(.plain).disabled(!form.canAddTag)
                }
            }
        }
    }

    private func addTag() async {
        let name = Box("")
        let recent = form.recentTags
        let answer = await DialogCenter.shared.ask(T("연결 태그 추가", "Add connection tag"), primary: T("추가", "Add"), standard: .primary) {
            TagInput(name: name, recent: recent)
        }
        if answer == .primary { form.addTag(name.value) }
    }

    // MARK: Route and tunnels

    private var advanced: some View {
        VStack(alignment: .leading, spacing: 10) {
            Check(T("이번 연결만 Bastion 사용", "Use Bastion for this connection only"),
                  isOn: Binding { form.isOneTimeBastion } set: { form.setOneTimeBastion($0) }).disabled(form.isConnecting)
            Labeled(T("연결 경로", "CONNECTION ROUTE")) {
                Choice(selection: $form.route, options: [(.direct, "Direct"), (.http, "HTTP CONNECT"), (.socks4, "SOCKS4"), (.socks5, "SOCKS5"),
                                                         (.jump, "SSH Jump · Beta"), (.command, "ProxyCommand")], label: T("연결 경로", "Connection route"))
                    .disabled(form.isConnecting || form.isOneTimeBastion)
            }
            if form.route == .jump { savedBastion }
            if form.route.usesServer { routeServer }
            if form.route == .command {
                VStack(alignment: .leading, spacing: 6) {
                    Labeled("ProxyCommand") { input(.command, "ssh -W %h:%p jump-user@jump-host", $form.command, "ProxyCommand") }
                    Note(form.commandPreview.text, form.commandPreview.role, size: 10.5)
                    Note(T("%h=대상 호스트, %p=포트, %r=사용자 · 명령은 창 없이 실행됩니다.", "%h=target host, %p=port, %r=user · the command runs in a hidden process."), size: 10.5)
                }
            }
            Check(T("엄격 경로: 직접 연결 및 자동 우회 금지", "Strict route: block direct connection and fallback"), isOn: $form.isStrict)
                .disabled(form.isConnecting || form.isOneTimeBastion)
            Labeled(T("연결 유지 간격 (초)", "KEEP-ALIVE (SECONDS)")) {
                Field("30", text: $form.keepAlive).accessibilityLabel(T("연결 유지 간격 (초)", "Keep-alive (seconds)"))
            }
            Labeled(T("포트 포워딩", "PORT FORWARDING")) {
                Choice(selection: $form.tunnel, options: [(nil, "None"), (.local, "Local"), (.remote, "Remote"), (.dynamic, "Dynamic (SOCKS)")],
                       label: T("포트 포워딩", "Port forwarding"))
            }
            if let tunnel = form.tunnel {
                pair(T("바인드 주소", "Bind host"), .bindHost, $form.bindHost, .bindPort, $form.bindPort)
                if tunnel != .dynamic {
                    pair(T("대상 주소", "Destination host"), .destinationHost, $form.destinationHost, .destinationPort, $form.destinationPort)
                }
                Note(T("포워딩은 이 SSH 탭과 함께 시작되고 탭을 닫으면 종료됩니다.", "Forwarding starts with this SSH tab and stops when the tab closes."), size: 10.5)
            }
            if !form.otherTunnels.isEmpty {
                HStack(spacing: 8) {
                    Note(T("저장된 다른 포워딩 \(form.otherTunnels.count)개를 그대로 유지합니다.", "\(form.otherTunnels.count) more saved forwarding rule(s) are kept as they are."), size: 10.5)
                    Button(T("모두 제거", "Remove all")) { form.removeOtherTunnels() }.buttonStyle(.sutty(.standard, height: 24))
                }
            }
        }
    }

    private func pair(_ title: String, _ host: ConnectionForm.Input, _ hostText: Binding<String>, _ port: ConnectionForm.Input,
                      _ portText: Binding<String>) -> some View {
        HStack(alignment: .bottom, spacing: 8) {
            Labeled(title) { input(host, "", hostText, title) }
            Labeled(T("포트", "Port")) { input(port, "", portText, "\(title) \(T("포트", "Port"))") }.frame(width: 90)
        }
    }

    private var savedBastion: some View {
        VStack(alignment: .leading, spacing: 8) {
            Labeled(T("저장된 Bastion · Beta", "SAVED BASTION · BETA")) {
                HStack(spacing: 8) {
                    Choice(selection: Binding { form.bastion } set: { id in Task { await form.chooseBastion(id) } },
                           options: [(nil, T("직접 입력", "Enter manually"))] + form.bastions.map { ($0.id, $0.bastionTitle) },
                           label: T("저장된 경유 서버", "Saved bastion server")).disabled(form.isConnecting)
                    IconButton("square.and.arrow.down", T("경유 서버를 새 프로필로 저장", "Save bastion as a new profile"), size: 34) { Task { await form.saveBastion() } }
                        .disabled(form.isSavingBastion || form.isConnecting)
                }
            }
            Note(form.bastionPath, .textPrimary)
            if let note = form.bastionNote { Note(note.text, note.role) }
        }
    }

    private var routeServer: some View {
        let isJump = form.route == .jump
        let user = isJump ? T("점프 호스트 사용자", "Jump-host user") : T("프록시 사용자 (선택)", "Proxy user (optional)")
        let password = isJump ? T("점프 호스트 비밀번호", "Jump-host password") : T("프록시 비밀번호 (선택)", "Proxy password (optional)")
        return VStack(alignment: .leading, spacing: 8) {
            pair(isJump ? T("점프 호스트", "JUMP HOST") : T("프록시 주소", "PROXY HOST"), .routeHost, $form.routeHost, .routePort, $form.routePort)
            Labeled(user) { input(.routeUser, "", $form.routeUser, user) }
            if !isJump || form.jumpMethod == .password { Labeled(password) { Field("", text: $form.routePassword, isSecret: true) { submit() }.accessibilityLabel(password) } }
            if isJump {
                Note(T("연결 폼 상단의 호스트·사용자·인증은 목적지 서버, 점프 호스트는 경유 서버입니다. Terminal과 Files 모두 목적지 서버에 연결됩니다.",
                       "The main host, user, and authentication fields specify the destination; the jump host is the relay. Terminal and Files both connect to the destination."), size: 10.5)
                Labeled(T("점프 호스트 인증", "Jump-host authentication")) {
                    Choice(selection: $form.jumpMethod, options: [(.password, "Password"), (.key, "Private key / PPK"), (.agent, "SSH Agent")],
                           label: T("점프 호스트 인증", "Jump-host authentication"))
                }
                if form.jumpMethod == .key {
                    let path = T("점프 호스트 개인 키 경로", "Jump-host private-key path"), secret = T("점프 키 암호 (선택)", "Jump-key passphrase (optional)")
                    Labeled(path) { input(.jumpKey, "~/.ssh/id_ed25519", $form.jumpKey, path) }
                    Labeled(secret) { Field("", text: $form.jumpPassphrase, isSecret: true) { submit() }.accessibilityLabel(secret) }
                }
            }
        }
    }
}

private extension View {
    func tagShape(_ palette: Palette, _ fill: Palette.Role?) -> some View {
        padding(.horizontal, 9).padding(.vertical, 3).background(fill.map { palette[$0] } ?? .clear, in: Capsule())
            .overlay(Capsule().strokeBorder(palette[.cardBorder])).contentShape(Capsule())
    }
}

private struct TagInput: View {
    @ObservedObject var name: Box<String>
    let recent: [String]

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            BoxField(box: name, label: T("태그 이름", "Tag name"), placeholder: T("태그 이름", "Tag name"))
            let query = name.value.trimmed
            let matches = recent.filter { query.isEmpty || $0.localizedCaseInsensitiveContains(query) }
            if !matches.isEmpty {
                FlowLayout { ForEach(matches.prefix(12), id: \.self) { tag in Button(tag) { name.value = tag }.buttonStyle(.sutty(.subtle, height: 26)) } }
            }
        }
    }
}

// MARK: - One-line connection

struct OneLineView: View {
    @State private var line = ""
    @State private var status: (text: String, role: Palette.Role)?
    @State private var isOpening = false
    @ObservedObject private var hosts = AppModel.shared.hosts
    @FocusState private var hasFocus: Bool
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Title(T("한 줄 연결", "One-line connection"))
                Note(T("ssh worker1 또는 multipass connect master를 로컬 터미널에서 바로 엽니다.",
                       "Open ssh worker1 or multipass connect master directly in a local terminal."))
            }
            HStack(spacing: 7) {
                Field("ssh worker1", text: $line) { open(line, name: "", isTyped: true) }
                    .focused($hasFocus).accessibilityLabel(T("한 줄 연결 명령", "One-line connection command")).accessibilityIdentifier("oneLine")
                    .onChange(of: line) { status = nil }
                IconButton("star", T("현재 명령을 호스트 즐겨찾기에 저장", "Save this command to host favorites"), size: 34) { save() }.disabled(isOpening)
                Button(isOpening ? T("여는 중…", "Opening…") : T("열기", "Open")) { open(line, name: "", isTyped: true) }
                    .buttonStyle(.sutty(.standard, height: 34)).disabled(isOpening)
            }
            if let status { Note(status.text, status.role, size: 10.5) }
            if !hosts.commands.isEmpty {
                VStack(alignment: .leading, spacing: 5) {
                    FormLabel(T("최근 명령", "RECENT COMMANDS"))
                    ScrollView { VStack(spacing: 4) { ForEach(hosts.commands) { row($0) } } }.frame(maxHeight: 208).fixedSize(horizontal: false, vertical: true)
                }
            }
            Note(T("비밀번호·토큰은 명령에 넣지 마세요. SSH는 기존 .ssh/config와 Agent를 사용합니다. 출력은 저장하지 않습니다.",
                   "Keep passwords and tokens out of commands. SSH uses your existing .ssh/config and Agent. Output is not stored."), size: 10)
        }
    }

    private func row(_ entry: LauncherStore.Entry) -> some View {
        Button { open(entry.command, name: entry.name, isTyped: false) } label: {
            VStack(alignment: .leading, spacing: 1) {
                if entry.name != entry.command {
                    Text(verbatim: entry.name).font(.system(size: 11, weight: .semibold)).foregroundStyle(palette[.textPrimary])
                }
                Text(verbatim: entry.command).font(.system(size: 10.5, weight: entry.name == entry.command ? .semibold : .regular, design: .monospaced))
                    .foregroundStyle(palette[.textPrimary])
                let time = entry.date.formatted(date: .numeric, time: .shortened)
                Text(verbatim: T("최근 실행 · \(time)", "Last opened · \(time)")).font(.system(size: 9.5)).foregroundStyle(palette[.textFaint])
            }
            .lineLimit(1).padding(.horizontal, 9).padding(.vertical, 6).frame(maxWidth: .infinity, minHeight: 48, alignment: .leading)
            .background(palette[.pillBg], in: RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(palette[.cardBorder])).contentShape(Rectangle())
        }
        .buttonStyle(.plain).disabled(isOpening)
        .help(T("한 번 눌러 로컬 터미널에서 열기", "Open in a local terminal with one click"))
        .accessibilityHint(T("한 번 누르면 로컬 터미널에서 이 명령을 엽니다. 오른쪽 클릭 메뉴에서 제거할 수 있습니다.",
                             "Select to open this command in a local terminal. Use the right-click menu to remove it."))
        .accessibilityLabel("\(T("최근 명령 다시 열기", "Reopen recent command")): \(entry.name). \(entry.command)")
        .contextMenu {
            Button(T("최근 명령에서 제거", "Remove from recent commands")) {
                do {
                    try LauncherStore.shared.delete(entry.id)
                    hosts.reload()
                    status = (T("최근 명령에서 제거했습니다.", "The command was removed from recent history."), .statusGreen)
                } catch { status = (T("최근 명령을 제거하지 못했습니다. 다시 시도하세요.", "The recent command could not be removed. Try again."), .statusRed) }
            }
        }
    }

    private func command(_ text: String) -> LaunchCommand? {
        guard !text.trimmed.isEmpty else {
            fail(T("한 줄 연결 명령을 입력하세요. 예: ssh worker1", "Enter a one-line connection command, for example: ssh worker1."))
            return nil
        }
        do {
            let command = try LaunchCommand(text)
            _ = try command.executable()
            return command
        } catch {
            fail(LaunchCommand.advice(error))
            return nil
        }
    }

    private func fail(_ text: String) {
        status = (text, .statusRed)
        hasFocus = true
    }

    private func open(_ text: String, name: String, isTyped: Bool) {
        guard !isOpening else { return }
        status = nil
        guard let command = command(text) else { return }
        isOpening = true
        Task {
            let isOpen = await AppModel.shared.open(command, name: name)
            isOpening = false
            if !isOpen {
                fail(T("명령 터미널을 열지 못했습니다. 열린 탭 수를 확인하고 다시 시도하세요.",
                       "The command terminal could not be opened. Check the open tab limit and try again."))
            } else if isTyped, line == text { line = "" }
        }
    }

    private func save() {
        status = nil
        guard let command = command(line) else { return }
        do {
            _ = try HostStore.shared.saveFavorite(command)
            line = command.text
            hosts.reload()
            DispatchQueue.main.async {
                status = (T("호스트 즐겨찾기에 저장했습니다. 호스트 화면에서 열 수 있습니다.", "Saved to host favorites. Open it from Hosts."), .statusGreen)
            }
        } catch is InvalidValue where Secrets.appear(in: line) {
            fail(T("비밀번호나 토큰처럼 민감할 수 있는 값이 포함된 명령은 저장할 수 없습니다.", "Commands that may contain a password or token cannot be saved."))
        } catch { fail(T("즐겨찾기를 저장하지 못했습니다. 명령을 확인하고 다시 시도하세요.", "The favorite could not be saved. Check the command and try again.")) }
    }
}
