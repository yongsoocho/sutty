import Foundation

/// The paste rules of Sutty for Windows, with the limits from the settings.
enum PastePolicy {
    static let maximumLength = 4 * 1024 * 1024 // UTF-16 units

    /// CRLF, CR and LF each end one line. The break that ends the last line starts no other.
    static func lineCount(_ text: String) -> Int {
        guard !text.isEmpty else { return 0 }
        let normalized = normalize(text)
        let breaks = normalized.utf8.reduce(0) { $0 + ($1 == 0x0D ? 1 : 0) }
        return normalized.utf8.last == 0x0D ? breaks : breaks + 1
    }

    static func needsConfirmation(_ text: String, settings: AppSettings) -> Bool {
        settings.terminalConfirmLongPaste
            && (text.utf16.count >= settings.terminalLongPasteCharacters || lineCount(text) >= settings.terminalLongPasteLines)
    }

    /// The text with its invisible control characters made visible.
    static func preview(_ text: String) -> String {
        String(String.UnicodeScalarView(text.unicodeScalars.map { scalar in
            switch scalar.value {
            case 9, 10, 13: scalar
            case 0..<32: Unicode.Scalar(0x2400 + scalar.value)!
            case 127: "\u{2421}"
            default: scalar
            }
        }))
    }

    /// What a terminal sends: Return for each line break. In bracketed mode the text cannot
    /// contain the sequence that ends the paste, or the rest would run as typed commands.
    static func bytes(for text: String, bracketed: Bool) -> [UInt8] {
        let normalized = normalize(text)
        guard bracketed else { return Array(normalized.utf8) }
        let safe = normalized.replacingOccurrences(of: "\u{1B}", with: "\u{241B}")
        return Array("\u{1B}[200~\(safe)\u{1B}[201~".utf8)
    }

    private static func normalize(_ text: String) -> String {
        text.replacingOccurrences(of: "\r\n", with: "\r").replacingOccurrences(of: "\n", with: "\r")
    }
}
