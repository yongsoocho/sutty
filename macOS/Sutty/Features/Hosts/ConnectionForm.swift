import AppKit
import SwiftUI

/// The values of the new-connection form and the rules for turning them into a connection.
@MainActor
final class ConnectionForm: ObservableObject {
    enum Input: Hashable {
        case host, user, port, password, keyPath, passphrase, routeHost, routePort, routeUser, jumpKey, command, bindHost, bindPort,
             destinationHost, destinationPort, route
    }

    struct Problem: Error, Equatable {
        let input: Input
        let text: String
    }

    static let maximumTags = 8
    static let maximumKeyPaths = 12
    static let maximumRecentTags = 20

    @Published var isTelnet = false { didSet { if isTelnet != oldValue { protocolChanged() } } }
    @Published var host = "" { didSet { edited(host != oldValue); serverEdited() } }
    @Published var user = "" { didSet { edited(user != oldValue); serverEdited() } }
    @Published var port = "22" { didSet { digits(\.port, oldValue); serverEdited() } }
    @Published private(set) var method = AuthMethod.password
    @Published var password = "" { didSet { edited(password != oldValue) } }
    @Published var keyPath = "" { didSet { edited(keyPath != oldValue) } }
    @Published var passphrase = "" { didSet { edited(passphrase != oldValue) } }

    @Published var isOrganizing = false
    @Published var displayName = ""
    @Published var savesHost = false { didSet { if !savesHost { remembersSecrets = false } } }
    @Published var remembersSecrets = false
    @Published var group = ""
    @Published var environment = HostEnvironment.unclassified
    @Published var isFavorite = false
    @Published private(set) var tags: [String] = []

    @Published var isAdvanced = false
    @Published var route = HostRoute.Kind.direct { didSet { if route != oldValue { routeChanged() } } }
    @Published var routeHost = "" { didSet { if routeHost != oldValue { bastionEdited() } } }
    @Published var routePort = "" { didSet { digits(\.routePort, oldValue); if routePort != oldValue { bastionEdited() } } }
    @Published var routeUser = "" { didSet { if routeUser != oldValue { bastionEdited() } } }
    @Published var routePassword = ""
    @Published var jumpMethod = AuthMethod.password { didSet { if jumpMethod != oldValue { bastionEdited() } } }
    @Published var jumpKey = "" { didSet { if jumpKey != oldValue { bastionEdited() } } }
    @Published var jumpPassphrase = ""
    @Published var command = "" { didSet { edited(command != oldValue) } }
    @Published var isStrict = false
    @Published var keepAlive = "30" { didSet { digits(\.keepAlive, oldValue) } }

    @Published var tunnel: HostTunnel.Kind?
    @Published var bindHost = "127.0.0.1"
    @Published var bindPort = "" { didSet { digits(\.bindPort, oldValue) } }
    @Published var destinationHost = "127.0.0.1"
    @Published var destinationPort = "" { didSet { digits(\.destinationPort, oldValue) } }

    /// What the form does not show but keeps: the tunnels after the first one, and who looks up names for a proxy.
    @Published private(set) var otherTunnels: [HostTunnel] = []
    private var proxyResolvesNames = true

    @Published private(set) var bastions: [HostProfile] = []
    @Published private(set) var bastion: String?
    @Published private(set) var bastionNote: (text: String, role: Palette.Role)?
    @Published private(set) var isSavingBastion = false

    @Published var problem: Problem?
    @Published private(set) var isConnecting = false
    /// Counts up to move the keyboard to `focus`.
    @Published private(set) var focusCount = 0
    private(set) var focus = Input.host

