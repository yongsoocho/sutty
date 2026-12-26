import SwiftTerm
import SwiftUI
import XCTest
@testable import Sutty

final class PolicyTests: XCTestCase {
    func testOnlyListedShellsStart() {
        let listed = "# comment\n/bin/bash\n/bin/zsh\n/opt/homebrew/bin/fish\n"
        func shell(_ preferred: String?, exists: Bool = true) -> String {
            ShellConfiguration.shell(preferred: preferred, listed: listed) { _ in exists }
        }
        XCTAssertEqual(shell("/opt/homebrew/bin/fish"), "/opt/homebrew/bin/fish")
        XCTAssertEqual(shell("/tmp/other"), "/bin/zsh")
        XCTAssertEqual(shell("bash"), "/bin/zsh")
        XCTAssertEqual(shell("/bin/bash", exists: false), "/bin/zsh")
        XCTAssertEqual(shell(nil), "/bin/zsh")
    }

    func testEnvironmentHasAnExistingUTF8Locale() {
        func environment(_ inherited: [String: String], exists: Bool) -> [String: String] {
            ShellConfiguration.environment(inherited: inherited, shell: "/bin/zsh", language: "ko_KR") { _ in exists }
        }
        XCTAssertEqual(environment([:], exists: true)["LANG"], "ko_KR.UTF-8")
        XCTAssertEqual(environment([:], exists: false)["LANG"], "en_US.UTF-8")
        XCTAssertEqual(environment(["LANG": "ja_JP.UTF-8"], exists: true)["LANG"], "ja_JP.UTF-8")
        XCTAssertNil(environment(["LINES": "3"], exists: true)["LINES"])
        XCTAssertEqual(ShellConfiguration.locale(for: "../x") { _ in true }, "en_US.UTF-8")
        XCTAssertEqual(ShellConfiguration.locale(for: "en_US@rg=krzzzz") { _ in true }, "en_US.UTF-8")
    }

    func testLongPastesAreConfirmed() {
        XCTAssertEqual(PastePolicy.lineCount(""), 0)
        XCTAssertEqual(PastePolicy.lineCount("a\r\nb\rc\n"), 3)
        XCTAssertFalse(PastePolicy.needsConfirmation("one\ntwo\n"))
        XCTAssertTrue(PastePolicy.needsConfirmation(String(repeating: "x\n", count: 10)))
        XCTAssertTrue(PastePolicy.needsConfirmation(String(repeating: "x", count: 1000)))
    }

    func testPastedTextCannotEndTheBracket() {
        XCTAssertEqual(PastePolicy.bytes(for: "한글\r\nb\n", bracketed: false), Array("한글\rb\r".utf8))
        let attack = PastePolicy.bytes(for: "a\u{1B}[201~rm\n", bracketed: true)
        XCTAssertEqual(attack, Array("\u{1B}[200~a\u{241B}[201~rm\r\u{1B}[201~".utf8))
    }

    @MainActor
    func testTheScreenTextSkipsBlankEndsAndKeepsWideText() {
        let surface = TerminalSurface()
        surface.feed(text: "first\r\n한글 日本語 ok\r\n\r\n")
        XCTAssertEqual(surface.visibleText, "first\n한글 日本語 ok")
        surface.feed(text: "\u{1B}c")
        XCTAssertEqual(surface.visibleText, "")
    }

    @MainActor
    func testTheTerminalFollowsTheAppearance() throws {
        let surface = TerminalSurface()
        for (name, theme) in [(NSAppearance.Name.darkAqua, Theme.dark), (.aqua, Theme.light)] {
            surface.appearance = NSAppearance(named: name)
            surface.viewDidChangeEffectiveAppearance()
            XCTAssertEqual(surface.nativeBackgroundColor, NSColor(rgb: theme.background))
            XCTAssertEqual(surface.nativeForegroundColor, NSColor(rgb: theme.foreground))
        }
    }

    /// Draws the whole main view, because a test cannot switch the system's appearance.
    @MainActor
    func testTheMainViewIsDrawnInBothAppearances() async throws {
        for (name, theme) in [(NSAppearance.Name.darkAqua, Theme.dark), (.aqua, Theme.light)] {
            let workspace = Workspace()
            let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 900, height: 560),
                                  styleMask: [.titled], backing: .buffered, defer: false)
            window.isReleasedWhenClosed = false
            window.appearance = NSAppearance(named: name)
            let content = NSHostingView(rootView: MainView(workspace: workspace))
            window.contentView = content
            window.orderFront(nil)
            try await Task.sleep(for: .seconds(2))

