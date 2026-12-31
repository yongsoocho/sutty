import AppKit
import SwiftTerm
import SwiftUI

/// A scroll bar without a track, in the text color of the terminal.
private final class TerminalScroller: NSScroller {
    override class var isCompatibleWithOverlayScrollers: Bool { true }
    override var isOpaque: Bool { false }
    override func drawKnobSlot(in slotRect: NSRect, highlight flag: Bool) {}
    override func drawKnob() {
        guard isEnabled else { return }
        let knob = rect(for: .knob).insetBy(dx: 4, dy: 2)
        ((superview as? TerminalView)?.nativeForegroundColor ?? .gray).withAlphaComponent(hitPart == .knob ? 0.5 : 0.25).setFill()
        NSBezierPath(roundedRect: knob, xRadius: knob.width / 2, yRadius: knob.width / 2).fill()
    }
}

/// SwiftTerm's view with the selection, paste, key and color rules of Sutty for Windows.
final class TerminalSurface: TerminalView {
    init() {
        let settings = SettingsStore.shared.current
        let options = TerminalOptions(cursorStyle: Self.cursor(settings), scrollback: settings.terminalScrollbackLines)
        super.init(frame: NSRect(x: 0, y: 0, width: 800, height: 480), font: Self.font(settings), options: options)
        // SwiftTerm makes its own scroll bar, whose gray track covers the theme. This class only draws, so the change is safe.
        if let scroller = subviews.first(where: { type(of: $0) == NSScroller.self }) as? NSScroller {
            object_setClass(scroller, TerminalScroller.self)
            // Another style makes AppKit look at the class again.
            scroller.scrollerStyle = .legacy
            scroller.scrollerStyle = .overlay
        }
        // A program or a completion must not make the Mac beep.
        bellStyle = .none
        apply(settings)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    // MARK: Settings

    static func font(_ settings: AppSettings) -> NSFont {
        let size = CGFloat(settings.terminalFontSize)
        return NSFont(name: settings.terminalFontFamily, size: size)
            ?? NSFontManager.shared.font(withFamily: settings.terminalFontFamily, traits: [], weight: 5, size: size)
            ?? .monospacedSystemFont(ofSize: size, weight: .regular)
    }

    private static func cursor(_ settings: AppSettings) -> CursorStyle {
        let blinks = settings.terminalCursorBlink
        return switch settings.terminalCursorStyle {
        case "block": blinks ? .blinkBlock : .steadyBlock
        case "underline": blinks ? .blinkUnderline : .steadyUnderline
        default: blinks ? .blinkBar : .steadyBar
        }
    }

    /// Reads new output to a screen reader as it comes.
    private(set) var readsOutput = false

    func apply(_ settings: AppSettings) {
        readsOutput = settings.terminalScreenReaderMode
        let font = Self.font(settings)
        if self.font != font { self.font = font }
        terminal.setCursorStyle(Self.cursor(settings))
        if terminal.options.scrollback != settings.terminalScrollbackLines { changeScrollback(settings.terminalScrollbackLines) }
        backspaceSendsControlH = settings.terminalBackspaceSendsControlH
        setAccessibilityLabel(T("터미널", "Terminal"))

        let theme = ThemeCatalog.terminal(settings.terminalTheme, application: settings.theme)
        let background = theme.background
        // Colors a program picks from the palette stay readable on this background.
        let corrected = settings.terminalContrastCorrection
        installColors(theme.ansi.map { color in
            let color = corrected ? color.readable(on: [background], 4.5) : color
            return Color(red8: UInt16(color.red), green8: UInt16(color.green), blue8: UInt16(color.blue))
        })
        nativeBackgroundColor = background.nsColor
        nativeForegroundColor = theme.foreground.nsColor
        caretColor = theme.accent.nsColor
        selectedTextBackgroundColor = Palette.terminalSelection(theme).nsColor
        needsDisplay = true
    }

    /// The lines now on show, without the blank ones at the end.
    var visibleText: String {
        let lines = (0..<terminal.rows).map { row -> String in
            guard let line = terminal.getLine(row: row) else { return "" }
            var text = ""
            var column = 0
            while column < line.count {
                // What a program hides (SGR 8) stays hidden: blanks take its place.
                let cell = line[column]
                let width = max(Int(cell.width), 1)
                let isBlank = cell.getCharacter() == "\0" || cell.attribute.style.contains(.invisible)
                text += isBlank ? String(repeating: " ", count: width) : String(cell.getCharacter())
                column += width
            }
            return String(text[..<(text.lastIndex { !$0.isWhitespace }.map(text.index(after:)) ?? text.startIndex)])
        }
        return lines.lastIndex { !$0.isEmpty }.map { lines[...$0].joined(separator: "\n") } ?? ""
    }

    /// A PNG picture of the lines now on show. Nothing else of the window or the screen is in it.
    var picture: Data? {
        guard bounds.width >= 1, bounds.height >= 1, let drawn = bitmapImageRepForCachingDisplay(in: bounds) else { return nil }
        cacheDisplay(in: bounds, to: drawn)
        guard let image = drawn.cgImage,
              let canvas = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0,
                                     space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return nil }
        let area = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        canvas.setFillColor(nativeBackgroundColor.cgColor)
        canvas.fill(area)
        canvas.draw(image, in: area)
        return canvas.makeImage().flatMap { NSBitmapImageRep(cgImage: $0).representation(using: .png, properties: [:]) }
    }

