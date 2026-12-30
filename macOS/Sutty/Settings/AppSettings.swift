import Foundation

/// Everything Sutty remembers about how the user likes it. The property names in the file are the
/// ones Sutty for Windows writes, so a settings file can be read on both.
struct AppSettings: Codable, Equatable {
    var theme = "Dark"
    /// "ko" or "en".
    var language = "ko"

    var terminalFontFamily = AppSettings.systemFont
    var terminalFontSize = 13
    var terminalTheme = ThemeCatalog.followApplication
    /// underline, bar or block.
    var terminalCursorStyle = "bar"
    var terminalCursorBlink = true
    var terminalContrastCorrection = true
    var terminalBackspaceSendsControlH = false
    var terminalHomeEndSendsTilde = false
    /// UTF-8, EUC-KR, CP949 or ISO-8859-1. What a new SSH or Telnet tab starts with.
    var terminalEncoding = "UTF-8"
    var splitPaneShortcut = PaneShortcut.defaultSplit
    var splitPaneDownShortcut = PaneShortcut.defaultSplitDown
    var mergePaneShortcut = PaneShortcut.defaultMerge
    var terminalConfirmLongPaste = true
    var terminalLongPasteLines = 10
    var terminalLongPasteCharacters = 1000
    var terminalScrollbackLines = 5000
    var terminalScreenReaderMode = false
    /// Start local shells as login shells, which read the user's profile.
    var loadLocalShellProfile = true
    /// Only the plaintext warning sets this. No launch argument can.
    var telnetPlaintextAcknowledged = false
    var autoCloseDisconnectedTabs = true
    /// Quit when the last tab closes, by hand or by itself.
    var closeApplicationWithLastSession = false

    var enableStructuredTextHighlighting = true
    var enableSeverityHighlighting = true
    var enableCommandSuggestions = true
    var acceptSuggestionWithTab = true

    var defaultSshPort = 22
    var defaultKeepAliveSeconds = 30

    var sftpRetryEnabled = true
    var sftpTransferWorkers = 1
    var sftpRetryCount = 3
    /// SizeOnly or Sha256.
    var sftpVerificationMode = "Sha256"
    /// Ask, Overwrite, Skip, Rename or NewerOnly.
    var sftpConflictPolicy = "Ask"

    /// An application or program. Empty means TextEdit.
    var externalEditorExecutable = ""
    var externalEditorArguments = "{file}"

    var lastAuthMethod = "Password"
    /// Paths only. Passwords and passphrases are never here.
    var recentPrivateKeyPaths: [String] = []
    var recentConnectionTags: [String] = []

    /// "Terminal" or "Repl".
    var terminalMode = "Terminal"
    var historyRetentionDays = 60

    /// Zero until the user gives the window a size. It then opens at 1920 × 1080, or as much of that as the screen has.
    var mainWindowWidth = 0
    var mainWindowHeight = 0
    /// Zero until the user drags the panel. Its width then follows the window: 420 from 1600 on, otherwise 316.
    var rightPanelWidth = 0
    var rightPanelOpen = true
    /// "Files", "Commands" or empty for the first page.
    var rightPanelKind = ""

    /// Hosts shows one line for each host instead of small cards.
    var hostListAsRows = false
    var vllmServer = ""
    var vllmModel = ""

    var restoreWorkspaceOnStartup = true
    var confirmWorkspaceRestore = true

    static let systemFont = "SF Mono"

    /// JSON names: the Swift name with a capital first letter.
    private struct Key: CodingKey {
        var stringValue: String
        var intValue: Int? { nil }
        init(stringValue: String) { self.stringValue = stringValue }
        init?(intValue: Int) { nil }
    }

