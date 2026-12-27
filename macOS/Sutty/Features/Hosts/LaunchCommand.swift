import Foundation

/// A one-line command such as `ssh user@server`, checked so that it can start without a shell.
/// A pipe, a redirect or a second command is refused instead of being passed on.
struct LaunchCommand: Equatable {
    enum Kind: String { case direct = "DirectExecutable", ssh = "OpenSsh", multipass = "MultipassConnect" }

    static let maximumLength = 2048
    static let maximumArguments = 32
    static let maximumArgumentLength = 1024

    let kind: Kind
    let program: String
    let arguments: [String]

    /// The command in one form, whatever spaces and quotes the user typed.
    var text: String {
        ([program] + arguments.map { argument in
            guard argument.contains(where: { $0.isWhitespace || $0 == "\"" }) else { return argument }
            return "\"" + argument.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
        }).joined(separator: " ")
    }

    var title: String {
        switch kind {
        case .ssh: "SSH · \(arguments.last ?? "")"
        case .multipass: "Multipass · \(arguments[1])"
        case .direct: program
        }
    }

    init(_ line: String) throws {
        let tokens = try Self.split(line)
        program = try Self.checkedProgram(tokens[0])
        arguments = Array(tokens.dropFirst())
        switch program.lowercased() {
        case "ssh":
            try Self.checkSSH(arguments)
            kind = .ssh
        case "multipass" where arguments.first?.lowercased() == "connect":
            guard arguments.count == 2 else {
                throw InvalidValue("Use Multipass connection shortcuts in the form 'multipass connect <instance>'.")
            }
            let name = arguments[1]
            guard (1...63).contains(name.count), name.first!.isLetter || name.first!.isNumber,
                  name.allSatisfy({ $0.isLetter || $0.isNumber || $0 == "-" }) else {
                throw InvalidValue("The Multipass instance name is invalid.")
            }
            kind = .multipass
        default:
            kind = .direct
        }
        guard !Secrets.appear(in: text) else { throw InvalidValue("The command is invalid or contains sensitive data.") }
    }

    /// The program's full path. An app started from Finder has a short PATH, so the usual folders are added.
    func executable() throws -> URL {
        let path = (ProcessInfo.processInfo.environment["PATH"] ?? "").split(separator: ":").map(String.init)
        let folders = path.filter { $0.hasPrefix("/") } + ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/bin", "/usr/sbin", "/sbin",
                                                           "/Applications/Docker.app/Contents/Resources/bin"]
        for folder in (program == "ssh" ? ["/usr/bin"] : []) + folders {
            let file = URL(fileURLWithPath: folder).appendingPathComponent(program)
            var isFolder: ObjCBool = false
            if FileManager.default.isExecutableFile(atPath: file.path),
               FileManager.default.fileExists(atPath: file.path, isDirectory: &isFolder), !isFolder.boolValue { return file }
        }
        throw InvalidValue("\(program) was not found. Install it or add its folder to PATH.")
    }

    static func displayName(_ name: String, for command: String) throws -> String {
        var result = name.trimmed
        if result.isEmpty { result = command.count > 128 ? command.prefix(127) + "…" : command }
        guard result.count <= 128, !result.hasControlCharacters, !Secrets.appear(in: result) else {
            throw InvalidValue("The launcher name is invalid or contains sensitive data.")
        }
        return result
    }

    static func split(_ line: String) throws -> [String] {
        let input = Array(line.trimmed)
        guard !input.isEmpty, line.count <= maximumLength, !line.hasControlCharacters,
              !line.contains(where: { $0 == "\u{2028}" || $0 == "\u{2029}" }) else {
            throw InvalidValue("A single-line command up to 2048 characters is required.")
        }
        var tokens: [String] = []
        var token: String?
        var isQuoted = false
        func finish() throws {
            guard let text = token else { return }
            guard !text.isEmpty else { throw InvalidValue("Empty command arguments are not supported.") }
            guard text.count <= maximumArgumentLength, !text.contains(where: { "&|;<>`$()".contains($0) }) else {
                throw InvalidValue("Command arguments must be bounded and cannot contain shell syntax.")
            }
            tokens.append(text)
            token = nil
        }
        var index = 0
        while index < input.count {
            let character = input[index]
            let next = index + 1 < input.count ? input[index + 1] : nil
            if character == "\\", next == "\"" || (isQuoted && next == "\\") {
                token = (token ?? "") + String(next!)
                index += 1
            } else if character == "\"" {
                isQuoted.toggle()
                token = token ?? ""
            } else if character.isWhitespace, !isQuoted {
                try finish()
            } else {
                token = (token ?? "") + String(character)
            }
            index += 1
        }
        guard !isQuoted else { throw InvalidValue("The command contains an unmatched quote.") }
        try finish()
        guard tokens.count <= maximumArguments else { throw InvalidValue("Use at most \(maximumArguments) command arguments.") }
        return tokens
    }

    private static func checkedProgram(_ name: String) throws -> String {
        guard name.count <= 255, !name.contains(where: { "\\/:".contains($0) }), name != ".", name != ".." else {
            throw InvalidValue("Use a bare executable name from PATH, not a path or shell alias.")
        }
        guard !["sh", "bash", "zsh", "fish", "ksh", "csh", "tcsh", "dash", "pwsh", "powershell", "cmd"].contains(name.lowercased()) else {
            throw InvalidValue("Command interpreters are not supported. Use a direct command such as ssh, multipass, or docker.")
        }
        return name
    }

    private static func checkSSH(_ arguments: [String]) throws {
        let flags = Set("46AaCfGgKkMNnqsTtVvXxYy"), options = Set("BbcDEeFIiJLlmOopQRSWw")
        var hasServer = false
        var index = 0
        while index < arguments.count {
            let argument = arguments[index]
            index += 1
            guard !hasServer else {
                throw InvalidValue("This launcher opens an interactive SSH connection and does not accept a remote command.")
            }
            guard argument.hasPrefix("-"), argument != "-" else {
                guard argument.count <= 255, !argument.contains(where: \.isWhitespace) else {
                    throw InvalidValue("The SSH host or configuration alias is invalid.")
                }
                hasServer = true
                continue
            }
            guard !argument.hasPrefix("--") else { throw InvalidValue("Long SSH options are not supported in connection shortcuts.") }
            let option = argument.dropFirst().first!
            if flags.contains(option) {
                guard argument.dropFirst().allSatisfy(flags.contains) else {
                    throw InvalidValue("SSH option '\(argument)' is not a supported connection option.")
                }
            } else if options.contains(option) {
                guard argument.count == 2 else { continue }
                guard index < arguments.count, !arguments[index].hasPrefix("-") else { throw InvalidValue("SSH option '-\(option)' needs a value.") }
                index += 1
            } else {
                throw InvalidValue("SSH option '\(argument)' is not a supported connection option.")
            }
        }
        guard hasServer else { throw InvalidValue("An SSH host or OpenSSH configuration alias is required.") }
    }
}