    private(set) var hostID: String?
    private(set) var credentialID: String?
    /// The sign-in of the saved host could not be read. That nothing is ticked to be saved is then not the user's choice.
    private var isSecretUnread = false
    /// The server of the saved host that fills the form.
    private var savedServer: (host: String, port: String, user: String, isTelnet: Bool)?
    /// The user chose to edit the saved host. Another address then changes that host and does not make a new one.
    private var isEditing = false
    /// What it is edited to is another server, which must not get what signed in to the last one.
    private var hasNewServer = false
    /// The tab that this connection replaces had this encoding.
    private var carried: (host: String, port: String, user: String, encoding: TerminalEncoding)?

    /// What the route was before the one-time bastion was chosen.
    private struct Baseline {
        let route: HostRoute.Kind, host: String, port: String, user: String, method: AuthMethod, key: String, command: String
        let isStrict: Bool, savesHost: Bool, remembersSecrets: Bool
    }
    @Published private var baseline: Baseline?
    private var isFilling = false

    private let hosts: HostStore
    private let vault: CredentialVault
    private let settings: SettingsStore

    init(hosts: HostStore = .shared, vault: CredentialVault = .hosts, settings: SettingsStore = .shared) {
        (self.hosts, self.vault, self.settings) = (hosts, vault, settings)
        method = AuthMethod(text: settings.current.lastAuthMethod)
        if method == .key { keyPath = settings.current.recentPrivateKeyPaths.first ?? "" }
        applyDefaults(port: true, keepAlive: true)
    }

    var isOneTimeBastion: Bool { baseline != nil }
    var keyPaths: [String] { settings.current.recentPrivateKeyPaths }
    var canRememberSecrets: Bool { savesHost && !isTelnet && method != .agent && !isOneTimeBastion }

    private func standardPort(isTelnet: Bool) -> String { String(isTelnet ? HostProfile.telnetPort : settings.current.defaultSshPort) }

    /// Only the usual port of the other protocol makes way. One that was typed or saved stays.
    private func protocolChanged() {
        problem = nil
        guard !isFilling else { return }
        if port.isEmpty || port == standardPort(isTelnet: !isTelnet) { port = standardPort(isTelnet: isTelnet) }
        if isTelnet { setOneTimeBastion(false) }
        serverEdited()
    }

    func applyDefaults(port: Bool, keepAlive: Bool) {
        if port, !isTelnet { self.port = String(settings.current.defaultSshPort) }
        if keepAlive { self.keepAlive = String(settings.current.defaultKeepAliveSeconds) }
    }

    private func edited(_ isChanged: Bool) { if isChanged, problem != nil { problem = nil } }

    /// Another address, port or user is another server. Nothing of the saved host may reach that one: not its place
    /// in the list, not its sign-in and not its tunnels. A user that was missing is only filled in.
    private func serverEdited() {
        guard let saved = savedServer, host.trimmed != saved.host || port != saved.port || isTelnet != saved.isTelnet
            || !isTelnet && !saved.user.isEmpty && user.trimmed != saved.user else { return }
        clearSecrets()
        guard isEditing, savesHost else { return forgetHost() }
        (savedServer, credentialID, remembersSecrets, isSecretUnread, hasNewServer) = (nil, nil, false, false, true)
    }

    private func forgetHost() {
        (savedServer, hostID, credentialID, savesHost, isOrganizing) = (nil, nil, nil, false, false)
        (isEditing, hasNewServer, carried) = (false, false, nil)
        (displayName, group, environment, isFavorite, tags) = ("", "", .unclassified, false, [])
        (tunnel, otherTunnels) = (nil, [])
    }

    private func digits(_ path: ReferenceWritableKeyPath<ConnectionForm, String>, _ old: String) {
        let text = self[keyPath: path]
        guard text != old else { return }
        let clean = String(text.filter { $0.isASCII && $0.isNumber }.prefix(5))
        if clean != text { self[keyPath: path] = clean } else { edited(true) }
    }

    func moveFocus(to input: Input) {
        // The route is a menu and takes no keyboard. It would stay in the terminal, and so would what is typed next.
        focus = input == .route ? .host : input
        focusCount += 1
    }

    // MARK: Choices

