import AppKit
import SwiftTerm

/// Corrects keys before SwiftTerm reads them. Its `keyDown` cannot be overridden, so the app hands every key through here.
extension TerminalSurface {
    /// The event for the terminal, or nil if it is dealt with.
    func prepare(_ event: NSEvent) -> NSEvent? {
        let flags = event.modifierFlags
        // With these keys SwiftTerm silently stops Option from being Meta, in this terminal and until it closes.
        if flags.contains([.command, .option]), event.charactersIgnoringModifiers == "o" { return nil }
        guard event.type == .keyDown, !flags.contains(.command) else { return event }
        // An input method ends a syllable without telling SwiftTerm, which then drops keys such as Shift and an arrow.
        if !hasMarkedText() { unmarkText() }
        let isModified = !flags.isDisjoint(with: [.control, .option])
        let isFunction = event.charactersIgnoringModifiers?.unicodeScalars.first.map { (0xF700...0xF8FF).contains($0.value) } == true

        // SwiftTerm sends these keys at once and leaves the syllable behind. What was typed first goes first.
        if hasMarkedText(), isModified || isFunction {
            // Arrows choose among the candidates of a Japanese or Chinese input method. Hangul has nothing to choose.
            if !isModified, !isComposingHangul {
                interpretKeyEvents([event])
                return nil
            }
            commitComposition()
        }
        if event.keyCode == 51, flags.contains(.control), !flags.contains(.option), terminal.keyboardEnhancementFlags.isEmpty {
            send(data: [0x08])
            return nil
        }
        return isModified ? Self.latin(event) : event
    }

    private var isComposingHangul: Bool {
        let text = attributedSubstring(forProposedRange: NSRange(location: 0, length: .max), actualRange: nil)?.string ?? ""
        return !text.isEmpty && text.unicodeScalars.allSatisfy {
            (0xAC00...0xD7FF).contains($0.value) || (0x1100...0x11FF).contains($0.value) || (0x3130...0x318F).contains($0.value) || (0xA960...0xA97F).contains($0.value)
        }
    }

    /// Control+C is the same key in every layout, but a Korean one names it "ㅊ". The terminal needs the Latin letter.
    private static func latin(_ event: NSEvent) -> NSEvent {
        // Accented letters and signs of Latin layouts are meant as they are.
        guard let scalar = event.charactersIgnoringModifiers?.unicodeScalars.first, scalar.value >= 0x250, !(0xF700...0xF8FF).contains(scalar.value) else { return event }
        // With Command such layouts give the Latin letter themselves. The table has the places of a US keyboard.
        let own = event.characters(byApplyingModifiers: .command).flatMap { $0.count == 1 && $0.first!.isASCII ? $0 : nil }
        guard var letter = own ?? PaneShortcut.letter(event.keyCode).map(String.init) else { return event }
        letter = event.modifierFlags.contains(.shift) ? letter.uppercased() : letter.lowercased()
        return NSEvent.keyEvent(with: .keyDown, location: event.locationInWindow, modifierFlags: event.modifierFlags, timestamp: event.timestamp,
                                windowNumber: event.windowNumber, context: nil, characters: event.characters ?? letter, charactersIgnoringModifiers: letter,
                                isARepeat: event.isARepeat, keyCode: event.keyCode) ?? event
    }
}
