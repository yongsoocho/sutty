import SwiftUI

/// What a program put into the window title, read as a shell prompt would write it.
struct TerminalTitle: Equatable {
    var text = ""
    /// The folder the shell is in, or empty.
    var directory = ""
    /// The machine's own name. Only a full "user@host: directory" names one.
    var host = ""

    init() {}

    init(_ title: String) {
        let hidden: Set<Unicode.GeneralCategory> = [.control, .format, .lineSeparator, .paragraphSeparator, .surrogate]
        let clean = String(String.UnicodeScalarView(title.unicodeScalars.filter { !hidden.contains($0.properties.generalCategory) })).trimmed
        text = String(clean.prefix(256))
        let prefix = clean.firstMatch(of: #/^[A-Za-z0-9_.\-]+@([A-Za-z0-9_.\-]+|\[[0-9A-Fa-f:]+\]):\s*/#)
        let candidate = prefix.map { String(clean[$0.range.upperBound...]) } ?? clean
        guard candidate == "~" || candidate.hasPrefix("~/") || (candidate.hasPrefix("/") && !candidate.hasPrefix("//")) else { return }
        directory = candidate.count > 4096 ? "…" + candidate.suffix(4095) : candidate
        if let prefix { host = Self.name(String(prefix.1)) }
    }

    /// An address or "localhost" tells nothing the tab does not show already.
    private static func name(_ host: String) -> String {
        let isPlain = host.count <= 253 && host.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "._-".contains($0)) }
        let lower = host.lowercased()
        return isPlain && ProxyHandshake.address(host) == nil && lower != "localhost" && !lower.hasPrefix("localhost.") ? host : ""
    }

    /// The name of a tab and its tooltip. The address stays visible when the name does not have it.
    static func tab(endpoint: String, name: String, remoteHost: String = "") -> (label: String, tooltip: String) {
        var label = name.trimmed.isEmpty ? remoteHost.trimmed : name.trimmed
        let port = endpoint.lastIndex(of: ":")
        let address = (port.map { String(endpoint[..<$0]) } ?? endpoint).trimmingCharacters(in: CharacterSet(charactersIn: "[]"))
        if label.isEmpty || label.lowercased() == address.lowercased() || label.lowercased() == endpoint.lowercased() { return (endpoint, endpoint) }
        if !contains(label, address) { label += " (\(address))" }
        return (label, "\(label) · \(endpoint)")
    }

    private static func contains(_ label: String, _ address: String) -> Bool {
        guard !address.isEmpty else { return true }
        func joins(_ character: Character) -> Bool { character.isLetter || character.isNumber || character == "." || character == "-" }
        var start = label.startIndex
        while let range = label.range(of: address, options: .caseInsensitive, range: start..<label.endIndex) {
            let before = range.lowerBound == label.startIndex || !joins(label[label.index(before: range.lowerBound)])
            let after = range.upperBound == label.endIndex || !joins(label[range.upperBound])
            if before, after { return true }
            start = label.index(after: range.lowerBound)
        }
        return false
    }
}

enum RemoteDirectory {
    /// Something `cd` can take as it is, and nothing that would run as a second command.
    static func isValid(_ path: String) -> Bool {
        path.hasPrefix("/") && path.count <= 32_768 && !path.hasControlCharacters && !path.contains("\u{2028}") && !path.contains("\u{2029}")
    }

    static func command(_ path: String) -> String? { isValid(path) ? "cd " + Shell.quote(path) : nil }
}

/// Marks JSON and YAML, warnings, errors and dangerous commands in command output.
enum TextClassifier {
    enum Kind: Int, CaseIterable { case comment, string, number, keyword, property, warning, critical }

    static let limit = 256 * 1024

    private static func regex(_ pattern: String, _ options: NSRegularExpression.Options = []) -> NSRegularExpression {
        // The patterns are fixed, so they always compile.
        try! NSRegularExpression(pattern: pattern, options: options)
    }

