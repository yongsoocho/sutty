import SwiftTerm
import SwiftUI
import Testing
@testable import Sutty

@Suite(.serialized) struct PolicyTests {
    @Test func onlyListedShellsStart() {
        let listed = "# comment\n/bin/bash\n/bin/zsh\n/opt/homebrew/bin/fish\n"
        func shell(_ preferred: String?, exists: Bool = true) -> String {
            ShellConfiguration.shell(preferred: preferred, listed: listed) { _ in exists }
        }
        #expect(shell("/opt/homebrew/bin/fish") == "/opt/homebrew/bin/fish")
        #expect(shell("/tmp/other") == "/bin/zsh")
        #expect(shell("bash") == "/bin/zsh")
        #expect(shell("/bin/bash", exists: false) == "/bin/zsh")
        #expect(shell(nil) == "/bin/zsh")
    }

    @Test func environmentHasAnExistingUTF8Locale() {
        func environment(_ inherited: [String: String], exists: Bool) -> [String: String] {
            ShellConfiguration.environment(inherited: inherited, shell: "/bin/zsh", language: "ko_KR") { _ in exists }
        }
        #expect(environment([:], exists: true)["LANG"] == "ko_KR.UTF-8")
        #expect(environment([:], exists: false)["LANG"] == "en_US.UTF-8")
        #expect(environment(["LANG": "ja_JP.UTF-8"], exists: true)["LANG"] == "ja_JP.UTF-8")
        #expect(environment(["LINES": "3"], exists: true)["LINES"] == nil)
        #expect(ShellConfiguration.locale(for: "../x") { _ in true } == "en_US.UTF-8")
        #expect(ShellConfiguration.locale(for: "en_US@rg=krzzzz") { _ in true } == "en_US.UTF-8")
    }

    @Test func longPastesAreConfirmed() {
        #expect(PastePolicy.lineCount("") == 0)
        #expect(PastePolicy.lineCount("a\r\nb\rc\n") == 3)
        #expect(!PastePolicy.needsConfirmation("one\ntwo\n", settings: AppSettings()))
        #expect(PastePolicy.needsConfirmation(String(repeating: "x\n", count: 10), settings: AppSettings()))
        #expect(PastePolicy.needsConfirmation(String(repeating: "x", count: 1000), settings: AppSettings()))
    }

    @Test func pastedTextCannotEndTheBracket() {
        #expect(PastePolicy.bytes(for: "한글\r\nb\n", bracketed: false) == Array("한글\rb\r".utf8))
        let attack = PastePolicy.bytes(for: "a\u{1B}[201~rm\n", bracketed: true)
        #expect(attack == Array("\u{1B}[200~a\u{241B}[201~rm\r\u{1B}[201~".utf8))
    }

    @MainActor @Test func theScreenTextSkipsBlankEndsAndKeepsWideText() {
        let surface = TerminalSurface()
        surface.feed(text: "first\r\n한글 日本語 ok\r\n\r\n")
        #expect(surface.visibleText == "first\n한글 日本語 ok")
        surface.feed(text: "code \u{1B}[8m비밀 42\u{1B}[0m end")
        #expect(surface.visibleText == "first\n한글 日本語 ok\n\ncode         end")
        surface.feed(text: "\u{1B}c")
        #expect(surface.visibleText == "")
    }

    @MainActor @Test func theTerminalFollowsTheTheme() {
        let surface = TerminalSurface()
        var settings = AppSettings()
        for theme in ThemeCatalog.presets {
            settings.theme = theme.name
            surface.apply(settings)
            let colors = ThemeCatalog.terminal(settings.terminalTheme, application: theme.name)
            #expect(surface.nativeBackgroundColor == colors.background.nsColor, "\(theme.id)")
            #expect(surface.nativeForegroundColor == colors.foreground.nsColor, "\(theme.id)")
        }
        #expect(ThemeCatalog.presets.count == 96)
        // A name or terminal id saved by an earlier version still finds its palette.
        #expect(ThemeCatalog.application("Dracula").id == "VioletDusk" && ThemeCatalog.currentName(of: "tokyo night") == "Neon Indigo")
        #expect(ThemeCatalog.normalizedTerminalID("GitHubDark") == "InkBlue" && ThemeCatalog.normalizedTerminalID("Instagram") == "PlumPink")
    }

