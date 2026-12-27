import Foundation

/// What the connection form holds while the user fills it in.
struct ConnectionDraft {
    enum Service: Hashable { case ssh, telnet }
    enum Method: Hashable, CaseIterable { case password, key, agent, interactive }

    struct Login {
        var host = ""
        var port = "22"
        var user = ""
        var method = Method.password
        var password = ""
        var keyPath = ""
        var passphrase = ""

        /// Nil until everything needed is there and valid.
        var login: SSHLogin? {
            guard let number = Int(port), let endpoint = Endpoint(host: host, port: number),
                  !user.isEmpty, ConnectionLink.isValid(user: user), method != .key || !keyPath.isEmpty else { return nil }
            let chosen: SSHMethod = switch method {
            case .password: .password(password)
            case .key: .key(path: keyPath, passphrase: passphrase)
            case .agent: .agent
            case .interactive: .interactive
            }
            return SSHLogin(endpoint: endpoint, user: user, method: chosen)
        }

        init() {}

        init(_ login: SSHLogin) {
            host = login.endpoint.host
            port = String(login.endpoint.port)
            user = login.user
            switch login.method {
            case .password(let password): (method, self.password) = (.password, password)
            case .key(let path, let passphrase): (method, keyPath, self.passphrase) = (.key, path, passphrase)
            case .agent: method = .agent
            case .interactive: method = .interactive
            }
        }

        /// Accepts what people paste into a host field: user@server, or with a port.
        @discardableResult
        mutating func splitHost() -> String? {
            var pastedPort: String?
            var text = host.trimmingCharacters(in: .whitespaces)
            if let at = text.lastIndex(of: "@") {
                user = String(text[..<at])
                text = String(text[text.index(after: at)...])
            }
            if let colon = text.lastIndex(of: ":"), text.hasSuffix("]") == false,
               text.filter({ $0 == ":" }).count == 1 || text.contains("]:"), Int(text[text.index(after: colon)...]) != nil {
                port = String(text[text.index(after: colon)...])
                pastedPort = port
                text = String(text[..<colon])
            }
            host = text
            return pastedPort
        }
    }

    var service = Service.ssh
    var target = Login()
    var usesJump = false
    var jump = Login()
    var telnetPort = "23"

    init() {}

    init(_ target: SSHTarget) {
        self.target = Login(target.login)
        if let jump = target.jump {
            usesJump = true
            self.jump = Login(jump)
        }
    }

    init(_ link: ConnectionLink) {
        target.host = link.endpoint.host
        target.user = link.user
        if link.kind == .ssh {
            target.port = String(link.endpoint.port)
        } else {
            service = .telnet
            telnetPort = String(link.endpoint.port)
        }
    }

    // Validation and submission must resolve the same address.
    var submittedKind: TerminalSession.Kind? {
        var copy = self
        switch service {
        case .ssh:
            copy.target.splitHost()
            if usesJump { copy.jump.splitHost() }
        case .telnet:
            if let port = copy.target.splitHost() { copy.telnetPort = port }
        }
        return copy.kind
    }

    var kind: TerminalSession.Kind? {
        switch service {
        case .telnet:
            return Int(telnetPort).flatMap { Endpoint(host: target.host, port: $0) }.map { .telnet($0) }
        case .ssh:
            guard let login = target.login else { return nil }
            guard usesJump else { return .ssh(SSHTarget(login: login)) }
            return jump.login.map { .ssh(SSHTarget(login: login, jump: $0)) }
        }
    }
}