    private static let jsonProperty = regex(#""(?:\\.|[^"\\])*"(?=\s*:)"#)
    private static let quoted = regex(#""(?:\\.|[^"\\])*"|'(?:''|[^'])*'"#)
    private static let number = regex(#"(?<![\w.])-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?(?![\w.])"#)
    private static let keyword = regex(#"\b(?:true|false|null|yes|no|on|off)\b"#, .caseInsensitive)
    private static let yamlProperty = regex(#"^\s*(?:-\s*)?([A-Za-z_][\w.-]*)(?=\s*:)"#, .anchorsMatchLines)
    private static let yamlComment = regex("#.*$", .anchorsMatchLines)
    private static let critical = regex(
        #"\b(?:critical|fatal|panic|error|err|failed|failure|exception|denied|corrupt(?:ed|ion)?)\b"#, .caseInsensitive)
    private static let warning = regex(
        #"\b(?:warning|warn|caution|deprecated|timeout|timed\s+out|retry|unstable|degraded)\b"#, .caseInsensitive)
    private static let dangerous = regex(
        #"(?:^|[;&|]\s*)(?:sudo\s+)?(?:rm\s+-[^\r\n\s]*[rf][^\r\n\s]*\s+|mkfs(?:\.\w+)?\s+|dd\s+[^\r\n]*\bof=|shutdown\b|reboot\b|poweroff\b|halt\b|format(?:-volume)?\b|remove-item\b[^\r\n]*(?:-recurse|-force)|clear-disk\b|stop-computer\b|restart-computer\b|drop\s+(?:database|schema|table)\b|truncate\s+table\b)"#,
        [.caseInsensitive, .anchorsMatchLines])

    /// Sorted so that the later ones win where two overlap.
    static func classify(_ text: String, syntax: Bool = true, severity: Bool = true) -> [(range: NSRange, kind: Kind)] {
        let scanned = text.utf16.count <= limit ? text : String(text.prefix(limit / 2))
        guard !scanned.isEmpty else { return [] }
        let whole = NSRange(location: 0, length: scanned.utf16.count)
        var spans: [(range: NSRange, kind: Kind)] = []
        func add(_ regex: NSRegularExpression, _ kind: Kind, group: Int = 0) {
            for match in regex.matches(in: scanned, range: whole) where match.range(at: group).length > 0 {
                spans.append((match.range(at: group), kind))
            }
        }
        if syntax {
            let isJSON = looksLikeJSON(scanned)
            let properties = isJSON ? 0 : yamlProperty.numberOfMatches(in: scanned, range: whole)
            let isYAML = properties > 1 || (properties == 1 && scanned.contains("\n"))
            if isJSON || isYAML {
                if isYAML { add(yamlComment, .comment) }
                add(quoted, .string)
                add(number, .number)
                add(keyword, .keyword)
                if isJSON { add(jsonProperty, .property) } else { add(yamlProperty, .property, group: 1) }
            }
        }
        if severity {
            add(warning, .warning)
            add(critical, .critical)
            add(dangerous, .critical)
        }
        return spans.sorted { ($0.kind.rawValue, $0.range.location) < ($1.kind.rawValue, $1.range.location) }
    }

    private static func looksLikeJSON(_ text: String) -> Bool {
        let text = text.trimmed
        guard text.count > 1, text.first == "{" || text.first == "[" else { return false }
        return (try? JSONSerialization.jsonObject(with: Data(text.utf8))) != nil
            || jsonProperty.firstMatch(in: text, range: NSRange(location: 0, length: text.utf16.count)) != nil
    }
}

/// Text with the marks of `TextClassifier`, as the settings ask for them.
struct HighlightedText: View {
    let text: String
    @ObservedObject private var store = SettingsStore.shared
    @Environment(\.palette) private var palette

    var body: some View { Text(marked).textSelection(.enabled) }

    private var marked: AttributedString {
        var result = AttributedString(text)
        for span in TextClassifier.classify(text, syntax: store.current.enableStructuredTextHighlighting,
                                            severity: store.current.enableSeverityHighlighting) {
            guard let range = Range(span.range, in: text), let marked = Range(range, in: result) else { continue }
            let role: Palette.Role = switch span.kind {
            case .property: .accentBlue
            case .string: .accentTeal
            case .number: .accentViolet
            case .keyword, .warning: .statusAmber
            case .comment: .textFaint
            case .critical: .statusRed
            }
            result[marked].foregroundColor = palette[role]
            if span.kind == .warning { result[marked].backgroundColor = palette[.statusAmber].opacity(0.15) }
            if span.kind == .critical { result[marked].backgroundColor = palette[.statusRed].opacity(0.19) }
        }
        return result
    }
}

/// Keeps the plain text of a terminal's output while the user records it. Only in memory.
final class TranscriptRecorder {
    static let limit = 1_048_576

    private(set) var isRecording = false
    private(set) var text = ""
    private var units = 0
    private var line: [Character] = []
    private var column = 0
    private var state = State.plain
    private var pending: [UInt8] = []
    var onFull: () -> Void = {}

    private enum State { case plain, escape, control, string, stringEscape, charset }

    var hasText: Bool { !text.isEmpty || !line.isEmpty }

    func start() {
        clear()
        isRecording = true
    }

    func stop() {
        endLine(isBroken: false)
        isRecording = false
    }

    func clear() {
        (isRecording, text, units, line, column, state, pending) = (false, "", 0, [], 0, .plain, [])
    }

    func add(_ bytes: ArraySlice<UInt8>) {
        guard isRecording else { return }
        pending += bytes
        // The end of a character can be in the next piece.
        var end = pending.count
        for back in 1...3 where back <= pending.count {
            let byte = pending[pending.count - back]
            if byte & 0xC0 == 0x80 { continue }
            let length = byte >= 0xF0 ? 4 : byte >= 0xE0 ? 3 : byte >= 0xC0 ? 2 : 1
            if length > back { end = pending.count - back }
            break
        }
        let decoded = String(decoding: pending[..<end], as: UTF8.self)
        pending.removeFirst(end)
        for scalar in decoded.unicodeScalars where isRecording { take(scalar) }
    }

    private func take(_ scalar: Unicode.Scalar) {
        switch state {
        case .plain:
            switch scalar.value {
            case 0x1B: state = .escape
            case 0x0A: endLine(isBroken: true)
            case 0x0D: column = 0
            case 0x08: column = max(0, column - 1)
            case 0x09: "    ".forEach(put)
            case 0..<0x20, 0x7F: break
            default: put(Character(scalar))
            }
        case .escape:
            switch scalar {
            case "[": state = .control
            case "]", "P", "X", "^", "_": state = .string
            case "(", ")", "*", "+", "#", "%", " ": state = .charset
            default: state = .plain
            }
        case .charset: state = .plain
        case .control:
            if scalar.value >= 0x40, scalar.value <= 0x7E {
                state = .plain
                // Shells redraw the line they edit: erase to the end, and move back.
                if scalar == "K" { line.removeLast(max(0, line.count - column)) } else if scalar == "D" { column = max(0, column - 1) }
            }
        case .string:
            if scalar.value == 7 { state = .plain } else if scalar.value == 0x1B { state = .stringEscape }
        case .stringEscape: state = .plain
        }
    }

    private func put(_ character: Character) {
        if column < line.count { line[column] = character } else { line.append(character) }
        column += 1
        if line.count >= 32_768 { endLine(isBroken: false) }
    }

    private func endLine(isBroken: Bool) {
        let added = String(line) + (isBroken ? "\n" : "")
        (line, column) = ([], 0)
        units += added.utf16.count
        guard units <= Self.limit else {
            isRecording = false
            return onFull()
        }
        text += added
    }
}