    func choose(_ method: AuthMethod) {
        self.method = method
        problem = nil
        if method == .key, keyPath.trimmed.isEmpty { keyPath = keyPaths.first ?? "" }
        if method == .agent { remembersSecrets = false }
        settings.change { $0.lastAuthMethod = method.rawValue }
    }

    private func routeChanged() {
        if !isFilling {
            clearRouteSecrets()
            proxyResolvesNames = true
        }
        problem = nil
        if route.usesServer, routePort.isEmpty { routePort = route == .http ? "8080" : route == .jump ? "22" : "1080" }
        if route == .jump { loadBastions() }
    }

    func chooseKey() {
        let panel = NSOpenPanel()
        let home = FileManager.default.homeDirectoryForCurrentUser
        let ssh = home.appendingPathComponent(".ssh", isDirectory: true)
        var isDirectory: ObjCBool = false
        let hasSSHFolder = FileManager.default.fileExists(atPath: ssh.path, isDirectory: &isDirectory)
        panel.directoryURL = hasSSHFolder && isDirectory.boolValue ? ssh : home
        panel.showsHiddenFiles = true
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let file = panel.url else { return }
        keyPath = file.path
        rememberKey(file.path)
    }

    private func rememberKey(_ path: String) {
        let path = path.trimmed
        guard !path.isEmpty else { return }
        settings.change {
            $0.recentPrivateKeyPaths = Array(([path] + $0.recentPrivateKeyPaths.filter { $0 != path }).prefix(Self.maximumKeyPaths))
            $0.lastAuthMethod = AuthMethod.key.rawValue
        }
    }

    // MARK: Tags

    var canAddTag: Bool { tags.count < Self.maximumTags }

    func addTag(_ name: String) {
        let name = name.trimmed
        guard canAddTag, (1...32).contains(name.count), !tags.contains(where: { $0.caseInsensitiveCompare(name) == .orderedSame }) else { return }
        tags.append(name)
        rememberTags()
    }

    func removeTag(_ name: String) { tags.removeAll { $0 == name } }

    var recentTags: [String] {
        settings.current.recentConnectionTags.filter { recent in !tags.contains { $0.caseInsensitiveCompare(recent) == .orderedSame } }
    }

    private func rememberTags() {
        guard !tags.isEmpty else { return }
        settings.change { settings in
            let others = settings.recentConnectionTags.filter { recent in !tags.contains { $0.caseInsensitiveCompare(recent) == .orderedSame } }
            settings.recentConnectionTags = Array((tags + others).prefix(Self.maximumRecentTags))
        }
    }

    // MARK: Bastions

    func loadBastions(select id: String? = nil) {
        let previous = bastions.first { $0.id == bastion }
        do {
            bastions = try hosts.bastions()
            let current = bastions.first { $0.id == (id ?? bastion) }
            if id == nil, let previous, previous != current {
                clearRouteSecrets()
                note("원본 경유 서버 프로필이 변경되었거나 삭제되었습니다. 다시 선택하거나 직접 확인하세요.",
                     "The source bastion profile changed or was deleted. Select it again or review the settings manually.")
            } else { bastion = current?.id }
        } catch {
            note("저장된 경유 서버를 읽지 못했습니다. 직접 입력하거나 다시 열어 주세요.",
                 "Could not load saved bastions. Enter one manually or reopen the list.")
        }
    }

