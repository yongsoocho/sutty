import AppKit
import SwiftTerm

/// A rectangle of cells, chosen by dragging with Option held. SwiftTerm only selects whole runs of text.
struct BlockSelection: Equatable {
    /// An edge between two cells, and a line counted from the first one the terminal ever had.
    struct Corner: Equatable {
        var column: Int
        var line: Int
    }

    let start: Corner
    var end: Corner

    var columns: Range<Int> { min(start.column, end.column)..<max(start.column, end.column) }
    var lines: ClosedRange<Int> { min(start.line, end.line)...max(start.line, end.line) }

    /// The text line by line, without the empty cells after the end of a line.
    func text(in terminal: Terminal) -> String {
        guard !columns.isEmpty else { return "" }
        let rows = lines.map { line in
            terminal.getScrollInvariantLine(row: line)?.translateToString(
                trimRight: true, startCol: columns.lowerBound, endCol: columns.upperBound, skipNullCellsFollowingWide: true)
                // Cells a program jumped over hold no character.
                .replacingOccurrences(of: "\0", with: " ") ?? ""
        }
        return rows.allSatisfy(\.isEmpty) ? "" : rows.joined(separator: "\n")
    }
}

/// Draws the rectangle above the text and lets every click through. In the color of the text it
/// changes only the background: laid over the text itself, it leaves it as it was.
final class BlockSelectionView: NSView {
    var area = NSRect.zero { didSet { if area != oldValue { needsDisplay = true } } }
    var color = NSColor.textColor

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        color.withAlphaComponent(0.2).setFill()
        area.fill(using: .sourceOver)
    }
}
