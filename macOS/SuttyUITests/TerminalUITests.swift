import XCTest

/// The real app, window, keyboard and clipboard. It reads the screen with the app's own copy
/// button, so these tests replace the clipboard's text.
final class TerminalUITests: XCTestCase {
    private let app = XCUIApplication()

    override func setUp() {
        continueAfterFailure = true
        app.launchArguments = ["-AppleLanguages", "(en)", "-ApplePersistenceIgnoreState", "YES"]
        app.launch()
        XCTAssertTrue(app.windows.firstMatch.waitForExistence(timeout: 20))
        expectScreen("the shell is ready", after: "printf 'up=%s\\n' $((10+1))\r", "up=11")
    }

    override func tearDown() { app.terminate() }

    func testTypingControlKeysAndColors() {
        app.typeText("sleep 600\r")
        app.typeKey("c", modifierFlags: .control)
        expectScreen("Control+C interrupts", after: "printf 'after=%s\\n' $((50+5))\r", "after=55")

        // A cooked terminal answers Control+T with the load average.
        app.typeText("cat\r")
        app.typeKey("t", modifierFlags: .control)
        expectScreen("Control+T belongs to the shell", "load:")
        app.typeKey("d", modifierFlags: .control)

        app.typeText("echo aXb")
        app.typeKey(.delete, modifierFlags: [])
        app.typeKey(.delete, modifierFlags: [])
        app.typeText("c")
        app.typeKey(.home, modifierFlags: [])
        app.typeText(": ")
        app.typeKey(.end, modifierFlags: [])
        app.typeText("; printf 'line=%s\\n' $((20+2))\r")
        expectScreen("Backspace, Home and End edit the line", ": echo ac; printf")

        app.typeText("clear; for i in 1 2 3 4 5 6 7; do printf \"\\e[3${i}m16-color \\e[38;5;$((i*30))m256-color "
            + "\\e[38;2;$((i*35));120;200mTrueColor\\e[0m\\n\"; done; printf 'done=%s\\n' $((70+7))\r")
        expectScreen("colors are drawn", "done=77")
        keepPicture("Terminal")
    }

    func testClipboardAndSearchStayApart() {
        copy("printf '%s=%s\\n' 한글 $((60+6))")
        app.typeKey("v", modifierFlags: .command)
        expectScreen("Command+V pastes", "한글 $((60+6))")
        app.typeText("\r")
        expectScreen("Korean output is decoded", "한글=66")

        app.typeKey("a", modifierFlags: .command)
        copy("before")
        app.typeKey("c", modifierFlags: .command)
        XCTAssertTrue(wait { self.clipboard.contains("한글=66") }, "Command+C copies the selection")

        // Text pasted while searching must not run in the shell.
        app.typeText("clear\r")
        copy("touch-nothing\r")
        app.typeKey("f", modifierFlags: .command)
        app.typeKey("v", modifierFlags: .command)
        app.typeKey(.escape, modifierFlags: [])
        app.typeText("printf 'next=%s\\n' $((30+3))\r")
        expectScreen("the terminal has the keyboard again", "next=33")
        XCTAssertFalse(screen().contains("touch-nothing"), "The search text did not reach the shell")
    }

    func testLongPasteAsksFirst() {
        let text = String(repeating: "echo pasted\n", count: 12)
        for (key, name) in [(XCUIKeyboardKey.return, "Return"), (.escape, "Escape")] {
            copy(text)
            app.typeKey("v", modifierFlags: .command)
            XCTAssertTrue(app.sheets.buttons["Paste"].waitForExistence(timeout: 5))
            app.typeKey(key, modifierFlags: [])
            if !app.sheets.firstMatch.waitForNonExistence(timeout: 5) {
                XCTFail("\(name) does not cancel")
                app.sheets.buttons["Cancel"].click()
            }
        }
        expectScreen("nothing was pasted", after: "printf 'count=%s\\n' $((1+1))\r", "count=2")
        XCTAssertFalse(screen().contains("pasted"))

        copy(text)
        app.typeKey("v", modifierFlags: .command)
        app.sheets.buttons["Paste"].click()
        expectScreen("a confirmed paste runs", "echo pasted\npasted")
    }

    func testDarkAppearance() {
        app.terminate()
        app.launchArguments += ["-AppleInterfaceStyle", "Dark"]
        app.launch()
        expectScreen("the shell is ready", after: "printf '\\e[31mred \\e[32mgreen \\e[0m%s\\n' $((40+4))\r", "red green 44")
        keepPicture("Dark")
    }

    func testVimResizeAndRestart() {
        app.typeText("vim -u NONE -N\r")
        expectScreen("Vim opens", "VIM - Vi IMproved")
        app.typeText(":q!\r")
        expectScreen("leaving Vim restores the screen", "up=11")

        app.typeText("exit\r")
        let restart = app.windows.firstMatch.buttons["Restart Shell"]
        XCTAssertTrue(restart.waitForExistence(timeout: 10), "The end of the shell is shown")
        restart.click()
        app.typeKey("r", modifierFlags: .command)
        app.typeKey("r", modifierFlags: .command)
        XCTAssertTrue(restart.waitForNonExistence(timeout: 10))
        app.groups.firstMatch.click()
        expectScreen("a new shell works", after: "printf 'again=%s\\n' $((5*5))\r", "again=25")
    }

    func testLaunchPerformance() {
        measure(metrics: [XCTApplicationLaunchMetric()]) { XCUIApplication().launch() }
    }

    private var clipboard: String { NSPasteboard.general.string(forType: .string) ?? "" }

    private func copy(_ text: String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }

    private func screen() -> String {
        copy("")
        app.buttons["copyScreen"].click()
        _ = wait(seconds: 1) { !self.clipboard.isEmpty }
        return clipboard
    }

    private func expectScreen(_ what: String, after input: String? = nil, _ expected: String) {
        if let input { app.typeText(input) }
        var last = ""
        for _ in 0..<20 {
            last = screen()
            if last.contains(expected) { return }
            Thread.sleep(forTimeInterval: 0.5)
        }
        keepPicture("Failure")
        XCTFail("\(what): the screen shows no \(expected)\n\(last)")
    }

    private func wait(seconds: Double = 10, for condition: () -> Bool) -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            if condition() { return true }
            Thread.sleep(forTimeInterval: 0.1)
        }
        return condition()
    }

    private func keepPicture(_ name: String) {
        let picture = XCTAttachment(screenshot: app.windows.firstMatch.screenshot())
        picture.name = name
        picture.lifetime = .keepAlways
        add(picture)
    }
}
