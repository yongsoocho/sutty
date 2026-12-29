import Foundation

enum HostEnvironment: String, CaseIterable {
    case unclassified = "Unclassified", development = "Development", staging = "Staging", production = "Production"

    init(text: String) {
        self = switch text.trimmed.lowercased() {
        case "development", "dev": .development
        case "staging", "stage": .staging
        case "production", "prod": .production
        default: .unclassified
        }
    }

    @MainActor var title: String {
        switch self {
        case .unclassified: T("미분류", "Unclassified")
        case .development: T("개발", "Development")
        case .staging: T("스테이징", "Staging")
        case .production: T("운영", "Production")
        }
    }
}

enum AuthMethod: String, CaseIterable, Codable {
    case password = "Password", key = "PublicKey", agent = "Agent", interactive = "KeyboardInteractive"

    init(text: String) {
        self = switch text.trimmed.lowercased() {
        case "publickey", "public-key", "key": .key
        case "agent", "sshagent", "ssh-agent": .agent
        case "keyboardinteractive", "keyboard-interactive", "otp": .interactive
        default: .password
        }
    }

    @MainActor var title: String {
        switch self {
        case .password: T("비밀번호", "Password")
        case .key: T("개인 키", "Private key")
        case .agent: "SSH Agent"
        case .interactive: "OTP / MFA"
        }
    }
}

/// How a saved host is reached. The JSON is the one Sutty for Windows writes.
struct HostRoute: Codable, Equatable {
    enum State { case valid, unsupported, corrupt }

    enum Kind: String, CaseIterable {
        case direct = "Direct", http = "HttpConnect", socks4 = "Socks4", socks5 = "Socks5", jump = "SshJump",
             command = "ExternalProxyCommand"

        init?(text: String) {
            let text = text.trimmed.lowercased()
            if text.isEmpty { self = .direct; return }
            guard let kind = Self.allCases.first(where: { $0.rawValue.lowercased() == text }) else { return nil }
            self = kind
        }

        var usesServer: Bool { self != .direct && self != .command }
        @MainActor var title: String {
            switch self {
            case .direct: T("직접 연결", "Direct")
            case .http: "HTTP CONNECT"
            case .socks4: "SOCKS4"
            case .socks5: "SOCKS5"
            case .jump: "SSH Jump"
            case .command: "ProxyCommand"
            }
        }
    }

    var id = "direct"
    var type = Kind.direct.rawValue
    var host = ""
    var port = 0
    var username = ""
    var authMethod = AuthMethod.password.rawValue
    var privateKeyPath = ""
    var command = ""
    var proxyDns = true
    /// Never fall back to a direct connection.
    var disableDirect = false
    var state = State.valid
    var canConnect: Bool { state == .valid }
    var kind: Kind { Kind(text: type) ?? .direct }

    /// Whether a password for the way there goes to the same server and account.
    func hasSameServer(as other: HostRoute) -> Bool {
        (kind, host.trimmed.lowercased(), port, username.trimmed) == (other.kind, other.host.trimmed.lowercased(), other.port, other.username.trimmed)
    }

    private enum CodingKeys: String, CodingKey {
        case id, type, host, port, username, authMethod, privateKeyPath, command, proxyDns, disableDirect
    }
    private enum OldKeys: String, CodingKey { case enterpriseMode }