    // MARK: Focus and input methods

    /// The user clicked into this terminal.
    var onFocus: () -> Void = {}
    /// The terminal is in a window now, and can take the keyboard.
    var onEnterWindow: () -> Void = {}

    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        // A bubble about this terminal does not stay behind when its tab closes.
        if window != nil { onEnterWindow() } else { CopyBubble.close(of: self) }
    }

    /// Sends the text an input method is still composing, before the keyboard goes elsewhere.
    /// Otherwise the last Korean syllable would be lost or typed into the next terminal.
    func commitComposition() {
        guard hasMarkedText() else { return }
        let text = attributedSubstring(forProposedRange: NSRange(location: 0, length: .max), actualRange: nil)?.string ?? ""
        inputContext?.discardMarkedText()
        unmarkText()
        if !text.isEmpty { insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0)) }
    }

    // MARK: Selection. Releasing one copies it: a drag, a double click (word) or a triple click (line).

    // Dragging with Option held selects a rectangle, as Alt does on Windows.

    private var isDragging = false
    private var isDraggingBlock = false
    private var scrolling: Timer?
    private var blockBuffer: Buffer?
    private let blockView = BlockSelectionView()

    private(set) var block: BlockSelection? {
        didSet {
            blockBuffer = block == nil ? nil : terminal.buffer
            placeBlock()
        }
    }

    override func mouseDown(with event: NSEvent) {
        isDragging = false
        block = nil
        onFocus()
        // A program that reads the mouse keeps its own Option clicks, unless Shift is held too.
        let modifiers = event.modifierFlags.intersection([.option, .command, .control, .shift])
        guard modifiers.contains(.option), modifiers.isDisjoint(with: [.command, .control]),
              terminal.mouseMode == .off || modifiers.contains(.shift) else { return super.mouseDown(with: event) }
        selectNone()
        window?.makeFirstResponder(self)
        isDraggingBlock = true
        let corner = corner(at: event.locationInWindow)
        block = BlockSelection(start: corner, end: corner)
    }

    override func mouseDragged(with event: NSEvent) {
        guard isDraggingBlock else {
            isDragging = true
            return super.mouseDragged(with: event)
        }
        extendBlock(to: event.locationInWindow)
        scrolling?.invalidate()
        let y = convert(event.locationInWindow, from: nil).y
        guard y < 0 || y > bounds.height else { return }
        // Held outside the terminal, the drag goes on through the lines above or below.
        let point = event.locationInWindow
        scrolling = Timer.scheduledTimer(withTimeInterval: 0.05, repeats: true) { [weak self] timer in
            MainActor.assumeIsolated {
                guard let self, self.isDraggingBlock else { return timer.invalidate() }
                if y < 0 { self.scrollDown(lines: 1) } else { self.scrollUp(lines: 1) }
                self.extendBlock(to: point)
            }
        }
    }

    private func extendBlock(to point: NSPoint) { block?.end = corner(at: point) }

    private var cell: NSSize {
        let size = getOptimalFrameSize().size
        let bar = NSScroller.scrollerWidth(for: .regular, scrollerStyle: scrollerStyle)
        return NSSize(width: (size.width - bar) / CGFloat(terminal.cols), height: size.height / CGFloat(terminal.rows))
    }

    /// The line on top of the view, counted from the first one the terminal ever had.
    private var topLine: Int { terminal.buffer.yDisp + terminal.buffer.totalLinesTrimmed }

    private func corner(at location: NSPoint) -> BlockSelection.Corner {
        let point = convert(location, from: nil)
        let row = Int(((bounds.height - point.y) / cell.height).rounded(.down))
        return .init(column: min(max(Int((point.x / cell.width).rounded()), 0), terminal.cols),
                     line: topLine + min(max(row, 0), terminal.rows - 1))
    }

    /// Follows the text when the terminal scrolls. Another screen, as of Vim, has other text.
    func placeBlock() {
        guard let block, blockBuffer === terminal.buffer else {
            if block != nil { block = nil }
            return blockView.removeFromSuperview()
        }
        let (cell, top) = (cell, topLine)
        blockView.color = nativeForegroundColor
        blockView.frame = bounds
        blockView.area = NSRect(x: CGFloat(block.columns.lowerBound) * cell.width,
                                y: bounds.height - CGFloat(block.lines.upperBound - top + 1) * cell.height,
                                width: CGFloat(block.columns.count) * cell.width, height: CGFloat(block.lines.count) * cell.height)
        if blockView.superview == nil { addSubview(blockView, positioned: .below, relativeTo: subviews.first { $0 is NSScroller }) }
    }

    func clearBlock() { if block != nil { block = nil } }

    var selectedText: String? {
        let text = block?.text(in: terminal) ?? (selectionActive ? getSelection() : nil)
        return text?.isEmpty == false ? text : nil
    }

    override func mouseUp(with event: NSEvent) {
        if isDraggingBlock {
            isDraggingBlock = false
            scrolling?.invalidate()
            if let text = selectedText { copyText(text, at: released(at: event.locationInWindow)) } else { block = nil }
            return
        }
        super.mouseUp(with: event)
        if isDragging || event.clickCount > 1, let text = selectedText { copyText(text, at: released(at: event.locationInWindow)) }
        isDragging = false
    }

    override func validateUserInterfaceItem(_ item: NSValidatedUserInterfaceItem) -> Bool {
        item.action == #selector(copy(_:)) && block != nil || super.validateUserInterfaceItem(item)
    }

    override func copy(_ sender: Any) {
        // From the keyboard or the menu the bubble shows where the pointer was left, which is where the selection was made.
        if let text = selectedText { copyText(text, at: anchor(at: window?.mouseLocationOutsideOfEventStream)) }
    }

    /// A copy that failed is not announced.
    private func copyText(_ text: String, at anchor: NSRect) {
        guard text.utf16.count <= PastePolicy.maximumLength else {
            return say(T("복사할 수 있는 크기를 초과했습니다. 선택 범위를 줄여 주세요.",
                         "Selection too large to copy. Select less text."), at: anchor, seconds: 3)
        }
        if Clipboard.put(text) { say(T("복사되었습니다.", "Copied."), at: anchor, seconds: 1) }
    }

    // MARK: Bubbles

    /// A bubble over a place in this terminal, or under it where there is no room above.
    private func say(_ message: String, at anchor: NSRect, seconds: Double) {
        guard let window else { return }
        CopyBubble.show(message, at: anchor, .above, gap: 6, seconds: seconds, in: window, owner: self)
    }

    /// A point of the window as something a bubble can point at. Outside the terminal, or unknown, it is the middle of the terminal.
    private func anchor(at point: NSPoint?) -> NSRect {
        let area = convert(bounds, to: nil)
        guard let point, area.contains(point) else { return NSRect(x: area.midX, y: area.midY, width: 0, height: 0) }
        return NSRect(origin: point, size: .zero)
    }

    /// Where a selection ended. A drag that left the terminal ended at its edge.
    private func released(at point: NSPoint) -> NSRect {
        let area = convert(bounds, to: nil)
        return NSRect(x: min(max(point.x, area.minX), area.maxX), y: min(max(point.y, area.minY), area.maxY), width: 0, height: 0)
    }

    /// The cell of the text cursor, where a paste would have gone. A cursor that is scrolled away stays at the edge.
    private var cursorAnchor: NSRect {
        let area = convert(bounds, to: nil)
        guard let window else { return area }
        // What an input method is told, too.
        let caret = window.convertFromScreen(firstRect(forCharacterRange: NSRange(location: 0, length: 0), actualRange: nil))
        let shown = caret.intersection(area)
        if !shown.isEmpty { return NSRect(x: shown.midX, y: shown.minY, width: 0, height: shown.height) }
        return NSRect(x: min(max(caret.midX, area.minX), area.maxX), y: min(max(caret.midY, area.minY), area.maxY), width: 0, height: 0)
    }

    // MARK: Paste

    // A program that reads the mouse, such as Vim or tmux, keeps its own right click.
    override func rightMouseDown(with event: NSEvent) {
        onFocus()
        window?.makeFirstResponder(self)
        if terminal.mouseMode == .off { paste(self) } else { super.rightMouseDown(with: event) }
    }

    /// False while there is nothing to type to.
    var canPaste: () -> Bool = { true }
    private var isAsking = false

    override func paste(_ sender: Any) {
        guard canPaste(), !isAsking, let text = NSPasteboard.general.string(forType: .string), !text.isEmpty else { return }
        // The syllable that is still being composed was typed first.
        commitComposition()
        guard text.utf16.count <= PastePolicy.maximumLength else {
            return say(T("붙여넣기 한도(UTF-16 4,194,304자)를 초과했습니다. 전송하지 않았습니다.",
                         "Paste exceeds 4,194,304 UTF-16 code units. Nothing was sent."), at: cursorAnchor, seconds: 4)
        }
        guard PastePolicy.needsConfirmation(text, settings: SettingsStore.shared.current) else { return insertPaste(text) }
        isAsking = true
        Task {
            let (lines, characters) = (PastePolicy.lineCount(text).formatted(), text.utf16.count.formatted())
            // Return must not run the text by accident, so No is the standard answer.
            let answer = await DialogCenter.shared.ask(
                T("긴 내용을 붙여넣을까요?", "Paste this long text?"), primary: T("예", "Yes"), close: T("아니요", "No")
            ) {
                PastePreview(summary: T(
                    "\(lines)줄, \(characters)자를 현재 터미널에 붙여넣습니다. 줄바꿈이 있으면 명령이 바로 실행될 수 있습니다.",
                    "This pastes \(lines) line(s), \(characters) characters into the current terminal. Line breaks can run commands immediately."),
                    text: text)
            }
            isAsking = false
            // The shell may have ended while the question was open.
            if answer == .primary, canPaste() { insertPaste(text) }
            window?.makeFirstResponder(self)
        }
    }

    private func insertPaste(_ text: String) {
        send(data: PastePolicy.bytes(for: text, bracketed: terminal.bracketedPasteMode)[...])
    }
}

