import Foundation

/// A run of text inside a block of a reply.
struct AIReplyInline: Equatable {
    var text: String
    var isBold = false
    var isCode = false
}

/// One block of prose. `level` is the level of a heading, or how deep a list item is nested.
struct AIReplyBlock: Equatable {
    enum Kind { case paragraph, heading, listItem, quote, rule, table }

    var kind = Kind.paragraph
    var inlines: [AIReplyInline] = []
    var level = 0
    /// The number of a list item as the model wrote it, or a bullet.
    var marker = ""
    /// The rows of a table. The first one is its header, and every row has as many cells as that.
    var rows: [[[AIReplyInline]]] = []

    var text: String { inlines.map(\.text).joined() }
}

/// Reads the Markdown that chat models commonly use, for display only. Single * and _ stay as they are,
/// because answers about a terminal contain globs and names such as *.log and __init__. A spaced row of *
/// is a cron schedule, not a rule or a list. Nothing here touches the reply itself, so copying it gives the original.
enum AIReplyMarkdown {
    static func parse(_ prose: String) -> [AIReplyBlock] {
        var blocks: [AIReplyBlock] = []
        var text: [String] = []
        var kind = AIReplyBlock.Kind.paragraph
        var level = 0
        var marker = ""
        /// The indents of the list items that the next one may be nested in.
        var indents: [Int] = []

        func flush() {
            if !text.isEmpty { blocks.append(AIReplyBlock(kind: kind, inlines: inlines(text.joined(separator: "\n")), level: level, marker: marker)) }
            text = []
            (kind, level, marker) = (.paragraph, 0, "")
        }

        // A carriage return and a line feed are one character in Swift, which would hide the end of a line.
        let lines = prose.replacingOccurrences(of: "\r\n", with: "\n").split(separator: "\n", omittingEmptySubsequences: false).map { Array($0) }
        var i = 0
        while i < lines.count {
            defer { i += 1 }
            let line = Array(lines[i][..<end(of: lines[i])])
            if line.isEmpty {
                flush()
            } else if isRule(line) {
                flush()
                blocks.append(AIReplyBlock(kind: .rule))
            } else if let found = heading(line) {
                flush()
                indents = []
                (kind, level) = (.heading, found.level)
                text.append(found.text)
                flush()
            } else if let item = listItem(line) {
                flush()
                while let outer = indents.last, outer >= item.indent { indents.removeLast() }
                (kind, level, marker) = (.listItem, indents.count, item.marker)
                indents.append(item.indent)
                text.append(item.text)
            } else if let first = line.firstIndex(where: { !$0.isWhitespace }), line[first] == ">" {
                if kind != .quote { flush() }
                kind = .quote
                text.append(String(line[(first + 1)...]).trimmingCharacters(in: .whitespaces))
            } else if line.contains("|"), i + 1 < lines.count, lines[i + 1].contains("|"), isTableDivider(lines[i + 1]),
                      case let header = cells(line), cells(lines[i + 1]).count == header.count {
                flush()
                var rows = [row(header, header.count)]
                i += 2
                while i < lines.count, lines[i].contains("|") {
                    rows.append(row(cells(lines[i]), header.count))
                    i += 1
                }
                i -= 1
                blocks.append(AIReplyBlock(kind: .table, rows: rows))
            } else {
                if kind == .quote { flush() }
                // An unindented line after a blank one ends the list.
                if text.isEmpty, !line[0].isWhitespace { indents = [] }
                text.append(String(kind == .listItem ? line[(line.firstIndex { !$0.isWhitespace } ?? 0)...] : line[...]))
            }
        }
        flush()
        return blocks.isEmpty ? [AIReplyBlock(inlines: [AIReplyInline(text: prose)])] : blocks
    }

    /// How many Latin letters wide the longest line of a cell is. A Hangul letter takes about two.
    static func longestLine(_ cell: [AIReplyInline]) -> Int {
        cell.map(\.text).joined().split(separator: "\n", omittingEmptySubsequences: false)
            .map { $0.unicodeScalars.reduce(0) { $0 + ($1.value >= 0x1100 ? 2 : 1) } }.max() ?? 0
    }

    static func inlines(_ text: String) -> [AIReplyInline] { inlines(Array(text)[...], isBold: false) }

    // MARK: Blocks

    /// Where the line ends without the blanks after it.
    private static func end(of line: [Character]) -> Int { (line.lastIndex { !$0.isWhitespace } ?? -1) + 1 }

    private static func isDigit(_ character: Character) -> Bool { character.isASCII && character.isNumber }

    /// Up to three blanks and then three or more of one of - * _ and nothing else.
    private static func isRule(_ line: [Character]) -> Bool {
        let start = line.firstIndex { $0 != " " } ?? line.count
        guard start <= 3, line.count - start >= 3, "-*_".contains(line[start]) else { return false }
        return line[start...].allSatisfy { $0 == line[start] }
    }

