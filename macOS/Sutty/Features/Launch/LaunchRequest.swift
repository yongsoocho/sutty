import Foundation

/// What the arguments of a start ask for. The arguments are those of Sutty for Windows, so a program
/// that starts it, or PuTTY, needs only another path.
struct LaunchRequest: Equatable {
    /// One server, given in full.
    struct Server: Equatable {
        var endpoint: Endpoint
        var user = ""
        var method = AuthMethod.password
        var keyPath = ""
        /// Runs the commands in this file once instead of opening a tab.
        var commandFile = ""
        var requiredHostKey: String?
        var tunnels: [HostTunnel] = []
        var mode = SSHRequest.Mode.integrated
        var path = "/"
    }

    /// Changes to a saved PuTTY session.
    struct Changes: Equatable {
        var user: String?
        var port: Int?
        var keyPath: String?
        var usesAgent: Bool?
        var requiredHostKey: String?
    }

    enum Action: Equatable {
        case standard, help, version
        case savedHost(String)
        case profile(String, Changes?)
        case server(Server)
        case telnet(Endpoint)
        /// The number of the argument counts from one. Zero is for the line as a whole.
        case invalid(String, Int)
    }

    var action: Action

    /// Whether the open window can do this for another process.
    var canForward: Bool {
        switch action {
        case .savedHost, .profile, .telnet: true
        case .server(let server): server.commandFile.isEmpty
        case .standard, .help, .version, .invalid: false
        }
    }

    /// - Parameter folder: What a relative path in the arguments is relative to.
    static func parse(_ arguments: [String], folder: String = FileManager.default.currentDirectoryPath) -> LaunchRequest {
        do { return LaunchRequest(action: try LaunchParser(tokens: arguments, folder: folder).parse()) } catch let problem as LaunchParser.Problem {
            return LaunchRequest(action: .invalid(problem.code, problem.number))
        } catch { return LaunchRequest(action: .invalid("UNSUPPORTED_ARGUMENTS", 0)) }
    }

    /// macOS and Xcode start apps with arguments of their own.
    static func ownArguments(_ arguments: [String]) -> [String] {
        var result: [String] = []
        var rest = arguments[...]
        while let argument = rest.popFirst() {
            if argument.hasPrefix("-psn_") { continue }
            guard argument.hasPrefix("-NS") || argument.hasPrefix("-Apple") || argument.hasPrefix("-com.apple.") else {
                result.append(argument)
                continue
            }
            if let next = rest.first, !next.hasPrefix("-") { rest.removeFirst() }
        }
        return result
    }
}

private struct LaunchParser {
    struct Problem: Error { let code: String, number: Int }

    let tokens: [String]
    let folder: String

    private func fail(_ code: String, _ number: Int = 0) -> Problem { Problem(code: code, number: number) }

    func parse() throws -> LaunchRequest.Action {
        guard let first = tokens.first else { return .standard }
        if tokens.count == 1, ["--help", "-h", "/?"].contains(first) { return .help }
        if tokens.count == 1, ["--version", "-V"].contains(first) { return .version }
        let name = first.lowercased()
        if (tokens.count == 2 && name == "--host") || (tokens.count == 1 && name.hasPrefix("--host=")) {
            let reference = (tokens.count == 2 ? tokens[1] : String(first.dropFirst("--host=".count))).trimmed
            guard (1...128).contains(reference.utf16.count), !reference.hasControlCharacters else { throw fail("INVALID_HOST_REFERENCE") }
            return .savedHost(reference)
        }
        if name.hasPrefix("sftp://") { return try sftp() }
        if name.hasPrefix("ssh://") { return try sshAddress() }
        return namesTelnet ? try telnet() : try ssh(tokens)
    }

    // MARK: Values

    private func port(_ text: String) -> Int? {
        guard !text.isEmpty, text.allSatisfy({ $0.isASCII && $0.isNumber }), let port = UInt16(text), port > 0 else { return nil }
        return Int(port)
    }

    private func isUser(_ text: String) -> Bool {
        (1...128).contains(text.utf16.count) && !text.hasControlCharacters && !text.contains { $0.isWhitespace || "@:/".contains($0) }
    }

    private func endpoint(_ host: String, _ port: Int) -> Endpoint? {
        guard !host.hasControlCharacters, !host.contains(where: { $0.isWhitespace || "%/@".contains($0) }),
              // Brackets belong to IPv6 addresses only.
              host.contains(":") || !host.contains(where: { "[]".contains($0) }) else { return nil }
        return Endpoint(host: host, port: port)
    }