/// Recognizes text that looks like it holds a password, a token or a key, so it is not written to the history.
enum Secrets {
    private static let names: Set<String> = [
        "password", "pass", "passphrase", "pw", "token", "accesstoken", "apitoken", "apikey", "secret", "clientsecret", "credential",
        "credentials", "authorization", "auth", "cookie", "session", "sessiontoken", "privatekey", "keydata", "identityfilecontents", "bearer",
    ]
    private static let pairs: Set<String> = ["user", "proxyuser", "u"]

    static func appear(in text: String) -> Bool {
        let lower = text.lowercased()
        if lower.contains("-----begin") && lower.contains("private key") || lower.contains("bearer ") { return true }
        let tokens = text.split(whereSeparator: { " \t\"',".contains($0) }).map(String.init)
        func key(_ text: some StringProtocol) -> String {
            String(text.drop { $0 == "-" || $0 == "/" }.filter { $0.isLetter || $0.isNumber }).lowercased()
        }
        for (index, token) in tokens.enumerated() {
            if hasUserInfo(token) { return true }
            let parts = token.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
            let name = key(parts[0])
            if names.contains(name) { return true }
            if pairs.contains(name) {
                let value = parts.count > 1 ? String(parts[1]) : index + 1 < tokens.count ? tokens[index + 1] : ""
                if value.contains(":") { return true }
            }
            if token.split(separator: ":").contains(where: { names.contains(key($0)) }) { return true }
        }
        return false
    }

    /// name:password@server, with or without a scheme.
    private static func hasUserInfo(_ token: String) -> Bool {
        var address = Substring(token)
        if let scheme = token.range(of: "://") {
            address = token[scheme.upperBound...].prefix { !"/?#".contains($0) }
        } else if token.contains("/") || token.contains("\\") {
            return false
        }
        guard let at = address.firstIndex(of: "@"), let colon = address.firstIndex(of: ":") else { return false }
        return colon < at && (colon > address.startIndex || token.contains("://"))
    }
}

extension LaunchCommand {
    /// What the tab is called when the user gave no name.
    var name: String { title }

    /// Nil when the program is not on this Mac; then the terminal says so.
    var configuration: ShellConfiguration? {
        guard let path = try? executable().path else { return nil }
        return ShellConfiguration(path: path, arguments: [program] + arguments, inherited: ProcessInfo.processInfo.environment)
    }
}

extension LaunchCommand {
    /// What to change in a line that cannot be opened.
    @MainActor static func advice(_ error: Error) -> String {
        let text = error.localizedDescription
        func says(_ word: String) -> Bool { text.localizedCaseInsensitiveContains(word) }
        if says("not found") {
            return T("명령을 찾지 못했습니다. 설치하거나 PATH에 추가한 뒤 다시 시도하세요.", "The command was not found. Install it or add it to PATH, then try again.")
        }
        if says("quote") { return T("따옴표가 올바르게 닫혔는지 확인하세요.", "Check that every quote is closed.") }
        if says("SSH") {
            return T("SSH 연결 형식을 확인하세요. 예: ssh worker1 또는 ssh -p 2222 worker1",
                     "Check the SSH connection form, for example: ssh worker1 or ssh -p 2222 worker1.")
        }
        if says("Multipass") {
            return T("Multipass는 multipass connect <인스턴스> 형식으로 입력하세요.", "Use Multipass in the form: multipass connect <instance>.")
        }
        return T("한 개의 직접 실행 명령만 사용할 수 있습니다. ssh worker1 또는 multipass connect master처럼 입력하세요.",
                 "Use one direct executable command, such as ssh worker1 or multipass connect master.")
    }
}