    func chooseBastion(_ id: String?) async {
        guard let id else { return clearRouteSecrets() }
        guard let profile = try? hosts.host(id), profile.canBeBastion else {
            fill { (routeHost, routePort, routeUser, jumpMethod, jumpKey) = ("", "22", "", .password, "") }
            clearRouteSecrets()
            return note("선택한 경유 서버가 삭제되었거나 사용할 수 없습니다. 다시 선택하거나 직접 입력하세요.",
                        "The selected bastion was deleted or is unavailable. Select another or enter it manually.")
        }
        bastion = id
        // macOS may ask the user first. The terminals go on meanwhile, and another choice made by then counts.
        let stored = await Task.detached { [vault] in profile.credentialID.flatMap { try? vault.read($0) } }.value
        guard bastion == id else { return }
        let secret = stored ?? CredentialSecret(), isMissing = profile.credentialID != nil && stored == nil
        fill {
            route = .jump
            (routeHost, routePort, routeUser) = (profile.host, String(profile.port), profile.username)
            (jumpMethod, jumpKey) = (profile.authMethod == .interactive ? .password : profile.authMethod, profile.privateKeyPath)
            (routePassword, jumpPassphrase) = (secret.password, secret.privateKeyPassphrase)
        }
        bastion = id
        isStrict = true
        problem = nil
        if isMissing {
            note("경유 서버의 저장된 인증정보를 읽지 못했습니다. 비밀번호 또는 키 암호를 입력하세요.",
                 "Could not read the saved bastion credential. Enter its password or key passphrase.")
        } else {
            note("경유 서버 설정을 불러왔습니다. 현재 연결의 변경은 원본 프로필에 반영되지 않습니다.",
                 "Bastion settings loaded. Changes to this connection do not update the source profile.", .textMuted)
        }
    }

    private func fill(_ body: () -> Void) {
        let was = isFilling
        isFilling = true
        body()
        isFilling = was
    }

    /// Secrets belong to the server they were typed for.
    private func bastionEdited() { if !isFilling { clearRouteSecrets() } }

    private func clearRouteSecrets() {
        (routePassword, jumpPassphrase, bastion, bastionNote) = ("", "", nil, nil)
    }

    private func note(_ korean: String, _ english: String, _ role: Palette.Role = .statusAmber) { bastionNote = (T(korean, english), role) }

    func setOneTimeBastion(_ isOn: Bool) {
        guard isOn != isOneTimeBastion else { return }
        guard isOn else { return endOneTimeBastion() }
        baseline = Baseline(route: route, host: routeHost, port: routePort, user: routeUser, method: jumpMethod, key: jumpKey, command: command,
                            isStrict: isStrict, savesHost: savesHost, remembersSecrets: remembersSecrets)
        if route != .jump {
            fill { (route, routeHost, routePort, routeUser, jumpMethod, jumpKey) = (.jump, "", "22", "", .password, "") }
        }
        clearRouteSecrets()
        (isStrict, savesHost, remembersSecrets) = (true, false, false)
        loadBastions()
    }

    private func endOneTimeBastion() {
        guard let old = baseline else { return }
        baseline = nil
        fill {
            (route, routeHost, routePort, routeUser) = (old.route, old.host, old.port, old.user)
            (jumpMethod, jumpKey, command) = (old.method, old.key, old.command)
            (isStrict, savesHost) = (old.isStrict, old.savesHost)
            remembersSecrets = old.remembersSecrets && method != .agent
        }
        clearRouteSecrets()
    }