    private func localPath(_ text: String) -> String? {
        guard !text.contains("\0"), !text.hasPrefix("//") else { return nil }
        let path = (text as NSString).expandingTildeInPath
        return URL(fileURLWithPath: path, relativeTo: URL(fileURLWithPath: folder, isDirectory: true)).standardizedFileURL.path
    }

    private func isValue(_ text: String) -> Bool { !text.trimmed.isEmpty && !text.hasPrefix("-") && !text.hasControlCharacters }

    private func tunnel(_ option: String, _ text: String) -> HostTunnel? {
        let parts = text.split(separator: ":", omittingEmptySubsequences: false).map(String.init)
        guard let bind = port(parts[0]) else { return nil }
        if option == "-D" { return parts.count == 1 ? HostTunnel(.dynamic, bindPort: bind) : nil }
        guard parts.count == 3, let destination = port(parts[2]), Endpoint(host: parts[1], port: destination) != nil else { return nil }
        return HostTunnel(option == "-L" ? .local : .remote, bindPort: bind, destinationHost: parts[1], destinationPort: destination)
    }

    // MARK: SSH

    private func ssh(_ given: [String]) throws -> LaunchRequest.Action {
        var tokens = given
        var host: String?, user: String?, profile: String?, pin: String?
        var port = 22, method = AuthMethod.password, key = "", commandFile = ""
        var tunnels: [HostTunnel] = []
        var seen = Set<String>()
        let isSessionFirst = tokens.count > 1 && tokens[0].hasPrefix("@")
        // PuTTY takes the whole line after @ as the name.
        if isSessionFirst, !tokens.dropFirst().contains(where: { $0.hasPrefix("-") }) { tokens = [tokens.joined(separator: " ")] }

        var index = 0
        while index < tokens.count {
            defer { index += 1 }
            let token = tokens[index]
            if token == "-load" || token.hasPrefix("@") {
                if token == "-load" { index += 1 }
                guard profile == nil, index < tokens.count else { throw fail("PROFILE") }
                let name = token == "-load" ? tokens[index] : String(token.dropFirst())
                guard (1...128).contains(name.utf16.count), !name.hasPrefix("-"), name == name.trimmed, !name.hasControlCharacters else { throw fail("PROFILE") }
                profile = name
                continue
            }
            guard token.hasPrefix("-") else {
                if host == nil {
                    host = token
                    continue
                }
                if seen.contains("-P") { throw fail(self.port(token) != nil ? "DUPLICATE_OPTION" : "EXTRA_ARGUMENT", index + 1) }
                guard let number = self.port(token) else { throw fail("INVALID_PORT", index + 1) }
                port = number
                seen.insert("-P")
                continue
            }
            if ["-L", "-R", "-D"].contains(token) {
                index += 1
                guard index < tokens.count, tunnels.count < 16, let rule = tunnel(token, tokens[index]),
                      !tunnels.contains(where: { $0.bindPort == rule.bindPort && ($0.kind == .remote) == (rule.kind == .remote) }) else { throw fail("FORWARD") }
                tunnels.append(rule)
                continue
            }
            guard seen.insert(token).inserted else { throw fail("DUPLICATE_OPTION", index + 1) }
            if ["-ssh", "-t", "-T", "-noagent"].contains(token) { continue }
            if ["-2", "-a", "-x", "-C"].contains(token) {
                // What these ask for is what Sutty does anyway. After @name they could be part of the name.
                if isSessionFirst { throw fail("PROFILE", index + 1) }
                continue
            }
            if token == "-agent" {
                method = .agent
                continue
            }
            guard ["-P", "-l", "-i", "-m", "-hostkey"].contains(token) else {
                throw fail(["-pw", "-pwfile", "--password"].contains(token) ? "PASSWORD_OPTION" : "UNKNOWN_OPTION", index + 1)
            }
            index += 1
            guard index < tokens.count, isValue(tokens[index]) else { throw fail("OPTION_VALUE", index) }
            let value = tokens[index]
            switch token {
            case "-P":
                guard let number = self.port(value) else { throw fail("INVALID_PORT", index + 1) }
                port = number
            case "-l": user = value
            case "-hostkey":
                guard value.count == 50, value.hasPrefix("SHA256:"), Data(base64Encoded: value.dropFirst(7) + "=")?.count == 32 else { throw fail("HOSTKEY", index + 1) }
                pin = value
            case "-m":
                guard let path = localPath(value) else { throw fail("COMMAND_PATH", index + 1) }
                commandFile = path
            default:
                guard let path = localPath(value) else { throw fail("KEY_PATH", index + 1) }
                key = path
                method = .key
            }
        }

        if (seen.contains("-T") && commandFile.isEmpty) || (!commandFile.isEmpty && (seen.contains("-t") || !tunnels.isEmpty)) { throw fail("COMMAND_MODE") }
        if seen.contains("-agent"), seen.contains("-noagent") || !key.isEmpty { throw fail("AUTH_CONFLICT") }
        if let profile {
            guard host == nil, commandFile.isEmpty, tunnels.isEmpty, user.map(isUser) ?? true else { throw fail("PROFILE_CONFLICT") }
            let changes = LaunchRequest.Changes(user: user, port: seen.contains("-P") ? port : nil, keyPath: key.isEmpty ? nil : key,
                                                usesAgent: seen.contains("-agent") ? true : seen.contains("-noagent") ? false : nil, requiredHostKey: pin)
            return .profile(profile, changes == LaunchRequest.Changes() ? nil : changes)
        }
        guard var host else { throw fail("MISSING_HOST") }
        if let at = host.firstIndex(of: "@") {
            guard user == nil else { throw fail("DUPLICATE_USER") }
            user = String(host[..<at])
            host = String(host[host.index(after: at)...])
        }
        guard user.map(isUser) ?? true else { throw fail("INVALID_LOGIN") }
        guard let endpoint = endpoint(host, port) else { throw fail("INVALID_HOST") }
        return .server(.init(endpoint: endpoint, user: user ?? "", method: method, keyPath: key, commandFile: commandFile, requiredHostKey: pin, tunnels: tunnels))
    }

