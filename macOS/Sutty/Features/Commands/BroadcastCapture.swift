import Foundation

/// Finds the output of one command in what a terminal shows, between two marks that the shell itself prints.
/// A mark counts only when it is alone on its line, so the echo of the typed command does not.
@MainActor
final class BroadcastCapture {
    private static let limit = 256 * 1024

    private let begin: String
    private let end: String
    private var buffer: [UInt8] = []
    private var hasBegun = false
    private var isTruncated = false
    private var waiting: CheckedContinuation<String?, Never>?
    private var result: String?
    private(set) var isDone = false

    init(id: String = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()) {
        (begin, end) = ("__SUTTY_BROADCAST_BEGIN_\(id)__", "__SUTTY_BROADCAST_END_\(id)__")
    }

    /// One command as the user would type it, with Return at the end.
    static func line(_ command: String) -> String {
        var text = command.replacingOccurrences(of: "\r\n", with: "\r").replacingOccurrences(of: "\n", with: "\r")
        while text.hasSuffix("\r") { text.removeLast() }
        return text + "\r"
    }

    func input(_ command: String) -> String { "echo \(begin)\r\(Self.line(command))echo \(end)\r" }

    func feed(_ bytes: ArraySlice<UInt8>) {
        guard !isDone else { return }
        buffer += bytes
        if !hasBegun {
            guard let mark = Self.find(begin, in: buffer) else {
                let keep = begin.utf8.count + 512
                if buffer.count > keep { buffer.removeFirst(buffer.count - keep) }
                return
            }
            var from = mark.upperBound
            while from < buffer.count, buffer[from] == 0x0D || buffer[from] == 0x0A { from += 1 }
            buffer.removeFirst(from)
            hasBegun = true
        }
        // The end can only be in what is new, or across the seam.
        let start = max(0, buffer.count - bytes.count - end.utf8.count - 512)
        if Self.find(end, in: buffer, from: start) != nil, let mark = Self.find(end, in: buffer) {
            finish(clean(buffer[..<mark.lowerBound]))
        } else if buffer.count > Self.limit + end.utf8.count + 512 {
            let tail = end.utf8.count + 512
            buffer.removeSubrange(Self.limit..<(buffer.count - tail))
            isTruncated = true
        }
    }

    /// What came until now.
    var partial: String { hasBegun ? clean(buffer[...]) : "" }

    /// The output, or nil if the terminal ended first.
    func wait() async -> String? {
        if isDone { return result }
        return await withCheckedContinuation { waiting = $0 }
    }

    func finish(_ output: String?) {
        guard !isDone else { return }
        (isDone, result) = (true, output)
        waiting?.resume(returning: output)
        waiting = nil
    }

    // MARK: Lines

    // Shells that draw their own line may move the cursor instead of ending the line.
    nonisolated(unsafe) private static let boundary = #/\r\n|[\r\n]|\x1B\](?:133|633);A(?:\x07|\x1B\\)|\x1B\[[0-9]+;1[Hf]|\x1B\[[0-9]*[BE]/#

    private static func find(_ mark: String, in buffer: [UInt8], from: Int = 0) -> Range<Int>? {
        let mark = Array(mark.utf8)
        var at = from
        while at + mark.count <= buffer.count {
            guard let first = buffer[at...].firstIndex(of: mark[0]), first + mark.count <= buffer.count else { return nil }
            guard buffer[first..<(first + mark.count)].elementsEqual(mark) else { at = first + 1; continue }
            // Only the line around it matters.
            let before = String(decoding: buffer[max(0, first - 4096)..<first], as: UTF8.self)
            let after = String(decoding: buffer[(first + mark.count)..<min(buffer.count, first + mark.count + 4096)], as: UTF8.self)
            let lineStart = before.matches(of: boundary).last.map { String(before[$0.range.upperBound...]) } ?? before
            let lineEnd = after.firstMatch(of: boundary).map { String(after[..<$0.range.lowerBound]) } ?? after
            if strip(lineStart).trimmed.isEmpty, strip(lineEnd).trimmed.isEmpty { return first..<(first + mark.count) }
            at = first + mark.count
        }
        return nil
    }

    private func clean(_ bytes: ArraySlice<UInt8>) -> String {
        let text = Self.strip(String(decoding: bytes, as: UTF8.self).replacing(Self.boundary, with: "\n")).replacingOccurrences(of: "\r", with: "\n")
        let lines = text.components(separatedBy: "\n").filter { !$0.lowercased().contains("echo \(end)".lowercased()) }
        return lines.joined(separator: "\n").trimmingCharacters(in: CharacterSet(charactersIn: "\n")) + (isTruncated ? "\n… [output truncated by Sutty]" : "")
    }

    /// Text without the terminal's control sequences.
    static func strip(_ text: String) -> String {
        enum State { case ground, escape, csi, osc, oscEscape, intermediate }
        var state = State.ground
        var result = String.UnicodeScalarView()
        for scalar in text.unicodeScalars {
            switch state {
            case .ground:
                if scalar == "\u{1B}" { state = .escape } else if scalar == "\r" || scalar == "\n" || scalar == "\t" || !CharacterSet.controlCharacters.contains(scalar) { result.append(scalar) }
            case .escape:
                state = switch scalar { case "[": .csi; case "]": .osc; case "(", ")", "*", "+", "%": .intermediate; default: .ground }
            case .csi: if ("@"..."~").contains(scalar) { state = .ground }
            case .osc: if scalar == "\u{07}" { state = .ground } else if scalar == "\u{1B}" { state = .oscEscape }
            case .oscEscape: state = scalar == "\\" ? .ground : .osc
            case .intermediate: state = .ground
            }
        }
        return String(result)
    }
}