    init() {}
    init(_ kind: Kind) { (id, type) = (kind.rawValue.lowercased(), kind.rawValue) }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        func read<Value: Decodable>(_ key: CodingKeys, _ standard: Value) throws -> Value {
            try values.decodeIfPresent(Value.self, forKey: key) ?? standard
        }
        id = try read(.id, "direct")
        type = try read(.type, "Direct")
        host = try read(.host, "")
        port = try read(.port, 0)
        username = try read(.username, "")
        authMethod = try read(.authMethod, "Password")
        privateKeyPath = try read(.privateKeyPath, "")
        command = try read(.command, "")
        proxyDns = try read(.proxyDns, true)
        let old = try decoder.container(keyedBy: OldKeys.self).decodeIfPresent(Bool.self, forKey: .enterpriseMode)
        disableDirect = try read(.disableDirect, false) || old == true
    }

    static func invalid(_ state: State) -> HostRoute {
        var route = HostRoute()
        (route.id, route.disableDirect, route.state) = ("invalid-route", true, state)
        return route
    }

    func normalized() throws -> HostRoute {
        guard state == .valid else { throw InvalidValue("Select and save a supported connection route before connecting.") }
        guard let kind = Kind(text: type) else { throw InvalidValue("The saved route type is not supported.") }
        var route = HostRoute(kind)
        route.id = id.trimmed.isEmpty ? route.id : try id.clean(128, "route id")
        route.proxyDns = proxyDns
        route.disableDirect = disableDirect
        if kind.usesServer {
            route.host = try host.clean(255, "route host")
            guard !route.host.isEmpty, (1...65_535).contains(port) else {
                throw InvalidValue("A saved route requires a valid host and port.")
            }
            route.port = port
            route.username = try username.clean(128, "route username")
        }
        if kind == .command {
            route.command = try command.clean(4096, "ProxyCommand")
            guard !route.command.isEmpty else { throw InvalidValue("A saved ProxyCommand route requires a command.") }
        }
        if kind == .jump {
            let method = AuthMethod(text: authMethod)
            route.authMethod = method.rawValue
            if method == .key { route.privateKeyPath = try privateKeyPath.clean(2048, "route private-key path") }
        }
        return route
    }

    /// A route that cannot be read must stop the connection, not turn into a direct one.
    static func read(_ json: String) -> HostRoute {
        if json.trimmed.isEmpty { return HostRoute() }
        guard let route = try? JSONDecoder().decode(HostRoute.self, from: Data(json.utf8)) else { return .invalid(.corrupt) }
        if route.id == "invalid-route", route.disableDirect { return .invalid(.corrupt) }
        guard Kind(text: route.type) != nil else { return .invalid(.unsupported) }
        return (try? route.normalized()) ?? .invalid(.corrupt)
    }
}

struct HostTunnel: Codable, Equatable, Hashable {
    enum Kind: String, CaseIterable { case local = "Local", remote = "Remote", dynamic = "Dynamic" }

    var type = Kind.local.rawValue
    var bindHost = "127.0.0.1"
    var bindPort = 0
    var destinationHost = "127.0.0.1"
    var destinationPort = 0
    var kind: Kind { Kind(rawValue: type) ?? .local }

    init(_ kind: Kind = .local, bindHost: String = "127.0.0.1", bindPort: Int = 0,
         destinationHost: String = "127.0.0.1", destinationPort: Int = 0) {
        (type, self.bindHost, self.bindPort) = (kind.rawValue, bindHost, bindPort)
        (self.destinationHost, self.destinationPort) = (destinationHost, destinationPort)
    }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        type = try values.decodeIfPresent(String.self, forKey: .type) ?? "Local"
        bindHost = try values.decodeIfPresent(String.self, forKey: .bindHost) ?? "127.0.0.1"
        bindPort = try values.decodeIfPresent(Int.self, forKey: .bindPort) ?? 0
        destinationHost = try values.decodeIfPresent(String.self, forKey: .destinationHost) ?? "127.0.0.1"
        destinationPort = try values.decodeIfPresent(Int.self, forKey: .destinationPort) ?? 0
    }

    func normalized() throws -> HostTunnel {
        let bind = try bindHost.clean(255, "tunnel bind host")
        guard !bind.isEmpty, (1...65_535).contains(bindPort) else { throw InvalidValue("A tunnel requires a valid bind host and port.") }
        guard kind != .dynamic else { return HostTunnel(.dynamic, bindHost: bind, bindPort: bindPort) }
        let destination = try destinationHost.clean(255, "tunnel destination host")
        guard !destination.isEmpty, (1...65_535).contains(destinationPort) else {
            throw InvalidValue("A local or remote tunnel requires a valid destination.")
        }
        return HostTunnel(kind, bindHost: bind, bindPort: bindPort, destinationHost: destination, destinationPort: destinationPort)
    }
}

struct HostProfile: Identifiable, Equatable {
    /// A host Sutty connects to itself, or a command that runs in a local terminal.
    static let sshKind = "SuttySsh"
    /// An address and a port, reached in plain text. It has no sign-in, route or tunnels. Windows uses the same name.
    static let telnetKind = "Telnet"
    static let telnetPort = 23