    static let encoder = makeEncoder()
    static func makeEncoder() -> JSONEncoder {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys, .withoutEscapingSlashes]
        encoder.keyEncodingStrategy = .custom { path in
            let name = path.last!.stringValue
            return Key(stringValue: name.prefix(1).uppercased() + name.dropFirst())
        }
        return encoder
    }

    static let decoder = makeDecoder()
    static func makeDecoder() -> JSONDecoder {
        let decoder = JSONDecoder()
        decoder.keyDecodingStrategy = .custom { path in
            let name = path.last!.stringValue
            return Key(stringValue: name.prefix(1).lowercased() + name.dropFirst())
        }
        return decoder
    }

    /// Reads a file that may be older, newer or edited by hand. A missing or odd value keeps its default.
    static func read(_ data: Data) -> AppSettings? {
        guard let saved = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let defaults = try? encoder.encode(AppSettings()),
              var merged = try? JSONSerialization.jsonObject(with: defaults) as? [String: Any] else { return nil }
        for (name, standard) in merged {
            guard let value = saved[name] else { continue }
            switch (standard, value) {
            case is (String, String), is ([Any], [String]): merged[name] = value
            case let (old as NSNumber, new as NSNumber) where CFGetTypeID(old) == CFGetTypeID(new): merged[name] = value
            default: break
            }
        }
        guard let data = try? JSONSerialization.data(withJSONObject: merged),
              let settings = try? decoder.decode(AppSettings.self, from: data) else { return nil }
        return settings.normalized
    }

    var normalized: AppSettings {
        var s = self
        func text(_ value: String, _ fallback: String, _ limit: Int) -> String {
            let value = value.trimmingCharacters(in: .whitespacesAndNewlines)
            return value.isEmpty ? fallback : String(value.prefix(limit))
        }
        func choice(_ value: String, _ choices: [String]) -> String {
            choices.first { $0.lowercased() == value.lowercased() } ?? choices[0]
        }
        func list(_ values: [String], _ limit: Int, _ length: Int) -> [String] {
            var seen = Set<String>()
            return Array(values.map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }.filter {
                !$0.isEmpty && $0.count <= length && !$0.unicodeScalars.contains(where: CharacterSet.controlCharacters.contains)
                    && seen.insert($0.lowercased()).inserted
            }.prefix(limit))
        }
        s.theme = theme.count > 64 ? "Dark" : ThemeCatalog.currentName(of: text(theme, "Dark", 64))
        s.language = language.lowercased() == "en" ? "en" : "ko"
        s.terminalFontFamily = text(terminalFontFamily, Self.systemFont, 128)
        s.terminalFontSize = terminalFontSize.clamped(8, 32)
        s.terminalTheme = ThemeCatalog.normalizedTerminalID(terminalTheme)
        s.terminalCursorStyle = choice(terminalCursorStyle, ["bar", "block", "underline"])
        s.terminalEncoding = choice(terminalEncoding, TerminalEncoding.allCases.map(\.rawValue))
        s.terminalScrollbackLines = terminalScrollbackLines.clamped(100, 50_000)
        s.terminalLongPasteLines = terminalLongPasteLines.clamped(2, 10_000)
        s.terminalLongPasteCharacters = terminalLongPasteCharacters.clamped(100, 1_000_000)
        s.defaultSshPort = defaultSshPort.clamped(1, 65_535)
        s.defaultKeepAliveSeconds = defaultKeepAliveSeconds.clamped(0, 3600)
        s.sftpRetryCount = sftpRetryCount.clamped(0, 10)
        s.sftpTransferWorkers = sftpTransferWorkers.clamped(1, 4)
        s.externalEditorExecutable = externalEditorExecutable.trimmingCharacters(in: .whitespaces)
        s.externalEditorArguments = text(externalEditorArguments, "{file}", 1024)
        s.sftpVerificationMode = choice(sftpVerificationMode, ["Sha256", "SizeOnly"])
        s.sftpConflictPolicy = choice(sftpConflictPolicy, ["Ask", "Overwrite", "Skip", "Rename", "NewerOnly"])
        s.lastAuthMethod = choice(lastAuthMethod, ["Password", "PublicKey", "Agent", "KeyboardInteractive"])
        s.terminalMode = terminalMode.lowercased() == "repl" ? "Repl" : "Terminal"
        s.historyRetentionDays = historyRetentionDays.clamped(1, 365)
        // Zero means that the user has not chosen a size and the default applies.
        func chosen(_ value: Int, _ low: Int, _ high: Int) -> Int { value <= 0 ? 0 : value.clamped(low, high) }
        s.vllmServer = VLLMServer(vllmServer)?.address ?? ""
        s.vllmModel = AIProvider.vllm.accepts(vllmModel.trimmed) ? vllmModel.trimmed : ""
        s.mainWindowWidth = chosen(mainWindowWidth, 720, 7680)
        s.mainWindowHeight = chosen(mainWindowHeight, 480, 4320)
        s.rightPanelWidth = chosen(rightPanelWidth, 300, 800)
        if !["Files", "Commands"].contains(rightPanelKind) { s.rightPanelKind = "" }
        s.recentPrivateKeyPaths = list(recentPrivateKeyPaths, 12, 2048)
        s.recentConnectionTags = list(recentConnectionTags, 20, 32)

        // Two actions never share one key. A value from Windows or a broken one goes back to the default.
        var used = Set<String>()
        func shortcut(_ value: String, _ fallback: String) -> String {
            if value.isEmpty { return "" }
            let key = PaneShortcut(value)?.description ?? fallback
            return used.insert(key).inserted ? key : ""
        }
        s.splitPaneShortcut = shortcut(splitPaneShortcut, PaneShortcut.defaultSplit)
        s.mergePaneShortcut = shortcut(mergePaneShortcut, PaneShortcut.defaultMerge)
        s.splitPaneDownShortcut = shortcut(splitPaneDownShortcut, PaneShortcut.defaultSplitDown)
        return s
    }
}

extension Comparable {
    func clamped(_ low: Self, _ high: Self) -> Self { min(max(self, low), high) }
}