private struct PastePreview: SwiftUI.View {
    let summary: String
    let text: String
    @State private var isShown = false
    @Environment(\.palette) private var palette

    var body: some SwiftUI.View {
        VStack(alignment: .leading, spacing: 10) {
            DialogText(summary)
            Button(isShown ? T("내용 숨기기", "Hide text") : T("내용 보기", "Show text")) { isShown.toggle() }
                .buttonStyle(.plain).font(.system(size: 13)).foregroundStyle(palette[.accentBlue])
            if isShown {
                ScrollView([.vertical, .horizontal]) {
                    // Drawing megabytes of text would freeze the window.
                    Text(verbatim: PastePolicy.preview(String(text.prefix(20_000)))).font(.system(size: 12, design: .monospaced))
                        .foregroundStyle(palette[.textPrimary]).textSelection(.enabled).padding(8).frame(maxWidth: .infinity, alignment: .topLeading)
                }
                .frame(height: 220).background(palette[.inputBg]).clipShape(RoundedRectangle(cornerRadius: 7))
                .accessibilityLabel(T("붙여넣을 내용", "Text to paste"))
            }
        }
    }
}

enum Clipboard {
    static func copy(_ text: String) { _ = put(text) }

    /// False if the clipboard did not take the text.
    static func put(_ text: String) -> Bool {
        NSPasteboard.general.clearContents()
        return NSPasteboard.general.setString(text, forType: .string)
    }