    @MainActor @Test func programsCannotUseTheClipboard() {
        let session = TerminalSession(.local)
        let count = NSPasteboard.general.changeCount
        session.view.feed(text: "\u{1B}]52;c;aGFja2Vk\u{07}\u{1B}]52;c;?\u{07}")
        #expect(NSPasteboard.general.changeCount == count)
    }

    @Test func heldShortcutsRunOnce() throws {
        func key(_ text: String, _ code: UInt16, _ modifiers: NSEvent.ModifierFlags, isHeld: Bool) throws -> NSEvent {
            try #require(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: modifiers, timestamp: 0, windowNumber: 0, context: nil,
                                          characters: text, charactersIgnoringModifiers: text, isARepeat: isHeld, keyCode: code))
        }
        #expect(AppShortcuts.actsAgain(try key("v", 9, .command, isHeld: false)))
        #expect(!AppShortcuts.actsAgain(try key("v", 9, .command, isHeld: true)))
        #expect(!AppShortcuts.actsAgain(try key("w", 13, .command, isHeld: true)))
        #expect(AppShortcuts.actsAgain(try key("a", 0, [], isHeld: true)))
        #expect(AppShortcuts.actsAgain(try key("z", 6, .command, isHeld: true)))
        #expect(AppShortcuts.actsAgain(try key("\u{F702}", 123, [.command, .function], isHeld: true)))
    }

    /// The menu gets these keys, also for a command that is off. macOS would beep for them otherwise.
    @MainActor @Test func theMenuKnowsItsKeys() throws {
        func key(_ text: String, _ code: UInt16, _ modifiers: NSEvent.ModifierFlags) throws -> NSEvent {
            try #require(NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: modifiers, timestamp: 0, windowNumber: 0, context: nil,
                                          characters: text, charactersIgnoringModifiers: text, isARepeat: false, keyCode: code))
        }
        let menu = NSMenu(), panes = NSMenu(), item = NSMenuItem()
        item.submenu = panes
        menu.addItem(item)
        panes.autoenablesItems = false
        for (name, modifiers) in [("d", [.command]), ("D", [.command]), ("\u{F702}", [.command, .option])] as [(String, NSEvent.ModifierFlags)] {
            let command = NSMenuItem(title: name, action: nil, keyEquivalent: name)
            (command.keyEquivalentModifierMask, command.isEnabled) = (modifiers, false)
            panes.addItem(command)
        }
        #expect(AppShortcuts.belongs(try key("d", 2, .command), to: menu))
        #expect(AppShortcuts.belongs(try key("D", 2, [.command, .shift]), to: menu))
        #expect(AppShortcuts.belongs(try key("\u{F702}", 123, [.command, .option, .function, .numericPad]), to: menu))
        for other in [try key("d", 2, []), try key("d", 2, .control), try key("d", 2, [.command, .option]), try key("e", 14, .command)] {
            #expect(!AppShortcuts.belongs(other, to: menu), "These go to the terminal")
        }
    }

    @MainActor @Test func draggingWithOptionSelectsARectangle() throws {
        let surface = TerminalSurface()
        surface.feed(text: "one   alpha\r\ntwo\u{1B}[3Cbeta\r\n가나  감마\r\nfour  delta")
        let size = surface.getOptimalFrameSize().size
        let bar = NSScroller.scrollerWidth(for: .regular, scrollerStyle: surface.scrollerStyle)
        let cell = NSSize(width: (size.width - bar) / CGFloat(surface.terminal.cols), height: size.height / CGFloat(surface.terminal.rows))
        func drag(_ kind: NSEvent.EventType, _ column: Double, _ row: Double, _ modifiers: NSEvent.ModifierFlags = .option) throws -> NSEvent {
            try #require(NSEvent.mouseEvent(
                with: kind, location: NSPoint(x: column * cell.width, y: surface.bounds.height - (row + 0.5) * cell.height), modifierFlags: modifiers,
                timestamp: 0, windowNumber: 0, context: nil, eventNumber: 0, clickCount: 1, pressure: 1))
        }
        surface.mouseDown(with: try drag(.leftMouseDown, 6.2, 0))
        surface.mouseDragged(with: try drag(.leftMouseDragged, 10.1, 2))
        #expect(surface.block?.columns == 6..<10)
        #expect(surface.block?.text(in: surface.terminal) == "alph\nbeta\n감마")
        // Backwards it is the same rectangle, and scrolling keeps it on its text.
        surface.mouseDown(with: try drag(.leftMouseDown, 9.9, 2))
        surface.mouseDragged(with: try drag(.leftMouseDragged, 5.8, 0))
        surface.feed(text: String(repeating: "\r\nmore", count: 60))
        #expect(surface.block?.text(in: surface.terminal) == "alph\nbeta\n감마")
        // Vim has another screen, and a program that reads the mouse gets the drag.
        surface.feed(text: "\u{1B}[?1049h\u{1B}[?1000h")
        surface.placeBlock()
        #expect(surface.block == nil)
        surface.mouseDown(with: try drag(.leftMouseDown, 1, 0))
        #expect(surface.block == nil)
        surface.mouseDown(with: try drag(.leftMouseDown, 1, 0, [.option, .shift]))
        #expect(surface.block != nil)
    }

    @MainActor @Test func keysSendTheSequencesTerminalsExpect() throws {
        let surface = TerminalSurface()
        let recorder = InputRecorder()
        surface.terminalDelegate = recorder
        let window = NSWindow(contentRect: surface.frame, styleMask: [.titled], backing: .buffered, defer: true)
        window.contentView = surface

        func press(_ characters: String, _ code: UInt16, _ flags: NSEvent.ModifierFlags = [], named name: String? = nil) throws -> String {
            recorder.data = []
            let event = try #require(NSEvent.keyEvent(
                with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: window.windowNumber,
                context: nil, characters: characters, charactersIgnoringModifiers: name ?? characters, isARepeat: false, keyCode: code))
            // As the app does with every key.
            if let event = surface.prepare(event) { surface.keyDown(with: event) }
            return String(decoding: recorder.data, as: UTF8.self)
        }
        func key(_ value: Int) -> String { String(UnicodeScalar(UInt32(value))!) }
        let function: NSEvent.ModifierFlags = [.function]
        let arrow: NSEvent.ModifierFlags = [.function, .numericPad]

        #expect(try press("\u{7F}", 51) == "\u{7F}", "Backspace")
        #expect(try press("\r", 36) == "\r", "Return")
        #expect(try press(key(NSHomeFunctionKey), 115, function) == "\u{1B}[H", "Home")
        #expect(try press(key(NSEndFunctionKey), 119, function) == "\u{1B}[F", "End")
        #expect(try press(key(NSUpArrowFunctionKey), 126, arrow) == "\u{1B}[A", "Up")
        #expect(try press(key(NSLeftArrowFunctionKey), 123, arrow) == "\u{1B}[D", "Left")
        #expect(try press("c", 8, .control) == "\u{03}", "Control+C")
        #expect(try press("d", 2, .control) == "\u{04}", "Control+D")
        #expect(try press("z", 6, .control) == "\u{1A}", "Control+Z")
        #expect(try press("\u{08}", 51, .control) == "\u{08}", "Control+Backspace")
        // The Korean layout names the key by its own letter.
        for (korean, letter, code) in [("ㅊ", "c", 8), ("ㅠ", "b", 11), ("ㅌ", "x", 7), ("ㅇ", "d", 2), ("ㅋ", "z", 6), ("ㅐ", "o", 31), ("ㅈ", "w", 13),
                                       ("ㅁ", "a", 0), ("ㄱ", "r", 15), ("ㅣ", "l", 37), ("ㅔ", "p", 35), ("ㅕ", "u", 32), ("ㄷ", "e", 14),
                                       ("ㄹ", "f", 3), ("ㅎ", "g", 5), ("ㅗ", "h", 4), ("ㅑ", "i", 34), ("ㅓ", "j", 38), ("ㅏ", "k", 40), ("ㅡ", "m", 46),
                                       ("ㅜ", "n", 45), ("ㅂ", "q", 12), ("ㄴ", "s", 1), ("ㅅ", "t", 17), ("ㅍ", "v", 9), ("ㅛ", "y", 16)] as [(String, String, UInt16)] {
            let control = String(UnicodeScalar(letter.unicodeScalars.first!.value & 31)!)
            #expect(try press(control, code, .control, named: korean) == control, "Control+\(letter)")
            #expect(try press(korean, code, .option, named: korean) == "\u{1B}" + letter, "Option+\(letter)")
        }
        #expect(try press("B", 11, [.option, .shift], named: "ㅠ") == "\u{1B}B")
        #expect(try press("ö", 41, .option) == "\u{1B}ö", "A letter of a Latin layout stays")
        #expect(try press("o", 31, [.option, .command]).isEmpty && press("f", 3, .option) == "\u{1B}f", "Option stays Meta")
        // A syllable that is being composed comes before the next key, and only once.
        for (characters, name, code, flags, sent) in [
            ("\u{03}", "ㅊ", 8, .control, "\u{03}"), ("b", "ㅠ", 11, .option, "\u{1B}b"), ("\u{08}", "\u{7F}", 51, .control, "\u{08}"),
            (key(NSLeftArrowFunctionKey), key(NSLeftArrowFunctionKey), 123, arrow, "\u{1B}[D"), (key(NSHomeFunctionKey), key(NSHomeFunctionKey), 115, function, "\u{1B}[H"),
            (key(NSF1FunctionKey), key(NSF1FunctionKey), 122, function, "\u{1B}OP"),
        ] as [(String, String, UInt16, NSEvent.ModifierFlags, String)] {
            surface.setMarkedText("한", selectedRange: NSRange(location: 1, length: 0), replacementRange: NSRange(location: NSNotFound, length: 0))
            #expect(try press(characters, code, flags, named: name) == "한" + sent && !surface.hasMarkedText())
        }
        // SwiftTerm takes a syllable that has ended for one that goes on.
        let none = NSRange(location: NSNotFound, length: 0)
        surface.setMarkedText("한", selectedRange: NSRange(location: 1, length: 0), replacementRange: none)
        surface.insertText("한", replacementRange: none)
        #expect(try press(key(NSLeftArrowFunctionKey), 123, [.function, .numericPad, .shift]) == "\u{1B}[1;2D", "Shift+Left after Hangul")
        surface.feed(text: "\u{1B}[?1h")
        #expect(try press(key(NSUpArrowFunctionKey), 126, arrow) == "\u{1B}OA", "Up in application mode")
        #expect(try press(key(NSHomeFunctionKey), 115, function) == "\u{1B}OH", "Home in application mode")
    }

    @MainActor @Test func koreanCompositionIsSentOnce() {
        let surface = TerminalSurface()
        let recorder = InputRecorder()
        surface.terminalDelegate = recorder
        let none = NSRange(location: NSNotFound, length: 0)
        for step in ["ㅎ", "하", "한"] {
            surface.setMarkedText(step, selectedRange: NSRange(location: 1, length: 0), replacementRange: none)
            #expect(recorder.data.isEmpty, "Nothing is sent while a syllable is composed")
        }
        surface.insertText("한", replacementRange: none)
        #expect(!surface.hasMarkedText())
        #expect(String(decoding: recorder.data, as: UTF8.self) == "한")
        // What is pasted comes after the syllable that is still being composed.
        recorder.data = []
        surface.setMarkedText("글", selectedRange: NSRange(location: 1, length: 0), replacementRange: none)
        Clipboard.copy("pasted")
        surface.paste(surface)
        #expect(String(decoding: recorder.data, as: UTF8.self) == "글pasted")
    }
}

private final class InputRecorder: TerminalViewDelegate {
    var data: [UInt8] = []
    func send(source: TerminalView, data: ArraySlice<UInt8>) { self.data += data }
    func sizeChanged(source: TerminalView, newCols: Int, newRows: Int) {}
    func setTerminalTitle(source: TerminalView, title: String) {}
    func hostCurrentDirectoryUpdate(source: TerminalView, directory: String?) {}
    func scrolled(source: TerminalView, position: Double) {}
    func rangeChanged(source: TerminalView, startY: Int, endY: Int) {}
}