    /// Saves the address and the way to sign in as a host of its own.
    func saveBastion() async {
        guard !isSavingBastion, !isConnecting, route == .jump else { return }
        let host = routeHost.trimmed, user = routeUser.trimmed
        guard let port = Int(routePort), Endpoint(host: host, port: port) != nil, !user.isEmpty, jumpMethod != .key || !jumpKey.trimmed.isEmpty else {
            return fail(.routeHost, T("경유 서버 주소·포트·사용자·인증을 확인하세요.", "Check the bastion address, port, user, and authentication."))
        }
        var profile = HostProfile()
        (profile.host, profile.port, profile.username, profile.authMethod) = (host, port, user, jumpMethod)
        if jumpMethod == .key { profile.privateKeyPath = jumpKey.trimmed }
        isSavingBastion = true
        defer { isSavingBastion = false }
        let name = Box(host)
        let answer = await DialogCenter.shared.ask(T("Bastion 저장 · Beta", "Save Bastion · Beta"), primary: T("저장", "Save"), standard: .primary) {
            VStack(spacing: 12) {
                BoxField(box: name, label: T("이름", "Name"))
                Note(T("주소와 인증 방식만 새 Host로 저장합니다. 비밀번호와 키 암호는 저장하지 않습니다.",
                       "Save the address and authentication settings as a new Host. Passwords and key passphrases are not saved."), size: 12)
            }
        }
        guard answer == .primary else { return }
        do {
            profile.displayName = name.value.trimmed
            let saved = try hosts.save(profile)
            AppModel.shared.hosts.reload()
            loadBastions(select: saved.id)
            note("경유 서버 프로필을 저장했습니다. 비밀번호와 키 암호는 현재 연결에만 유지됩니다.",
                 "Bastion profile saved. Passwords and key passphrases remain only in this connection.", .textMuted)
        } catch {
            note("경유 서버 프로필을 저장하지 못했습니다. 입력과 로컬 저장소를 확인하세요.",
                 "Could not save the bastion profile. Check the inputs and local storage.")
        }
    }

    var bastionPath: String {
        func endpoint(_ host: String, _ port: String, _ empty: String) -> String {
            let host = host.trimmed.isEmpty ? empty : host.trimmed
            return "\(host.contains(":") ? "[\(host)]" : host):\(Int(port) ?? 22)"
        }
        return "\(T("내 Mac", "This Mac")) → \(endpoint(routeHost, routePort, T("중앙 서버", "Bastion"))) → \(endpoint(host, port, T("목적지", "Destination")))"
    }

    // MARK: ProxyCommand

    var commandPreview: (text: String, role: Palette.Role) {
        if command.trimmed.isEmpty {
            return (T("실행 미리보기는 명령을 입력하면 표시됩니다.", "The execution preview appears after you enter a command."), .textMuted)
        }
        guard let port = Int(port), (1...65535).contains(port) else {
            return (T("실행 미리보기 · 대상 포트를 확인하세요.", "Execution preview · check the target port."), .statusRed)
        }
        do {
            let text = try expandedCommand(port)
            return (T("실행 미리보기 · \(text)", "Execution preview · \(text)"), .textMuted)
        } catch { return (T("실행할 수 없음 · \(error.localizedDescription)", "Cannot execute · \(error.localizedDescription)"), .statusRed) }
    }

    private func expandedCommand(_ port: Int) throws -> String {
        guard let endpoint = Endpoint(host: host, port: port) else { throw ConnectionFailure.invalidInput(T("서버 주소를 확인하세요.", "Check the server address.")) }
        return try ProxyProcess.expand(command, endpoint: endpoint, user: user.trimmed)
    }

    // MARK: Draft

    /// Fills the form with a Telnet host the user wants to change.
    func fill(_ telnet: TelnetRequest) {
        clearSecrets()
        forgetHost()
        fill { isTelnet = true }
        (host, port, user) = (telnet.endpoint.host, String(telnet.endpoint.port), "")
        (displayName, group, environment, isFavorite) = (telnet.displayName, telnet.group, telnet.environment, telnet.isFavorite)
        tags = HostProfile.tags(telnet.tags)
        hostID = telnet.hostID
        (savesHost, isEditing, isOrganizing) = (hostID != nil, hostID != nil, true)
        if hostID != nil { savedServer = (host.trimmed, port, "", true) }
        problem = nil
        moveFocus(to: .host)
    }