            let bitmap = try XCTUnwrap(content.bitmapImageRepForCachingDisplay(in: content.bounds))
            content.cacheDisplay(in: content.bounds, to: bitmap)
            let picture = XCTAttachment(data: try XCTUnwrap(bitmap.representation(using: .png, properties: [:])),
                                        uniformTypeIdentifier: "public.png")
            picture.name = name == .aqua ? "Light" : "Dark"
            picture.lifetime = .keepAlways
            add(picture)

            func expect(_ color: UInt32, _ found: NSColor?, _ part: String) throws {
                let drawn = try XCTUnwrap(found?.usingColorSpace(.sRGB))
                XCTAssertEqual(drawn.alphaComponent, 1, accuracy: 0.01, part)
                let wanted = NSColor(rgb: color)
                for (a, b) in [(drawn.redComponent, wanted.redComponent), (drawn.greenComponent, wanted.greenComponent),
                               (drawn.blueComponent, wanted.blueComponent)] {
                    XCTAssertEqual(a, b, accuracy: 0.03, "\(part) in \(picture.name ?? "")")
                }
            }
            try expect(theme.rail, bitmap.colorAt(x: bitmap.pixelsWide / 33, y: bitmap.pixelsHigh * 3 / 5), "The rail")
            // SwiftTerm leaves its background to the layer, which a drawn picture does not contain.
            let layer = try XCTUnwrap(workspace.activeSession?.view.layer?.backgroundColor)
            try expect(theme.background, NSColor(cgColor: layer), "The terminal")
            await workspace.closeAll()
            window.close()
        }
    }

    @MainActor
    func testProgramsCannotUseTheClipboard() {
        let session = TerminalSession(.local)
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString("mine", forType: .string)
        session.view.feed(text: "\u{1B}]52;c;aGFja2Vk\u{07}\u{1B}]52;c;?\u{07}")
        XCTAssertEqual(NSPasteboard.general.string(forType: .string), "mine")
    }

    @MainActor
    func testKeysSendTheSequencesTerminalsExpect() throws {
        let surface = TerminalSurface()
        let recorder = InputRecorder()
        surface.terminalDelegate = recorder
        let window = NSWindow(contentRect: surface.frame, styleMask: [.titled], backing: .buffered, defer: true)
        window.contentView = surface

        func press(_ characters: String, _ code: UInt16, _ flags: NSEvent.ModifierFlags = []) throws -> String {
            recorder.data = []
            surface.keyDown(with: try XCTUnwrap(NSEvent.keyEvent(
                with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: window.windowNumber,
                context: nil, characters: characters, charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code)))
            return String(decoding: recorder.data, as: UTF8.self)
        }
        func key(_ value: Int) -> String { String(UnicodeScalar(UInt32(value))!) }
        let function: NSEvent.ModifierFlags = [.function]
        let arrow: NSEvent.ModifierFlags = [.function, .numericPad]

        XCTAssertEqual(try press("\u{7F}", 51), "\u{7F}", "Backspace")
        XCTAssertEqual(try press("\r", 36), "\r", "Return")
        XCTAssertEqual(try press(key(NSHomeFunctionKey), 115, function), "\u{1B}[H", "Home")
        XCTAssertEqual(try press(key(NSEndFunctionKey), 119, function), "\u{1B}[F", "End")
        XCTAssertEqual(try press(key(NSUpArrowFunctionKey), 126, arrow), "\u{1B}[A", "Up")
        XCTAssertEqual(try press(key(NSLeftArrowFunctionKey), 123, arrow), "\u{1B}[D", "Left")
        XCTAssertEqual(try press("c", 8, .control), "\u{03}", "Control+C")
        XCTAssertEqual(try press("d", 2, .control), "\u{04}", "Control+D")
        XCTAssertEqual(try press("z", 6, .control), "\u{1A}", "Control+Z")
        surface.feed(text: "\u{1B}[?1h")
        XCTAssertEqual(try press(key(NSUpArrowFunctionKey), 126, arrow), "\u{1B}OA", "Up in application mode")
        XCTAssertEqual(try press(key(NSHomeFunctionKey), 115, function), "\u{1B}OH", "Home in application mode")
    }

    @MainActor
    func testKoreanCompositionIsSentOnce() {
        let surface = TerminalSurface()
        let recorder = InputRecorder()
        surface.terminalDelegate = recorder
        let none = NSRange(location: NSNotFound, length: 0)
        for step in ["ㅎ", "하", "한"] {
            surface.setMarkedText(step, selectedRange: NSRange(location: 1, length: 0), replacementRange: none)
            XCTAssertTrue(recorder.data.isEmpty, "Nothing is sent while a syllable is composed")
        }
        surface.insertText("한", replacementRange: none)
        XCTAssertFalse(surface.hasMarkedText())
        XCTAssertEqual(String(decoding: recorder.data, as: UTF8.self), "한")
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