    var id = ""
    var launchKind = HostProfile.sshKind
    var launchCommand = ""
    var displayName = ""
    var host = ""
    var port = 22
    var username = ""
    var authMethod = AuthMethod.password
    var privateKeyPath = ""
    var tags: [String] = []
    var groupName = ""
    var environment = HostEnvironment.unclassified
    var isFavorite = false
    /// The Keychain item with this host's secrets.
    var credentialID: String?
    /// Nil keeps the alias that is already saved.
    var authenticationAlias: String?
    var route = HostRoute()
    var tunnels: [HostTunnel] = []
    var created = Date.distantPast
    var updated = Date.distantPast
    var lastConnected: Date?

    var isSSH: Bool { launchKind == Self.sshKind }
    var isTelnet: Bool { launchKind == Self.telnetKind }
    var isCommand: Bool { !isSSH && !isTelnet }
    /// One server and account, however the profile is named.
    var identity: String { Self.identity(host, port, username) }

    static func identity(_ host: String, _ port: Int, _ username: String) -> String {
        "\(host.trimmed.lowercased())\u{1f}\(port)\u{1f}\(username.trimmed)"
    }

    static func tags(_ values: [String], limit: Int = 16) -> [String] {
        var seen = Set<String>()
        return Array(values.map(\.trimmed).filter {
            !$0.isEmpty && $0.count <= 32 && !$0.hasControlCharacters && seen.insert($0.lowercased()).inserted
        }.prefix(limit))
    }

    static func isValid(id: String) -> Bool {
        (1...128).contains(id.count) && id.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") }
    }

    func normalized() throws -> HostProfile {
        if isCommand { return try normalizedCommand() }
        if isTelnet { return try normalizedTelnet() }
        var profile = self
        guard launchCommand.trimmed.isEmpty else { throw InvalidValue("An SSH profile cannot contain an external launch command.") }
        profile.launchCommand = ""
        profile.host = host.trimmed
        guard (1...255).contains(profile.host.count), !profile.host.hasControlCharacters else {
            throw InvalidValue("A valid host name or address is required.")
        }
        if !(1...65_535).contains(port) { profile.port = 22 }
        profile.displayName = displayName.trimmed.isEmpty ? profile.host : try displayName.clean(128, "saved host name")
        profile.username = try username.clean(128, "user name")
        profile.privateKeyPath = authMethod == .key ? try privateKeyPath.clean(2048, "private-key path") : ""
        profile.groupName = try groupName.clean(64, "group name")
        profile.tags = Self.tags(tags)
        if let id = credentialID, !Self.isValid(id: id) { throw InvalidValue("The saved-host id contains unsupported characters.") }
        profile.authenticationAlias = try (authenticationAlias ?? "").clean(64, "authentication alias")
        profile.route = try route.normalized()
        profile.tunnels = try tunnels.prefix(32).map { try $0.normalized() }
        return profile
    }

    private func normalizedTelnet() throws -> HostProfile {
        var profile = HostProfile()
        (profile.id, profile.launchKind, profile.environment, profile.isFavorite) = (id, launchKind, environment, isFavorite)
        profile.host = host.trimmed
        guard Endpoint(host: profile.host, port: Self.telnetPort) != nil, profile.host.count <= 255, !profile.host.hasControlCharacters else {
            throw InvalidValue("A valid host name or address is required.")
        }
        profile.port = (1...65_535).contains(port) ? port : Self.telnetPort
        profile.displayName = displayName.trimmed.isEmpty ? profile.host : try displayName.clean(128, "saved host name")
        profile.groupName = try groupName.clean(64, "group name")
        profile.tags = Self.tags(tags)
        profile.authenticationAlias = ""
        return profile
    }

    private func normalizedCommand() throws -> HostProfile {
        let command = try LaunchCommand(launchCommand)
        guard command.kind.rawValue == launchKind else { throw InvalidValue("The external launch type is unsupported.") }
        var profile = HostProfile()
        profile.id = id
        profile.launchKind = launchKind
        profile.launchCommand = command.text
        profile.displayName = try LaunchCommand.displayName(displayName, for: command.text)
        profile.tags = Self.tags(tags)
        profile.groupName = try groupName.clean(64, "group name")
        profile.environment = environment
        profile.isFavorite = isFavorite
        profile.authenticationAlias = ""
        return profile
    }
}

extension String {
    /// The trimmed text, or an error that names the field.
    func clean(_ limit: Int, _ field: String) throws -> String {
        let text = trimmed
        guard text.count <= limit, !text.hasControlCharacters else { throw InvalidValue("The \(field) is invalid.") }
        return text
    }
}