    /// Fills the form with a connection the user wants to look at first.
    /// - Parameter editing: The saved host is to become what the form says, also at another address.
    func fill(_ draft: SSHRequest, editing: Bool = false) {
        endOneTimeBastion()
        savedServer = nil
        fill { isTelnet = false }
        let login = draft.target.login
        (host, port, user, displayName) = (login.endpoint.host, String(login.endpoint.port), login.user, draft.displayName.trimmed)
        (password, passphrase, keyPath) = ("", "", "")
        method = login.method.kind
        switch login.method {
        case .password(let text): password = text
        case .key(let path, let text): (keyPath, passphrase) = (path, text)
        case .agent, .interactive: break
        }
        fill {
            (routeHost, routePort, routeUser, routePassword, jumpMethod, jumpKey, jumpPassphrase, command) = ("", "", "", "", .password, "", "", "")
            proxyResolvesNames = true
            route = draft.target.route.kind
            switch draft.target.route {
            case .direct: break
            case .http(let proxy), .socks4(let proxy), .socks5(let proxy):
                (routeHost, routePort, routeUser, routePassword) = (proxy.host, String(proxy.port), proxy.user, proxy.password)
                proxyResolvesNames = proxy.resolvesNames
            case .jump(let jump):
                (routeHost, routePort, routeUser, jumpMethod) = (jump.endpoint.host, String(jump.endpoint.port), jump.user, jump.method.kind)
                if case .password(let text) = jump.method { routePassword = text }
                if case .key(let path, let text) = jump.method { (jumpKey, jumpPassphrase) = (path, text) }
            case .command(let text): command = text
            }
        }
        (bastion, bastionNote) = (nil, nil)
        isStrict = draft.target.requiresRoute
        keepAlive = String(draft.target.keepAliveSeconds)
        let rule = draft.target.tunnels.first
        tunnel = rule?.kind
        otherTunnels = Array(draft.target.tunnels.dropFirst())
        if let rule {
            (bindHost, bindPort) = (rule.bindHost, String(rule.bindPort))
            (destinationHost, destinationPort) = (rule.destinationHost, rule.destinationPort > 0 ? String(rule.destinationPort) : "")
        }
        (hostID, credentialID) = (draft.hostID, draft.credentialID)
        if hostID != nil { savedServer = (host.trimmed, port, user.trimmed, false) }
        (isEditing, hasNewServer) = (editing && hostID != nil, false)
        carried = draft.encoding.map { (host.trimmed, port, user.trimmed, $0) }
        savesHost = draft.savesHost || hostID != nil
        remembersSecrets = draft.remembersSecrets && credentialID != nil
        isSecretUnread = draft.isSecretMissing && credentialID != nil
        (group, isFavorite, environment) = (draft.group.trimmed, draft.isFavorite, draft.environment)
        tags = HostProfile.tags(draft.tags)
        isOrganizing = draft.savesHost || hostID != nil || !displayName.isEmpty || !group.isEmpty || !tags.isEmpty || isFavorite
        isAdvanced = route != .direct || isStrict || tunnel != nil
        problem = nil
        if draft.target.route.kind == .jump, jumpMethod == .key, jumpKey.trimmed.isEmpty { return moveFocus(to: .jumpKey) }
        moveFocus(to: host.isEmpty ? .host : method == .password ? .password : method == .key ? (keyPath.isEmpty ? .keyPath : .passphrase) : .host)
    }

    func removeOtherTunnels() { otherTunnels = [] }

    func clearSecrets() {
        (password, passphrase, routePassword, jumpPassphrase, bastion, bastionNote) = ("", "", "", "", nil, nil)
        endOneTimeBastion()
    }

    // MARK: Submitting

    func fail(_ input: Input, _ text: String) {
        problem = Problem(input: input, text: text)
        if ![.host, .user, .port, .password, .keyPath, .passphrase].contains(input) { isAdvanced = true }
        moveFocus(to: input)
    }

    private func port(_ text: String) -> Int? { Int(text).flatMap { (1...65535).contains($0) ? $0 : nil } }

    private func endpoint() throws -> Endpoint {
        guard !host.trimmed.isEmpty else { throw Problem(input: .host, text: T("서버 주소를 입력하세요.", "Enter a server address.")) }
        guard let number = port(port) else {
            throw Problem(input: .port, text: T("포트는 1~65535 사이여야 합니다.", "The port must be between 1 and 65535."))
        }
        guard let endpoint = Endpoint(host: host, port: number) else {
            throw Problem(input: .host, text: T("서버 주소를 확인하세요.", "Check the server address."))
        }
        return endpoint
    }