    // MARK: Addresses

    /// Splits user@host:port. The code is for a login that is not a plain user name.
    private func server(_ text: Substring, loginCode: String) throws -> LaunchRequest.Server {
        let parts = text.split(separator: "@", omittingEmptySubsequences: false).map(String.init)
        guard parts.count <= 2, parts.count == 1 || (isUser(parts[0]) && !parts[0].contains("%")) else { throw fail(loginCode) }
        var host = parts[parts.count - 1], number = "22"
        if let colon = host.lastIndex(of: ":"), host.lastIndex(of: "]").map({ colon > $0 }) ?? true {
            number = String(host[host.index(after: colon)...])
            host = String(host[..<colon])
        }
        guard !host.contains(":") || (host.hasPrefix("[") && host.hasSuffix("]")) else { throw fail("INVALID_HOST") }
        guard let port = port(number) else { throw fail("INVALID_PORT") }
        guard let endpoint = endpoint(host, port) else { throw fail("INVALID_HOST") }
        return .init(endpoint: endpoint, user: parts.count == 2 ? parts[0] : "")
    }

    private func sftp() throws -> LaunchRequest.Action {
        guard tokens.count == 1, !tokens[0].hasControlCharacters, !tokens[0].contains(where: { "?#\\".contains($0) }) else { throw fail("SFTP_FORMAT") }
        let parts = tokens[0].dropFirst("sftp://".count).split(separator: "/", maxSplits: 1, omittingEmptySubsequences: false)
        var server = try server(parts[0], loginCode: "SFTP_LOGIN")
        guard let path = (parts.count == 2 ? "/" + parts[1] : "/").removingPercentEncoding, !path.hasControlCharacters,
              !path.split(separator: "/").contains(where: { $0 == "." || $0 == ".." }) else { throw fail("SFTP_PATH") }
        (server.mode, server.path) = (.filesOnly, path)
        return .server(server)
    }

    /// Other programs on a Mac open these. Windows has no such address.
    private func sshAddress() throws -> LaunchRequest.Action {
        guard tokens.count == 1, !tokens[0].hasControlCharacters, !tokens[0].contains(where: { "?#\\".contains($0) }) else { throw fail("SSH_URI") }
        let address = tokens[0].dropFirst("ssh://".count)
        return .server(try server(address.hasSuffix("/") ? address.dropLast() : address, loginCode: "SSH_URI"))
    }

    // MARK: Telnet

