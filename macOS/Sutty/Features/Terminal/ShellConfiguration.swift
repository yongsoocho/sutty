import Foundation

/// Which program to start in a terminal, and with what arguments and environment.
struct ShellConfiguration {
    let path: String
    /// The first one is the name the program sees for itself.
    let arguments: [String]
    let environment: [String: String]

    var name: String { (path as NSString).lastPathComponent }

    /// The shell of the user's account.
    static func current(readsProfile: Bool = true) -> ShellConfiguration {
        let inherited = ProcessInfo.processInfo.environment
        let listed = (try? String(contentsOfFile: "/etc/shells", encoding: .utf8)) ?? ""
        let path = shell(preferred: inherited["SHELL"], listed: listed) {
            FileManager.default.isExecutableFile(atPath: $0)
        }
        return ShellConfiguration(path: path, readsProfile: readsProfile, inherited: inherited)
    }

    static func bash(readsProfile: Bool = true) -> ShellConfiguration {
        ShellConfiguration(path: "/bin/bash", readsProfile: readsProfile, inherited: ProcessInfo.processInfo.environment)
    }

    /// Terminal.app also starts a login shell. An app opened from Finder otherwise has only the
    /// short launchd PATH, because ~/.zprofile and path_helper would not run.
    init(path: String, readsProfile: Bool = true, inherited: [String: String]) {
        let name = (path as NSString).lastPathComponent
        let bare = switch name {
        case "zsh": [name, "-f"]
        case "bash": [name, "--noprofile", "--norc"]
        case "fish": [name, "--no-config"]
        default: [name]
        }
        self.init(path: path, arguments: readsProfile ? ["-" + name] : bare, inherited: inherited)
    }

    init(path: String, arguments: [String], inherited: [String: String]) {
        self.path = path
        self.arguments = arguments
        environment = Self.environment(
            inherited: inherited, shell: path, language: Self.systemLanguage
        ) { FileManager.default.fileExists(atPath: $0) }
    }

    /// SHELL is only a preference. A path that is not a system login shell is never started.
    static func shell(preferred: String?, listed: String, exists: (String) -> Bool) -> String {
        guard let preferred, preferred.hasPrefix("/"),
              listed.split(separator: "\n").contains(where: { $0.trimmingCharacters(in: .whitespaces) == preferred }),
              exists(preferred) else { return "/bin/zsh" }
        return preferred
    }

    static func environment(
        inherited: [String: String], shell: String, language: String, exists: (String) -> Bool
    ) -> [String: String] {
        var result = inherited
        result["TERM"] = "xterm-256color"
        result["COLORTERM"] = "truecolor"
        result["TERM_PROGRAM"] = "Sutty"
        result["SHELL"] = shell
        // These describe the terminal that started this app, if any.
        for name in ["COLUMNS", "LINES", "TERM_PROGRAM_VERSION", "TERM_SESSION_ID"] { result[name] = nil }

        // Finder sets no locale. In the C locale a shell shows Korean text as escapes.
        if ["LC_ALL", "LC_CTYPE", "LANG"].allSatisfy({ (result[$0] ?? "").isEmpty }) {
            result["LANG"] = locale(for: language, exists: exists)
        }
        return result
    }

    /// Read before Sutty sets a language of its own.
    static let systemLanguage = Locale.current.identifier(.icu)

    /// Language and region can differ on a Mac (en_KR), and such a pair often has no locale data.
    static func locale(for language: String, exists: (String) -> Bool) -> String {
        let name = language.prefix { $0 != "@" } + ".UTF-8"
        let isPlain = name.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "_-.".contains($0)) }
        return isPlain && !language.isEmpty && exists("/usr/share/locale/\(name)") ? String(name) : "en_US.UTF-8"
    }
}