    private static func heading(_ line: [Character]) -> (level: Int, text: String)? {
        let start = line.firstIndex { $0 != " " } ?? line.count
        guard start <= 3 else { return nil }
        let marks = line[start...].prefix { $0 == "#" }.count
        let rest = line[(start + marks)...]
        let blanks = rest.prefix { $0.isWhitespace }.count
        guard (1...6).contains(marks), blanks > 0, blanks < rest.count else { return nil }
        return (marks, String(rest.dropFirst(blanks)))
    }

    /// A bullet or a number, a blank, and the text. `* * * * *` is a schedule and `-rw-r--r--` a file mode.
    private static func listItem(_ line: [Character]) -> (indent: Int, marker: String, text: String)? {
        let indent = line.prefix { $0.isWhitespace }.count
        guard indent < line.count else { return nil }
        var marker = "•"
        var next = indent + 1
        if !"-*+•".contains(line[indent]) {
            let digits = line[indent...].prefix(while: isDigit).count
            next = indent + digits + 1
            guard (1...9).contains(digits), next <= line.count, line[next - 1] == "." || line[next - 1] == ")" else { return nil }
            marker = String(line[indent..<next])
        }
        let blanks = line[next...].prefix { $0.isWhitespace }.count
        let text = line[(next + blanks)...]
        guard blanks > 0, let first = text.first else { return nil }
        if first == "*", text.count > 1, text[text.startIndex + 1].isWhitespace { return nil }
        return (indent, marker, String(text))
    }

    /// The line under the header of a table: dashes between pipes, with colons for the alignment.
    private static func isTableDivider(_ line: [Character]) -> Bool {
        var cells = String(line).trimmingCharacters(in: .whitespaces)[...]
        if cells.hasPrefix("|") { cells = cells.dropFirst() }
        if cells.hasSuffix("|") { cells = cells.dropLast() }
        return cells.split(separator: "|", omittingEmptySubsequences: false).allSatisfy { cell in
            var dashes = cell.trimmingCharacters(in: .whitespaces)[...]
            if dashes.hasPrefix(":") { dashes = dashes.dropFirst() }
            if dashes.hasSuffix(":") { dashes = dashes.dropLast() }
            return !dashes.isEmpty && dashes.allSatisfy { $0 == "-" }
        }
    }

    private static func cells(_ line: [Character]) -> [String] {
        let line = Array(String(line).trimmingCharacters(in: .whitespaces))
        // A pipe inside a code span belongs to the command. An unpaired backtick is plain text.
        let lastTick = line.lastIndex(of: "`") ?? -1
        var cells: [String] = []
        var cell = ""
        var isCode = false
        var i = line.first == "|" ? 1 : 0
        while i < line.count {
            let character = line[i]
            if character == "\\", i + 1 < line.count, line[i + 1] == "|" {
                cell.append("|")
                i += 2
                continue
            }
            if character == "`" { isCode = !isCode && i < lastTick }
            if character == "|", !isCode {
                cells.append(cell.trimmingCharacters(in: .whitespaces))
                cell = ""
            } else { cell.append(character) }
            i += 1
        }
        if !cell.isEmpty || cells.isEmpty { cells.append(cell.trimmingCharacters(in: .whitespaces)) }
        return cells
    }

    /// Extra cells join the last column, so no text is dropped.
    private static func row(_ cells: [String], _ columns: Int) -> [[AIReplyInline]] {
        var cells = cells
        if cells.count > columns { cells = Array(cells.prefix(columns - 1)) + [cells.dropFirst(columns - 1).joined(separator: " | ")] }
        while cells.count < columns { cells.append("") }
        // A row is one line of text, so models write <br> where a cell goes on in a new line. In a code span it is code.
        return cells.map { cell in
            inlines(cell).map { $0.isCode ? $0 : AIReplyInline(text: breakingLines($0.text), isBold: $0.isBold) }
        }
    }

    /// `<br>`, `<br/>` and `<br />` in any case, with the blanks around them, become the end of a line.
    private static func breakingLines(_ text: String) -> String {
        guard text.contains("<") else { return text }
        let text = Array(text)
        var result: [Character] = []
        var i = 0
        while i < text.count {
            if text[i] == "<", i + 2 < text.count, text[i + 1].lowercased() == "b", text[i + 2].lowercased() == "r" {
                var close = i + 3
                while close < text.count, text[close] == " " || text[close] == "\t" { close += 1 }
                if close < text.count, text[close] == "/" { close += 1 }
                if close < text.count, text[close] == ">" {
                    while let last = result.last, last == " " || last == "\t" { result.removeLast() }
                    result.append("\n")
                    i = close + 1
                    while i < text.count, text[i] == " " || text[i] == "\t" { i += 1 }
                    continue
                }
            }
            result.append(text[i])
            i += 1
        }
        return String(result)
    }