    /// The Telnet connection the form describes. The server asks for a sign-in itself, in the terminal.
    func telnetRequest() throws -> TelnetRequest {
        var request = TelnetRequest(endpoint: try endpoint(), displayName: displayName.trimmed, tags: tags)
        request.savesHost = savesHost
        request.hostID = hasNewServer && !savesHost ? nil : hostID
        if savesHost { (request.group, request.environment, request.isFavorite) = (group.trimmed, environment, isFavorite) }
        return request
    }

    /// The connection the form describes.
    func request() throws -> SSHRequest {
        guard !host.trimmed.isEmpty else { throw Problem(input: .host, text: T("서버 주소를 입력하세요.", "Enter a server address.")) }
        guard !user.trimmed.isEmpty else { throw Problem(input: .user, text: T("사용자 이름을 입력하세요.", "Enter a user name.")) }
        let endpoint = try endpoint()
        if method == .key, keyPath.trimmed.isEmpty {
            throw Problem(input: .keyPath, text: T("개인 키 파일을 선택하세요.", "Choose a private-key file."))
        }
        if isStrict, route == .direct {
            throw Problem(input: .route, text: T("엄격 경로에서는 프록시 또는 점프 경로를 선택해야 합니다. (STRICT_ROUTE_DIRECT_BLOCKED)",
                                                 "Strict route requires a proxy or jump route. (STRICT_ROUTE_DIRECT_BLOCKED)"))
        }
        let login = SSHLogin(endpoint: endpoint, user: user.trimmed, method: method(method, password, keyPath, passphrase))
        var target = SSHTarget(login: login, route: try chosenRoute(port), requiresRoute: isStrict,
                               keepAliveSeconds: min(Int(keepAlive) ?? 0, 3600))
        target.tunnels = try (tunnel.map { [try rule($0, port)] } ?? []) + otherTunnels
        var request = SSHRequest(target: target)
        request.displayName = displayName.trimmed
        request.tags = tags
        request.isOneTimeBastion = isOneTimeBastion
        request.savesHost = savesHost && !isOneTimeBastion
        request.remembersSecrets = request.savesHost && remembersSecrets
        // Without being saved, another server is just another one, also while a host is edited.
        (request.hostID, request.credentialID) = (hasNewServer && !request.savesHost ? nil : hostID, credentialID)
        if let carried, (carried.host, carried.port, carried.user) == (host.trimmed, self.port, user.trimmed) { request.encoding = carried.encoding }
        request.isSecretMissing = isSecretUnread && credentialID != nil
        if request.savesHost || isOneTimeBastion {
            (request.group, request.environment, request.isFavorite) = (group.trimmed, environment, isFavorite)
        }
        return request
    }

    private func method(_ kind: AuthMethod, _ password: String, _ path: String, _ passphrase: String) -> SSHMethod {
        switch kind {
        case .password: .password(password)
        case .key: .key(path: path.trimmed, passphrase: passphrase)
        case .agent: .agent
        case .interactive: .interactive
        }
    }