    /// Stays on this Mac and out of the lists of clipboard managers that follow the usual mark for it.
    static func copyPrivately(_ text: String) {
        NSPasteboard.general.prepareForNewContents(with: .currentHostOnly)
        NSPasteboard.general.setString(text, forType: .string)
        NSPasteboard.general.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType"))
    }
}

/// A short message near the bottom of the window. It goes away by itself. What a copy or a paste has to say is a `CopyBubble`.
@MainActor
final class Notices: ObservableObject {
    static let shared = Notices()
    @Published private(set) var text: String?
    private var hiding: Task<Void, Never>?

    func show(_ text: String, seconds: Double = 3) {
        self.text = text
        hiding?.cancel()
        hiding = Task {
            try? await Task.sleep(for: .seconds(seconds))
            if !Task.isCancelled { self.text = nil }
        }
        if let window = NSApp.mainWindow {
            NSAccessibility.post(element: window, notification: .announcementRequested,
                                 userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
        }
    }
}

enum TerminalFind {
    /// Opens the find bar of the focused terminal.
    @MainActor static func show() {
        (NSApp.keyWindow?.firstResponder as? TerminalSurface)?.commitComposition()
        let item = NSMenuItem()
        item.tag = Int(NSFindPanelAction.showFindPanel.rawValue)
        NSApp.sendAction(#selector(TerminalView.performFindPanelAction(_:)), to: nil, from: item)
    }
}
