import Foundation

/// A text in both languages of the app. Work outside the main thread makes these; the screen picks one.
struct Bilingual: Equatable, Sendable {
    let korean: String
    let english: String
    init(_ korean: String, _ english: String) { (self.korean, self.english) = (korean, english) }
    init(_ text: String) { (korean, english) = (text, text) }
    @MainActor var text: String { T(korean, english) }
    /// The same where the caller can be on another thread, as with the description of an error.
    var plain: String { Thread.isMainThread ? MainActor.assumeIsolated { text } : english }
}

enum SSHMethod: Equatable, Sendable {
    case password(String)
    case key(path: String, passphrase: String)
    case agent
    case interactive

    var kind: AuthMethod {
        switch self {
        case .password: .password
        case .key: .key
        case .agent: .agent
        case .interactive: .interactive
        }
    }

    var withoutSecrets: SSHMethod {
        switch self {
        case .password: .password("")
        case .key(let path, _): .key(path: path, passphrase: "")
        case .agent, .interactive: self
        }
    }
}

struct SSHLogin: Equatable, Sendable {
    var endpoint: Endpoint
    var user: String
    var method: SSHMethod
    /// Offer the agent's keys before asking for the password.
    var triesAgentFirst = false
}

struct ProxyServer: Equatable, Sendable {
    var host: String
    var port: Int
    var user = ""
    var password = ""
    /// The proxy looks up the server's name instead of this Mac.
    var resolvesNames = true
}

/// What stands between this Mac and the server.
enum SSHRoute: Equatable, Sendable {
    case direct
    case http(ProxyServer)
    case socks4(ProxyServer)
    case socks5(ProxyServer)
    /// Another SSH server, with its own host key check and sign-in.
    case jump(SSHLogin)
    case command(String)

    var kind: HostRoute.Kind {
        switch self {
        case .direct: .direct
        case .http: .http
        case .socks4: .socks4
        case .socks5: .socks5
        case .jump: .jump
        case .command: .command
        }
    }

    var summary: String {
        switch self {
        case .direct: "direct"
        case .http(let proxy), .socks4(let proxy), .socks5(let proxy): "\(kind.rawValue)(\(proxy.host):\(proxy.port))"
        case .jump(let login): "SshJump(\(login.endpoint))"
        case .command: "ExternalProxyCommand"
        }
    }

    var withoutSecrets: SSHRoute {
        func clean(_ proxy: ProxyServer) -> ProxyServer {
            var proxy = proxy
            proxy.password = ""
            return proxy
        }
        return switch self {
        case .direct, .command: self
        case .http(let proxy): .http(clean(proxy))
        case .socks4(let proxy): .socks4(clean(proxy))
        case .socks5(let proxy): .socks5(clean(proxy))
        case .jump(let login): .jump(login.withoutSecrets)
        }
    }
}

extension SSHLogin {
    var withoutSecrets: SSHLogin {
        var login = self
        login.method = method.withoutSecrets
        return login
    }
}

struct SSHTarget: Equatable, Sendable {
    var login: SSHLogin
    var route = SSHRoute.direct
    /// Never connect without the route, whatever goes wrong with it.
    var requiresRoute = false
    /// Zero sends none.
    var keepAliveSeconds = 30
    var tunnels: [HostTunnel] = []
    var startsTunnels = true
    /// The only host key that is accepted, as SHA256:…
    var requiredHostKey: String?

    var withoutSecrets: SSHTarget {
        var target = self
        target.login = login.withoutSecrets
        target.route = route.withoutSecrets
        return target
    }
}

enum HostKeyDecision: Sendable { case cancel, once, save }

struct SignInPrompt: Equatable, Sendable {
    let text: String
    let isSecret: Bool
}

/// Decisions only the user can make while a connection is being set up.
struct SSHQuestions: Sendable {
    var trust: @Sendable (HostKey, Endpoint) async -> HostKeyDecision
    /// A saved key that no longer matches. The answer is the reason for replacing it, or nil to stop.
    var replace: @Sendable (_ saved: HostKey, _ presented: HostKey, Endpoint) async -> String?
    /// Nil cancels the sign-in.
    var answer: @Sendable (_ title: String, _ prompts: [SignInPrompt]) async -> [String]?
}

/// What both sides agreed on, for the connection details and a support bundle.
struct SSHAgreement: Equatable, Sendable {
    var serverVersion = ""
    var clientVersion = ""
    var keyExchange = ""
    var hostKeyAlgorithm = ""
    var hostKeyFingerprint = ""
    var cipherOut = ""
    var cipherIn = ""
    var macOut = ""
    var macIn = ""
    var compressionOut = ""
    var compressionIn = ""
}