    private func chosenRoute(_ port: (String) -> Int?) throws -> SSHRoute {
        if route == .command {
            guard !command.trimmed.isEmpty else { throw Problem(input: .command, text: T("ProxyCommand를 입력하세요.", "Enter a ProxyCommand.")) }
            do { _ = try expandedCommand(port(self.port) ?? 22) } catch {
                throw Problem(input: .command, text: T("ProxyCommand 안전성 검사 실패: \(error.localizedDescription)",
                                                       "ProxyCommand safety check failed: \(error.localizedDescription)"))
            }
            return .command(command.trimmed)
        }
        guard route.usesServer else { return .direct }
        guard let number = port(routePort), let endpoint = Endpoint(host: routeHost, port: number) else {
            throw Problem(input: .routeHost, text: T("프록시 주소와 포트를 확인하세요.", "Check the proxy host and port."))
        }
        let proxy = ProxyServer(host: endpoint.host, port: number, user: routeUser.trimmed, password: routePassword, resolvesNames: proxyResolvesNames)
        switch route {
        case .http: return .http(proxy)
        case .socks4: return .socks4(proxy)
        case .socks5: return .socks5(proxy)
        default:
            guard !routeUser.trimmed.isEmpty else {
                throw Problem(input: .routeUser, text: T("점프 호스트 사용자를 입력하세요.", "Enter the jump-host username."))
            }
            guard jumpMethod != .key || !jumpKey.trimmed.isEmpty else {
                throw Problem(input: .jumpKey, text: T("점프 호스트 개인 키 경로를 입력하세요.", "Enter the jump-host private-key path."))
            }
            return .jump(SSHLogin(endpoint: endpoint, user: routeUser.trimmed, method: method(jumpMethod, routePassword, jumpKey, jumpPassphrase)))
        }
    }

    private func rule(_ kind: HostTunnel.Kind, _ port: (String) -> Int?) throws -> HostTunnel {
        guard let bind = port(bindPort), !bindHost.trimmed.isEmpty else {
            throw Problem(input: .bindPort, text: T("포워딩 바인드 주소와 포트를 확인하세요.", "Check the forwarding bind host and port."))
        }
        if kind == .dynamic { return HostTunnel(.dynamic, bindHost: bindHost.trimmed, bindPort: bind) }
        guard let destination = port(destinationPort), !destinationHost.trimmed.isEmpty else {
            throw Problem(input: .destinationPort, text: T("포워딩 대상 주소와 포트를 확인하세요.", "Check the forwarding destination host and port."))
        }
        return HostTunnel(kind, bindHost: bindHost.trimmed, bindPort: bind, destinationHost: destinationHost.trimmed, destinationPort: destination)
    }

    func submit() async {
        guard !isConnecting else { return }
        problem = nil
        if isTelnet { return await submitTelnet() }
        if hasNewServer, method == .password, password.isEmpty {
            return fail(.password, T("연결 대상이 바뀌어 저장된 비밀번호를 비웠습니다. 새 대상의 비밀번호를 입력하세요. 연결에 성공하면 저장된 호스트를 갱신합니다.",
                                     "The target changed, so the saved password was cleared. Enter the password for the new target. The saved host is updated once connected."))
        }
        let request: SSHRequest
        do { request = try self.request() } catch {
            if let problem = error as? Problem { fail(problem.input, problem.text) }
            return
        }
        settings.change { $0.lastAuthMethod = method.rawValue }
        if method == .key { rememberKey(keyPath) }
        rememberTags()
        if !settings.save() {
            problem = Problem(input: .host, text: T("설정을 저장하지 못했습니다. 연결은 계속할 수 있습니다.", "Settings could not be saved. You can still connect."))
        }
        isConnecting = true
        let server = (host, port, user)
        // The form can stay open beside the new tab. The request has its own copy, and what is typed from now on stays.
        clearSecrets()
        let session = await AppModel.shared.open(request)
        isConnecting = false
        // Another server that was typed in the meantime keeps its own values.
        guard (host, port, user) == server else { return }
        // The next one typed here is not this host, and must not take its place in the list.
        if session?.ssh?.isConnected == true { forgetHost() }
    }

    private func submitTelnet() async {
        let request: TelnetRequest
        do { request = try telnetRequest() } catch {
            if let problem = error as? Problem { fail(problem.input, problem.text) }
            return
        }
        rememberTags()
        isConnecting = true
        let server = (host, port)
        let session = await AppModel.shared.openTelnet(request)
        isConnecting = false
        if isTelnet, (host, port) == server, session?.opened != nil { forgetHost() }
    }
}
