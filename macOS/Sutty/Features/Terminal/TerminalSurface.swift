import AppKit
import SwiftTerm

/// SwiftTerm's view with the selection, paste and color rules of Sutty for Windows.
final class TerminalSurface: TerminalView {
    init() {
        let options = TerminalOptions(cursorStyle: .blinkBar, scrollback: 5000)
        super.init(frame: NSRect(x: 0, y: 0, width: 800, height: 480),
                   font: .monospacedSystemFont(ofSize: 13, weight: .regular), options: options)
        // A program or a completion must not make the Mac beep.
        bellStyle = .none
        setAccessibilityLabel(String(localized: "Terminal"))
        applyTheme()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        applyTheme()
    }

    private func applyTheme() {
        let theme = Theme.matching(effectiveAppearance)
        installColors(theme.ansi.map {
            Color(red8: UInt16($0 >> 16 & 0xFF), green8: UInt16($0 >> 8 & 0xFF), blue8: UInt16($0 & 0xFF))
        })
        nativeBackgroundColor = NSColor(rgb: theme.background)
        nativeForegroundColor = NSColor(rgb: theme.foreground)
        caretColor = NSColor(rgb: theme.accent)
        selectedTextBackgroundColor = NSColor(rgb: theme.selection)
    }

    /// The lines now on show, without the blank ones at the end.
    var visibleText: String {
        let lines = (0..<terminal.rows).map {
            terminal.getLine(row: $0)?.translateToString(trimRight: true, skipNullCellsFollowingWide: true) ?? ""
        }
        let last = lines.lastIndex { !$0.trimmingCharacters(in: .whitespaces).isEmpty }
        return last.map { lines[...$0].joined(separator: "\n") } ?? ""
    }

    /// The user clicked into this terminal.
    var onFocus: () -> Void = {}

    /// Sends the text an input method is still composing, before the keyboard goes elsewhere.
    /// Otherwise the last Korean syllable would be lost or typed into the next terminal.
    func commitComposition() {
        guard hasMarkedText() else { return }
        let text = attributedSubstring(forProposedRange: NSRange(location: 0, length: .max), actualRange: nil)?.string ?? ""
        inputContext?.discardMarkedText()
        unmarkText()
        if !text.isEmpty { insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0)) }
    }

    // Releasing a selection copies it: a drag, a double click (word) or a triple click (line).
    private var isDragging = false

    override func mouseDown(with event: NSEvent) {
        isDragging = false
        onFocus()
        super.mouseDown(with: event)
    }

    override func mouseDragged(with event: NSEvent) {
        isDragging = true
        super.mouseDragged(with: event)
    }

    override func mouseUp(with event: NSEvent) {
        super.mouseUp(with: event)
        if isDragging || event.clickCount > 1, selectionActive, let text = getSelection(), !text.isEmpty {
            copy(self)
        }
        isDragging = false
    }

    // A program that reads the mouse, such as Vim or tmux, keeps its own right click.
    override func rightMouseDown(with event: NSEvent) {
        onFocus()
        window?.makeFirstResponder(self)
        if terminal.mouseMode == .off { paste(self) } else { super.rightMouseDown(with: event) }
    }

    override func paste(_ sender: Any) {
        guard let text = NSPasteboard.general.string(forType: .string), !text.isEmpty else { return }
        guard text.utf16.count <= PastePolicy.maximumLength else {
            show(title: String(localized: "The text is too long to paste."),
                 detail: String(localized: "The limit is 4,194,304 characters. Nothing was sent."))
            return
        }
        guard PastePolicy.needsConfirmation(text) else { return insert(text) }

        let alert = NSAlert()
        alert.messageText = String(localized: "Paste this long text?")
        alert.informativeText = String(localized: """
            \(PastePolicy.lineCount(text)) lines, \(text.count) characters. \
            Line breaks can run commands immediately.
            """)
        // Return must not run the text by accident. A button has one key, so Escape is handled below.
        let cancel = alert.addButton(withTitle: String(localized: "Cancel"))
        cancel.keyEquivalent = "\r"
        alert.addButton(withTitle: String(localized: "Paste"))
        guard let window else { return }
        let escape = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            guard event.window === alert.window, event.charactersIgnoringModifiers == "\u{1B}" else { return event }
            cancel.performClick(nil)
            return nil
        }
        alert.beginSheetModal(for: window) { [weak self] response in
            if let escape { NSEvent.removeMonitor(escape) }
            if response == .alertSecondButtonReturn { self?.insert(text) }
        }
    }

    private func insert(_ text: String) {
        send(data: PastePolicy.bytes(for: text, bracketed: terminal.bracketedPasteMode)[...])
    }

    private func show(title: String, detail: String) {
        guard let window else { return }
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = detail
        alert.beginSheetModal(for: window)
    }
}

enum TerminalFind {
    /// Opens the find bar of the focused terminal.
    @MainActor static func show() {
        let item = NSMenuItem()
        item.tag = Int(NSFindPanelAction.showFindPanel.rawValue)
        NSApp.sendAction(#selector(TerminalView.performFindPanelAction(_:)), to: nil, from: item)
    }
}