    private static let telnetScheme = "telnet://"
    private func isTelnetAddress(_ token: String) -> Bool { token.lowercased().hasPrefix(Self.telnetScheme) }

    /// Only -telnet or a telnet address asks for Telnet. A port never does.
    private var namesTelnet: Bool {
        if tokens[0].hasPrefix("@"), !tokens.dropFirst().contains(where: { $0.hasPrefix("-") }) { return false }
        var index = 0
        while index < tokens.count {
            if ["-load", "-P", "-l", "-i", "-m", "-hostkey", "-L", "-R", "-D"].contains(tokens[index]) { index += 1 }
            else if tokens[index] == "-telnet" || isTelnetAddress(tokens[index]) { return true }
            index += 1
        }
        return false
    }

    private func telnet() throws -> LaunchRequest.Action {
        var host: String?, user: String?, port: Int?
        var hostNumber = 0, isAddress = false, isNamed = false
        var index = 0
        while index < tokens.count {
            defer { index += 1 }
            let token = tokens[index]
            if token == "-load" || token.hasPrefix("@") { throw fail("TELNET_PROFILE", index + 1) }
            guard token.hasPrefix("-") else {
                if host == nil {
                    host = token
                    hostNumber = index + 1
                    guard isTelnetAddress(token) else { continue }
                    isAddress = true
                    guard let (name, number) = telnetAddress(token) else { throw fail("TELNET_URI", index + 1) }
                    host = name
                    guard let number else { continue }
                    guard port == nil else { throw fail("DUPLICATE_OPTION", index + 1) }
                    guard let value = self.port(number) else { throw fail("INVALID_PORT", index + 1) }
                    port = value
                    continue
                }
                if isAddress { throw fail("EXTRA_ARGUMENT", index + 1) }
                if port != nil { throw fail(self.port(token) != nil ? "DUPLICATE_OPTION" : "EXTRA_ARGUMENT", index + 1) }
                guard let value = self.port(token) else { throw fail("INVALID_PORT", index + 1) }
                port = value
                continue
            }
            if token == "-telnet" {
                guard !isNamed else { throw fail("DUPLICATE_OPTION", index + 1) }
                isNamed = true
                continue
            }
            guard token == "-P" || token == "-l" else {
                throw fail(["-pw", "-pwfile", "--password"].contains(token) ? "PASSWORD_OPTION" : "UNKNOWN_OPTION", index + 1)
            }
            guard token == "-P" ? port == nil : user == nil else { throw fail("DUPLICATE_OPTION", index + 1) }
            index += 1
            guard index < tokens.count else { throw fail("OPTION_VALUE", index) }
            if token == "-P" {
                guard let value = self.port(tokens[index]) else { throw fail("INVALID_PORT", index + 1) }
                port = value
            } else {
                guard isValue(tokens[index]) else { throw fail("OPTION_VALUE", index) }
                user = tokens[index]
            }
        }
        guard var host else { throw fail("MISSING_HOST") }
        if !isAddress, let at = host.firstIndex(of: "@") {
            guard user == nil else { throw fail("DUPLICATE_USER", hostNumber) }
            user = String(host[..<at])
            host = String(host[host.index(after: at)...])
        }
        // The user name is checked and then left out: Telnet has no place for it but the login prompt.
        guard user.map(isUser) ?? true else { throw fail("INVALID_LOGIN") }
        guard let endpoint = endpoint(host, port ?? 23) else { throw fail("INVALID_HOST", hostNumber) }
        return .telnet(endpoint)
    }

    /// Host and port of telnet://host[:port][/]. Nil if there is anything else in it.
    private func telnetAddress(_ text: String) -> (host: String, port: String?)? {
        var host = String(text.dropFirst(Self.telnetScheme.count))
        if host.hasSuffix("/") { host.removeLast() }
        guard !host.hasControlCharacters, !host.contains(where: { $0.isWhitespace || "/\\?#@%".contains($0) }) else { return nil }
        let colon = host.lastIndex(of: ":")
        if host.hasPrefix("[") {
            guard let close = host.firstIndex(of: "]") else { return nil }
            let next = host.index(after: close)
            if next == host.endIndex { return (host, nil) }
            guard next == colon else { return nil }
        } else {
            guard let colon else { return (host, nil) }
            guard colon == host.firstIndex(of: ":") else { return nil }
        }
        guard let colon else { return nil }
        return (String(host[..<colon]), String(host[host.index(after: colon)...]))
    }
}
