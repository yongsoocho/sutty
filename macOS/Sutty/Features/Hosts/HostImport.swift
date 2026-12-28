import Foundation

/// Hosts read from another program's files. Nothing is saved until the user has seen the preview.
struct HostImport {
    var hosts: [HostProfile] = []
    var warnings: [String] = []

    // MARK: OpenSSH

    static func openSSH(file: URL) throws -> HostImport {
        openSSH(try text(of: file), folder: file.deletingLastPathComponent())
    }

    static func openSSH(_ text: String, folder: URL? = nil) -> HostImport {
        let supported: Set<String> = ["hostname", "user", "port", "identityfile", "proxyjump", "proxycommand", "localforward",
                                      "remoteforward", "dynamicforward", "preferredauthentications"]
        var result = HostImport()
        var global = Options()
        var blocks: [(patterns: [String], options: Options)] = []
        var isSkipped = false
        for line in lines(text) {
            let tokens = tokens(line)
            guard let key = tokens.first?.lowercased() else { continue }
            let value = tokens.dropFirst().joined(separator: " ")
            switch key {
            case "host":
                blocks.append((tokens.dropFirst().filter { !$0.isEmpty }, Options()))
                isSkipped = false
            case "match":
                result.warnings.append("Conditional Match block was not imported: \(value)")
                isSkipped = true
            case "include":
                result.warnings.append("Include was not expanded: \(value)")
            default:
                if !supported.contains(key) {
                    result.warnings.append("미지원 OpenSSH 옵션 / Unsupported OpenSSH option: \(tokens[0])")
                }
                if isSkipped { continue }
                if blocks.isEmpty { global.add(key, value) } else { blocks[blocks.count - 1].options.add(key, value) }
            }
        }
        var seen = Set<String>()
        let names = blocks.flatMap(\.patterns).filter { !$0.hasPrefix("!") && seen.insert($0.lowercased()).inserted }
        func isPattern(_ name: String) -> Bool { name.contains { "*?[".contains($0) } }
        for pattern in names where isPattern(pattern) {
            result.warnings.append("Wildcard Host was applied as a default but not imported as a profile: \(pattern)")
        }
        func options(for name: String) -> Options {
            var options = global
            for block in blocks where matches(name, block.patterns) { options.add(block.options) }
            return options
        }
        for name in names where !isPattern(name) {
            result.hosts.append(openSSHHost(name, options(for:), folder, &result.warnings))
        }
        return result
    }

    private static func openSSHHost(_ name: String, _ find: (String) -> Options, _ folder: URL?, _ warnings: inout [String]) -> HostProfile {
        /// `ssh` takes the name itself and the user of this Mac for what is not written.
        func server(_ name: String, _ options: Options) -> String { (options.first("hostname") ?? name).replacingOccurrences(of: "%h", with: name) }
        func user(_ options: Options) -> String { options.first("user") ?? NSUserName() }
        let options = find(name)
        var host = HostProfile()
        host.displayName = name
        host.host = server(name, options)
        host.username = user(options)
        host.port = port(options.first("port"), 22)
        host.groupName = "OpenSSH import"
        host.tags = ["imported"]
        host.privateKeyPath = path(options.first("identityfile") ?? "", in: folder)
        if let jump = options.first("proxyjump"), !jump.isEmpty, jump.lowercased() != "none" {
            let hops = jump.split(separator: ",").map { String($0).trimmed }
            host.route = HostRoute(.jump)
            host.route.authMethod = AuthMethod.agent.rawValue
            if let hop = jumpAddress(hops.first ?? "") {
                // The bastion can be a Host of the same file.
                let own = find(hop.host), key = path(own.first("identityfile") ?? "", in: folder)
                (host.route.username, host.route.host) = (hop.user.isEmpty ? user(own) : hop.user, server(hop.host, own))
                host.route.port = hop.port == 22 ? port(own.first("port"), 22) : hop.port
                if !key.isEmpty { (host.route.authMethod, host.route.privateKeyPath) = (AuthMethod.key.rawValue, key) }
            }
            if hops.count > 1 {
                host.route.state = .unsupported
                host.route.disableDirect = true
                warnings.append("Host \(name): multiple ProxyJump hops require manual configuration; import is blocked.")
            }
        } else if let command = options.first("proxycommand"), !command.isEmpty, command.lowercased() != "none" {
            host.route = HostRoute(.command)
            host.route.command = command
        }
        for (key, kind, title) in [("localforward", HostTunnel.Kind.local, "LocalForward"), ("remoteforward", .remote, "RemoteForward"),
                                   ("dynamicforward", .dynamic, "DynamicForward")] {
            var seen = Set<String>()
            for value in options.all(key) where seen.insert(value).inserted {
                if let tunnel = tunnel(kind, value) { host.tunnels.append(tunnel) } else {
                    warnings.append("Host \(name): \(title) was not understood: \(value)")
                }
            }
        }
        let methods = (options.first("preferredauthentications") ?? "").lowercased().split(separator: ",").map { String($0).trimmed }
        host.authMethod = !host.privateKeyPath.isEmpty ? .key : methods.contains("keyboard-interactive") ? .interactive
            : methods.contains("password") ? .password : .agent
        return host
    }

