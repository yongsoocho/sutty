import Foundation

/// The paste rules of Sutty for Windows, with its default limits.
enum PastePolicy {
    static let maximumLength = 4 * 1024 * 1024 // UTF-16 units
    static let confirmedLines = 10
    static let confirmedCharacters = 1000

    /// CRLF, CR and LF each end one line. The break that ends the last line starts no other.
    static func lineCount(_ text: String) -> Int {
        guard !text.isEmpty else { return 0 }
        let normalized = normalize(text)
        let breaks = normalized.utf8.reduce(0) { $0 + ($1 == 0x0D ? 1 : 0) }
        return normalized.utf8.last == 0x0D ? breaks : breaks + 1
    }

    static func needsConfirmation(_ text: String) -> Bool {
        text.utf16.count >= confirmedCharacters || lineCount(text) >= confirmedLines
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
