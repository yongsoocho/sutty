import Foundation

/// A saved session of PuTTY on this Mac, for `-load`. A setting that Sutty would have to ignore stops
/// it, because the connection could then be less safe than the user expects.
struct PuttySession {
    struct Unsupported: Error {}

    var profile: HostProfile
    /// PuTTY offers the agent's keys first unless that is turned off.
    var triesAgentFirst: Bool

    static let folder = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".putty/sessions")

    /// Nil if there is no session with that name.
    static func find(_ name: String, _ changes: LaunchRequest.Changes?, folder: URL = folder) throws -> PuttySession? {
        let files = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        let matches = files.filter { $0.lastPathComponent.removingPercentEncoding?.compare(name, options: .caseInsensitive) == .orderedSame }
        guard matches.count < 2 else { throw Unsupported() }
        guard let file = matches.first else { return nil }
        guard let handle = FileHandle(forReadingAtPath: file.path), let data = try? handle.read(upToCount: 1_048_577), data.count <= 1_048_576,
              let text = String(data: data, encoding: .utf8) else { throw Unsupported() }
        var values: [String: String] = [:]
        for line in text.split(whereSeparator: \.isNewline) {
            guard let separator = line.firstIndex(of: "=") else { continue }
            values[String(line[..<separator])] = String(line[line.index(after: separator)...])
        }
        return try read(name, values, changes)
    }

    static func read(_ name: String, _ values: [String: String], _ changes: LaunchRequest.Changes? = nil) throws -> PuttySession {
        func text(_ key: String) throws -> String {
            let text = values[key] ?? ""
            guard text.count <= 4_096, !text.hasControlCharacters else { throw Unsupported() }
            return text
        }
        func number(_ key: String, _ missing: Int = 0) throws -> Int {
            guard let text = values[key] else { return missing }
            guard let number = Int(text) else { throw Unsupported() }
            return number
        }
        func port(_ text: String) throws -> Int {
            guard !text.isEmpty, text.allSatisfy({ $0.isASCII && $0.isNumber }), let port = Int(text), (1...65_535).contains(port) else { throw Unsupported() }
            return port
        }
        func host(_ text: String) throws -> String {
            guard !text.contains(where: { $0.isWhitespace || "%/@".contains($0) }), let endpoint = Endpoint(host: text, port: 22) else { throw Unsupported() }
            return endpoint.host
        }

        guard try text("Protocol").lowercased() == "ssh" else { throw Unsupported() }
        for key in ["NoPTY", "SshNoShell", "AgentFwd", "X11Forward", "LocalPortAcceptAll", "RemotePortAcceptAll"] where try number(key) != 0 { throw Unsupported() }
        for key in ["AuthPlugin", "DetachedCertificate", "RemoteCommand", "SSHManualHostKeys", "LogHost"] where try !text(key).isEmpty { throw Unsupported() }

        var profile = HostProfile()
        profile.displayName = name
        profile.username = try text("UserName")
        guard profile.username.count <= 128, !profile.username.contains(where: { $0.isWhitespace || ":@/".contains($0) }),
              try !profile.username.isEmpty || number("UserNameFromEnvironment") == 0 else { throw Unsupported() }
        profile.privateKeyPath = try text("PublicKeyFile")
        guard profile.privateKeyPath.isEmpty || (profile.privateKeyPath.hasPrefix("/") && !profile.privateKeyPath.hasPrefix("//")) else { throw Unsupported() }
        let agent = try number("TryAgent", 1)
        guard agent == 0 || agent == 1 else { throw Unsupported() }
        profile.host = try host(text("HostName"))
        profile.port = try port(text("PortNumber"))
        profile.username = changes?.user ?? profile.username
        profile.port = changes?.port ?? profile.port
        profile.privateKeyPath = changes?.usesAgent == true ? "" : changes?.keyPath ?? profile.privateKeyPath
        profile.authMethod = !profile.privateKeyPath.isEmpty ? .key : changes?.usesAgent == true ? .agent : .password

        let method = try number("ProxyMethod", -1)
        if method != 0 {
            let kinds: [Int: HostRoute.Kind] = [1: .socks4, 2: .socks5, 3: .http]
            let names = try number("ProxyDNS", 1), usesLocal = try number("ProxyLocalhost")
            guard let kind = kinds[method], try text("ProxyUsername").isEmpty, try text("ProxyExcludeList").isEmpty,
                  names == 1 || names == 2, usesLocal == 0 || usesLocal == 1 else { throw Unsupported() }
            let isLocal = profile.host == "localhost" || profile.host.hasPrefix("127.") || profile.host == "::1"
            guard usesLocal == 1 || !isLocal else { throw Unsupported() }
            // SOCKS 4 takes an IPv4 address only.
            guard method != 1 || (names == 1 && profile.host.allSatisfy { $0.isNumber || $0 == "." }) else { throw Unsupported() }
            var route = HostRoute(kind)
            (route.host, route.port, route.proxyDns, route.disableDirect) = (try host(text("ProxyHost")), try port(text("ProxyPort")), method != 1, true)
            profile.route = route
        }

        for rule in try text("PortForwardings").split(separator: ",", omittingEmptySubsequences: true) {
            guard profile.tunnels.count < 16, let separator = rule.firstIndex(of: "="), let letter = rule.first,
                  let kind = ["L": HostTunnel.Kind.local, "R": .remote, "D": .dynamic][String(letter)] else { throw Unsupported() }
            var bind = String(rule[rule.index(after: rule.startIndex)..<separator])
            if bind.hasPrefix("127.0.0.1:") { bind.removeFirst("127.0.0.1:".count) }
            let bindPort = try port(bind), target = String(rule[rule.index(after: separator)...])
            guard !profile.tunnels.contains(where: { $0.bindPort == bindPort && ($0.kind == .remote) == (kind == .remote) }) else { throw Unsupported() }
            if kind == .dynamic {
                guard target.isEmpty else { throw Unsupported() }
                profile.tunnels.append(HostTunnel(.dynamic, bindPort: bindPort))
            } else {
                guard let colon = target.lastIndex(of: ":") else { throw Unsupported() }
                profile.tunnels.append(HostTunnel(kind, bindPort: bindPort, destinationHost: try host(String(target[..<colon])),
                                                  destinationPort: try port(String(target[target.index(after: colon)...]))))
            }
        }
        return PuttySession(profile: profile, triesAgentFirst: profile.privateKeyPath.isEmpty && changes?.usesAgent == nil && agent == 1)
    }
}