    // MARK: PuTTY

    /// PuTTY on a Mac keeps one file per session in ~/.putty/sessions.
    static func putty(folder: URL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".putty/sessions")) -> HostImport {
        var result = HostImport()
        let files = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        if files.isEmpty { result.warnings.append("No saved PuTTY sessions were found in ~/.putty/sessions.") }
        for file in files.sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) {
            let name = file.lastPathComponent.removingPercentEncoding ?? file.lastPathComponent
            guard let text = try? text(of: file) else {
                result.warnings.append("Saved session \(name) was skipped.")
                continue
            }
            var values: [String: String] = [:]
            for line in text.split(whereSeparator: \.isNewline) {
                guard let separator = line.firstIndex(of: "=") else { continue }
                values[String(line[..<separator])] = String(line[line.index(after: separator)...])
            }
            if let host = puttySession(name, values, &result.warnings) { result.hosts.append(host) }
        }
        return result
    }

    static func puttySession(_ name: String, _ values: [String: String], _ warnings: inout [String]) -> HostProfile? {
        func text(_ key: String) -> String { (values[key] ?? "").trimmed }
        guard !text("HostName").isEmpty else { return nil }
        var host = HostProfile()
        host.displayName = name.trimmed.isEmpty ? text("HostName") : name
        host.host = text("HostName")
        host.port = port(values["PortNumber"], 22)
        host.username = text("UserName")
        host.privateKeyPath = text("PublicKeyFile")
        host.authMethod = host.privateKeyPath.isEmpty ? .password : .key
        host.groupName = "Imported"
        host.tags = ["imported"]
        let method = Int(text("ProxyMethod")) ?? 0
        let kinds: [Int: HostRoute.Kind] = [0: .direct, 1: .socks4, 2: .socks5, 3: .http, 5: .command]
        if let kind = kinds[method] {
            host.route = HostRoute(kind)
            if kind == .command { host.route.command = text("ProxyTelnetCommand") }
            if kind.usesServer {
                host.route.host = text("ProxyHost")
                host.route.port = port(values["ProxyPort"], kind == .http ? 8080 : 1080)
                host.route.username = text("ProxyUsername")
                host.route.proxyDns = text("ProxyDNS") != "1"
            }
        } else {
            host.route = .invalid(.unsupported)
            warnings.append("\(name): unsupported proxy method \(method); import is blocked to prevent direct fallback.")
        }
        for line in text("PortForwardings").split(separator: ",").map(String.init) {
            guard let separator = line.firstIndex(of: "="), line.distance(from: line.startIndex, to: separator) > 1 else { continue }
            // An address family may come first: 4L8080 or L8080.
            let bind = String(line[..<separator].drop { $0 == "4" || $0 == "6" })
            let kind: HostTunnel.Kind = switch bind.first?.uppercased() { case "R": .remote; case "D": .dynamic; default: .local }
            let address = String(bind.dropFirst())
            let destination = String(line[line.index(after: separator)...])
            if let tunnel = tunnel(kind, kind == .dynamic ? address : "\(address) \(destination)") { host.tunnels.append(tunnel) } else {
                warnings.append("Forwarding was not understood: \(line)")
            }
        }
        return host
    }

    // MARK: SecureCRT

    static func secureCRT(folder: URL) throws -> HostImport {
        var result = HostImport()
        guard let files = FileManager.default.enumerator(at: folder, includingPropertiesForKeys: nil) else {
            throw CocoaError(.fileReadNoPermission)
        }
        let root = folder.standardizedFileURL.path
        for case let file as URL in files where file.pathExtension.lowercased() == "ini" {
            guard let text = try? text(of: file) else {
                result.warnings.append("\(file.lastPathComponent) was skipped.")
                continue
            }
            let group = String(file.deletingLastPathComponent().standardizedFileURL.path.dropFirst(root.count))
                .trimmingCharacters(in: CharacterSet(charactersIn: "/"))
            if let host = secureCRTSession(file.deletingPathExtension().lastPathComponent, text, group: group, &result.warnings) {
                result.hosts.append(host)
            }
        }
        return result
    }

    static func secureCRTSession(_ name: String, _ text: String, group: String = "Imported", _ warnings: inout [String]) -> HostProfile? {
        var values: [String: String] = [:]
        for line in text.split(whereSeparator: \.isNewline) {
            let parts = line.split(separator: "\"", maxSplits: 2, omittingEmptySubsequences: false)
            guard parts.count == 3, let separator = parts[2].firstIndex(of: "=") else { continue }
            values[parts[1].lowercased()] = String(parts[2][parts[2].index(after: separator)...]).trimmed
        }
        func first(_ keys: String...) -> String { keys.lazy.compactMap { values[$0.lowercased()] }.first ?? "" }
        guard !first("Hostname", "Host Name").isEmpty else { return nil }
        var host = HostProfile()
        host.displayName = name
        host.host = first("Hostname", "Host Name")
        host.username = first("Username", "User Name")
        host.privateKeyPath = first("Identity Filename V2", "Identity Filename")
        host.authMethod = host.privateKeyPath.isEmpty ? .password : .key
        host.groupName = group
        host.tags = ["imported"]
        // SecureCRT writes numbers as eight hexadecimal digits.
        let number = first("[SSH2] Port", "Port")
        let value = number.isEmpty ? 22 : (number.count == 8 ? Int(number, radix: 16) : nil) ?? Int(number) ?? Int(number, radix: 16) ?? 0
        host.port = (1...65_535).contains(value) ? value : 0
        if values.keys.contains(where: { $0.contains("port forward") }) {
            warnings.append("\(name): encoded forwarding table requires manual review.")
        }
        let firewall = first("Firewall Name", "Firewall Session")
        if !firewall.isEmpty, firewall.lowercased() != "none" {
            host.route = .invalid(.unsupported)
            warnings.append("\(name): INI firewall/jump settings require manual configuration; direct fallback is blocked.")
        }
        return host
    }

    // MARK: SFTP site manager

    static func siteManager(file: URL) throws -> HostImport { try siteManager(Data(text(of: file).utf8)) }

    static func siteManager(_ data: Data) throws -> HostImport {
        // Entities could read other files or grow without end.
        guard data.count <= 4 * 1024 * 1024, !String(decoding: data, as: UTF8.self).uppercased().contains("<!DOCTYPE") else {
            throw InvalidValue("The XML file is too large or contains a document type.")
        }
        let document = try XMLDocument(data: data, options: [.nodeLoadExternalEntitiesNever])
        var result = HostImport()
        func name(_ element: XMLElement) -> String { element.localName?.lowercased() ?? "" }
        func elements(_ parent: XMLNode) -> [XMLElement] { (parent.children ?? []).compactMap { $0 as? XMLElement } }
        func value(_ element: XMLElement, _ key: String) -> String {
            elements(element).first { name($0) == key }?.stringValue?.trimmed ?? ""
        }
        func read(_ container: XMLElement, group: String) {
            for element in elements(container) {
                if name(element) == "folder" {
                    // The folder's name is either in <Name> or its first text.
                    let name = value(element, "name")
                    let title = name.isEmpty ? element.children?.first { $0.kind == .text }?.stringValue?.trimmed ?? "" : name
                    read(element, group: title.isEmpty ? group : "\(group) / \(title)")
                } else if name(element) == "server" {
                    let address = value(element, "host"), title = value(element, "name"), service = value(element, "protocol")
                    guard !address.isEmpty else {
                        result.warnings.append("An SFTP Site Manager entry without a host was skipped.")
                        continue
                    }
                    guard service == "1" || service.lowercased().contains("sftp") || service.lowercased().contains("ssh") else {
                        result.warnings.append("\(title.isEmpty ? address : title): non-SFTP protocol '\(service)' was skipped.")
                        continue
                    }
                    var host = HostProfile()
                    host.displayName = title.isEmpty ? address : title
                    host.host = address
                    host.port = port(value(element, "port"), 22)
                    host.username = value(element, "user")
                    host.privateKeyPath = value(element, "keyfile")
                    host.authMethod = host.privateKeyPath.isEmpty ? .password : .key
                    host.groupName = String(group.prefix(64))
                    host.tags = ["imported", "site-manager"]
                    result.hosts.append(host)
                }
            }
        }
        var servers: [XMLElement] = []
        func search(_ node: XMLNode) {
            for element in elements(node) { if name(element) == "servers" { servers.append(element) } else { search(element) } }
        }
        search(document)
        if servers.isEmpty { result.warnings.append("No SFTP Site Manager Servers element was found in the selected XML file.") }
        for element in servers { read(element, group: "SFTP Site Manager import") }
        return result
    }

    // MARK: Text

    private struct Options {
        private var values: [String: [String]] = [:]
        mutating func add(_ key: String, _ value: String) { values[key, default: []].append(value) }
        mutating func add(_ other: Options) { for (key, more) in other.values { values[key, default: []] += more } }
        func first(_ key: String) -> String? { values[key]?.first }
        func all(_ key: String) -> [String] { values[key] ?? [] }
    }

    private static func text(of file: URL) throws -> String {
        let size = try file.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0
        guard size <= 4 * 1024 * 1024 else { throw InvalidValue("The file exceeds 4 MiB.") }
        let data = try Data(contentsOf: file)
        return String(data: data, encoding: .utf8) ?? String(decoding: data, as: UTF8.self)
    }

    private static func port(_ text: String?, _ standard: Int) -> Int {
        guard let text = text?.trimmed, !text.isEmpty else { return standard }
        return Int(text).flatMap { (1...65_535).contains($0) ? $0 : nil } ?? 0
    }

    /// Lines without comments. A backslash at the end joins the next line.
    private static func lines(_ text: String) -> [String] {
        var result: [String] = []
        var pending = ""
        for raw in text.split(omittingEmptySubsequences: false, whereSeparator: \.isNewline) {
            var line = "", quote: Character?, isEscaped = false
            scan: for character in raw {
                if isEscaped { isEscaped = false } else if character == "\\" { isEscaped = true } else if let open = quote {
                    if character == open { quote = nil }
                } else if character == "\"" || character == "'" { quote = character } else if character == "#" { break scan }
                line.append(character)
            }
            line = line.trimmed
            if line.hasSuffix("\\") { pending += line.dropLast() + " "; continue }
            pending += line
            if !pending.trimmed.isEmpty { result.append(pending.trimmed) }
            pending = ""
        }
        if !pending.trimmed.isEmpty { result.append(pending.trimmed) }
        return result
    }

    /// Words of an ssh_config line. "Key=Value" is the same as "Key Value".
    private static func tokens(_ line: String) -> [String] {
        var result: [String] = [], token = "", quote: Character?, isEscaped = false
        let characters = Array(line)
        for (index, character) in characters.enumerated() {
            if isEscaped { token.append(character); isEscaped = false; continue }
            if character == "\\", quote != "'" {
                let next = index + 1 < characters.count ? characters[index + 1] : " "
                if "\\\"'#".contains(next) || next.isWhitespace, index + 1 < characters.count { isEscaped = true } else { token.append(character) }
            } else if let open = quote {
                if character == open { quote = nil } else { token.append(character) }
            } else if character == "\"" || character == "'" {
                quote = character
            } else if character.isWhitespace || (character == "=" && result.isEmpty) || (character == "=" && result.count == 1 && token.isEmpty) {
                if !token.isEmpty { result.append(token); token = "" }
            } else {
                token.append(character)
            }
        }
        if !token.isEmpty { result.append(token) }
        return result
    }

    private static func path(_ text: String, in folder: URL?) -> String {
        if text.isEmpty { return "" }
        if text == "~" || text.hasPrefix("~/") { return (text as NSString).expandingTildeInPath }
        guard !text.hasPrefix("/"), let folder else { return text }
        return folder.appendingPathComponent(text).standardizedFileURL.path
    }

    private static func matches(_ name: String, _ patterns: [String]) -> Bool {
        var isMatch = false
        for pattern in patterns {
            let isNegated = pattern.hasPrefix("!")
            guard fnmatch(String(isNegated ? pattern.dropFirst() : pattern[...]).lowercased(), name.lowercased(), 0) == 0 else { continue }
            if isNegated { return false }
            isMatch = true
        }
        return isMatch
    }

    static func tunnel(_ kind: HostTunnel.Kind, _ text: String) -> HostTunnel? {
        let tokens = tokens(text)
        guard let first = tokens.first, let bind = Int(first).map({ ("127.0.0.1", $0) }) ?? address(first), (1...65_535).contains(bind.1) else {
            return nil
        }
        if kind == .dynamic { return HostTunnel(.dynamic, bindHost: bind.0, bindPort: bind.1) }
        guard tokens.count > 1, let destination = address(tokens[1]) else { return nil }
        return HostTunnel(kind, bindHost: bind.0, bindPort: bind.1, destinationHost: destination.0, destinationPort: destination.1)
    }

    /// host:port or [address]:port.
    private static func address(_ text: String) -> (String, Int)? {
        guard let colon = text.lastIndex(of: ":"), let port = Int(text[text.index(after: colon)...]), (1...65_535).contains(port) else { return nil }
        var host = String(text[..<colon])
        if host.hasPrefix("["), host.hasSuffix("]") { host = String(host.dropFirst().dropLast()) }
        return host.isEmpty ? nil : (host, port)
    }

    private static func jumpAddress(_ text: String) -> (user: String, host: String, port: Int)? {
        var address = text, user = ""
        if let at = text.lastIndex(of: "@") { (user, address) = (String(text[..<at]), String(text[text.index(after: at)...])) }
        if let (host, port) = self.address(address) { return (user, host, port) }
        if address.hasPrefix("["), address.hasSuffix("]") { address = String(address.dropFirst().dropLast()) }
        return address.isEmpty ? nil : (user, address, 22)
    }
}
