import Foundation

/// Finds the output of one command in what a terminal shows, between two marks that the shell itself prints.
/// The marks are typed with quotes inside, so the echo of what is typed never looks like one.
@MainActor
final class BroadcastCapture {
    private static let limit = 256 * 1024

    private let begin: [UInt8]
    private let end: [UInt8]
    private let id: String
    private var buffer: [UInt8] = []
    private var hasBegun = false
    private var isTruncated = false
    private var waiting: CheckedContinuation<String?, Never>?
    private var result: String?
    private(set) var isDone = false

    init(id: String = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()) {
        self.id = id
        (begin, end) = (Array("__SUTTY_BROADCAST_BEGIN_\(id)__".utf8), Array("__SUTTY_BROADCAST_END_\(id)__".utf8))
    }

    /// One command as the user would type it, with Return at the end.
    static func line(_ command: String) -> String {
        var text = command.replacingOccurrences(of: "\r\n", with: "\r").replacingOccurrences(of: "\n", with: "\r")
        while text.hasSuffix("\r") { text.removeLast() }
        return text + "\r"
    }

    /// All in one line, so that no prompt comes between the marks and the output.
    func input(_ command: String) -> String {
        Self.line("echo __SUTTY_BROADCAST_''BEGIN_\(id)__; eval \(Shell.quote(command.trimmingCharacters(in: .newlines))); echo __SUTTY_BROADCAST_''END_\(id)__")
    }

    func feed(_ bytes: ArraySlice<UInt8>) {
        guard !isDone else { return }
        buffer += bytes
        if !hasBegun {
            guard let mark = buffer.firstRange(of: begin) else {
                if buffer.count > begin.count { buffer.removeFirst(buffer.count - begin.count) }
                return
            }
            buffer.removeFirst(mark.upperBound)
            hasBegun = true
        }
        // The end can only be in what is new, or across the seam.
        if let mark = buffer[max(0, buffer.count - bytes.count - end.count)...].firstRange(of: end) {
            finish(clean(buffer[..<mark.lowerBound]))
        } else if buffer.count > Self.limit + end.count {
            buffer.removeSubrange(Self.limit..<(buffer.count - end.count))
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

    // A program such as tmux may move the cursor instead of ending the line.
    nonisolated(unsafe) private static let boundary = #/\r\n|[\r\n]|\x1B\[[0-9]+;1[Hf]|\x1B\[[0-9]*[BE]/#

    private func clean(_ bytes: ArraySlice<UInt8>) -> String {
        Self.strip(String(decoding: bytes, as: UTF8.self).replacing(Self.boundary, with: "\n"))
            .trimmingCharacters(in: CharacterSet(charactersIn: "\n")) + (isTruncated ? "\n… [output truncated by Sutty]" : "")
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
