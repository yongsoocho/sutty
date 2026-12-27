import AppKit
import SwiftUI

/// One key combination for a pane command, saved as text such as "Cmd+Shift+D". Command is
/// required: Control belongs to the terminal and Option types characters.
struct PaneShortcut: Equatable, CustomStringConvertible {
    static let defaultSplit = "Cmd+D"
    static let defaultSplitDown = "Cmd+Shift+D"
    static let defaultMerge = "Cmd+Shift+J"

    let key: Character
    let option: Bool
    let control: Bool
    let shift: Bool

    /// Combinations that already mean something in Sutty or macOS.
    private static let taken: Set<String> = [
        "Cmd+A", "Cmd+C", "Cmd+V", "Cmd+X", "Cmd+Z", "Cmd+T", "Cmd+N", "Cmd+F", "Cmd+W", "Cmd+Q", "Cmd+H", "Cmd+M", "Cmd+R", "Cmd+,",
        "Cmd+Shift+Z", "Cmd+Shift+W", "Cmd+Option+H",
    ]

    init?(_ text: String) {
        var parts = text.split(separator: "+", omittingEmptySubsequences: false).map(String.init)
        guard let last = parts.popLast(), last.count == 1, let key = last.uppercased().first,
              key.isASCII, key.isLetter || "\\-=[];',./`".contains(key),
              Set(parts).count == parts.count, parts.contains("Cmd"),
              parts.allSatisfy({ ["Cmd", "Option", "Ctrl", "Shift"].contains($0) }) else { return nil }
        self.key = key
        option = parts.contains("Option")
        control = parts.contains("Ctrl")
        shift = parts.contains("Shift")
        if Self.taken.contains(description) { return nil }
    }

    init?(event: NSEvent) {
        let flags = event.modifierFlags
        // The key as printed on a US keyboard, so the Korean layout gives the same shortcut.
        guard flags.contains(.command), let key = Self.keys[event.keyCode] else { return nil }
        self.init((["Cmd"] + (flags.contains(.control) ? ["Ctrl"] : []) + (flags.contains(.option) ? ["Option"] : [])
            + (flags.contains(.shift) ? ["Shift"] : []) + [String(key)]).joined(separator: "+"))
    }

    var description: String {
        "Cmd+" + (control ? "Ctrl+" : "") + (option ? "Option+" : "") + (shift ? "Shift+" : "") + String(key)
    }

    /// As macOS menus print it. Empty when the shortcut is off.
    static func display(_ text: String) -> String {
        guard let shortcut = PaneShortcut(text) else { return "" }
        return (shortcut.control ? "⌃" : "") + (shortcut.option ? "⌥" : "") + (shortcut.shift ? "⇧" : "") + "⌘" + String(shortcut.key)
    }

    var keyboardShortcut: KeyboardShortcut {
        var modifiers: SwiftUI.EventModifiers = .command
        if option { modifiers.insert(.option) }
        if control { modifiers.insert(.control) }
        if shift { modifiers.insert(.shift) }
        return KeyboardShortcut(KeyEquivalent(Character(key.lowercased())), modifiers: modifiers)
    }

    /// What is printed on a key of a US keyboard.
    static func letter(_ keyCode: UInt16) -> Character? { keys[keyCode] }

    private static let keys: [UInt16: Character] = [
        0: "A", 1: "S", 2: "D", 3: "F", 4: "H", 5: "G", 6: "Z", 7: "X", 8: "C", 9: "V", 11: "B", 12: "Q", 13: "W", 14: "E", 15: "R",
        16: "Y", 17: "T", 31: "O", 32: "U", 34: "I", 35: "P", 37: "L", 38: "J", 40: "K", 45: "N", 46: "M", 24: "=", 27: "-", 30: "]",
        33: "[", 39: "'", 41: ";", 42: "\\", 43: ",", 44: "/", 47: ".", 50: "`", 93: "\\",
    ]
}