    // MARK: Inlines

    private static func inlines(_ text: ArraySlice<Character>, isBold: Bool) -> [AIReplyInline] {
        var result: [AIReplyInline] = []
        var plain = ""
        // What was looked for once and not found is not looked for again, so that a long reply stays quick.
        var unclosedTicks = Set<Int>()
        var hasUnclosedBold = isBold
        var withoutLink = text.startIndex

        func flush() {
            if !plain.isEmpty { result.append(AIReplyInline(text: plain, isBold: isBold)) }
            plain = ""
        }

        var i = text.startIndex
        while i < text.endIndex {
            if text[i] == "`" {
                let ticks = tickRun(text, i)
                guard !unclosedTicks.contains(ticks), let close = closeTicks(text, i + ticks, ticks) else {
                    unclosedTicks.insert(ticks)
                    plain.append(String(repeating: "`", count: ticks))
                    i += ticks
                    continue
                }
                flush()
                var code = text[(i + ticks)..<close]
                if code.count > 2, code.first == " ", code.last == " " { code = code.dropFirst().dropLast() }
                result.append(AIReplyInline(text: String(code), isBold: isBold, isCode: true))
                i = close + ticks
            } else if !hasUnclosedBold, opensBold(text, i) {
                guard let close = closeBold(text, i + 2) else {
                    hasUnclosedBold = true
                    continue
                }
                flush()
                result += inlines(text[(i + 2)..<close], isBold: true)
                i = close + 2
            } else if text[i] == "[", let found = link(text, i, &withoutLink) {
                // The address stays visible, because the label alone could hide where it leads.
                plain += found.label == found.target ? found.target : "\(found.label) (\(found.target))"
                i = found.end
            } else {
                plain.append(text[i])
                i += 1
            }
        }
        flush()
        return result
    }

    private static func tickRun(_ text: ArraySlice<Character>, _ start: Int) -> Int {
        var end = start
        while end < text.endIndex, text[end] == "`" { end += 1 }
        return end - start
    }

    private static func closeTicks(_ text: ArraySlice<Character>, _ from: Int, _ ticks: Int) -> Int? {
        var i = from
        while i < text.endIndex {
            guard text[i] == "`" else {
                i += 1
                continue
            }
            let run = tickRun(text, i)
            if run == ticks { return i }
            i += run
        }
        return nil
    }

    private static func isPathMark(_ character: Character) -> Bool { character == "/" || character == "\\" }

    /// Leaves path globs (lib/**/x) and powers (2**3) alone. A Hangul letter may touch the markers.
    private static func opensBold(_ text: ArraySlice<Character>, _ i: Int) -> Bool {
        guard i + 2 < text.endIndex, text[i] == "*", text[i + 1] == "*" else { return false }
        let inner = text[i + 2]
        guard !inner.isWhitespace, !isPathMark(inner), inner != "*" else { return false }
        guard i > text.startIndex else { return true }
        let outer = text[i - 1]
        return !(outer.isASCII && (outer.isLetter || outer.isNumber)) && !isPathMark(outer) && outer != "*"
    }

    private static func closeBold(_ text: ArraySlice<Character>, _ from: Int) -> Int? {
        var i = from
        while i + 1 < text.endIndex {
            if text[i] == "`" {
                let ticks = tickRun(text, i)
                // An unpaired backtick makes the rest ambiguous: leave it literal.
                guard let close = closeTicks(text, i + ticks, ticks) else { return nil }
                i = close + ticks
                continue
            }
            if text[i] == "*", text[i + 1] == "*", i > from, !text[i - 1].isWhitespace, !isPathMark(text[i - 1]) { return i }
            i += 1
        }
        return nil
    }

    /// `[label](https://…)`. Other targets could run something, so they stay text.
    /// Up to `searched` no label ends, which an earlier search found out.
    private static func link(_ text: ArraySlice<Character>, _ start: Int, _ searched: inout Int) -> (label: String, target: String, end: Int)? {
        let labelEnd = min(text.endIndex, start + 300) - 1
        let from = max(start + 2, searched)
        guard from < labelEnd else { return nil }
        guard let middle = (from..<labelEnd).first(where: { text[$0] == "]" && text[$0 + 1] == "(" }) else {
            searched = labelEnd
            return nil
        }
        let label = text[(start + 1)..<middle]
        guard let end = text[middle..<min(text.endIndex, middle + 2000)].firstIndex(of: ")"),
              !label.contains(where: { $0 == "[" || $0 == "\n" || $0 == "`" }) else { return nil }
        let target = String(text[(middle + 2)..<end])
        let scheme = target.lowercased()
        return scheme.hasPrefix("http://") || scheme.hasPrefix("https://") ? (String(label), target, end + 1) : nil
    }
}
