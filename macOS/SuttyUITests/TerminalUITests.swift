import XCTest

extension XCUIApplication {
    /// Starts with a data folder of its own, in English and with the terminal alone in the window.
    func launchForTest(_ settings: String = "", panel: Bool = false) throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("sutty-ui-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try Data(#"{"Language":"en","RightPanelOpen":\#(panel),"RestoreWorkspaceOnStartup":false,"AutoCloseDisconnectedTabs":true\#(settings)}"#.utf8)
            .write(to: folder.appendingPathComponent("settings.json"))
        launchEnvironment["SUTTY_DATA"] = folder.path
        launchArguments = ["-AppleLanguages", "(en)", "-ApplePersistenceIgnoreState", "YES"]
        launch()
        XCTAssertTrue(windows.firstMatch.waitForExistence(timeout: 20))
    }

    func openLocalShell() {
        menuBars.menuBarItems["File"].click()
        menuItems["New Local Shell"].click()
    }
}

/// The real app, window, keyboard and clipboard. It reads the screen with the app's own copy
/// button, so these tests replace the clipboard's text.
final class TerminalUITests: XCTestCase {
    private let app = XCUIApplication()

    override func setUpWithError() throws {
        continueAfterFailure = true
        try app.launchForTest()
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
            XCTAssertTrue(app.buttons["Yes"].waitForExistence(timeout: 5))
            app.typeKey(key, modifierFlags: [])
            if !app.buttons["Yes"].waitForNonExistence(timeout: 5) {
                XCTFail("\(name) does not cancel")
                app.buttons["No"].click()
            }
        }
        expectScreen("nothing was pasted", after: "printf 'count=%s\\n' $((1+1))\r", "count=2")
        XCTAssertFalse(screen().contains("pasted"))

        copy(text)
        app.typeKey("v", modifierFlags: .command)
        app.buttons["Yes"].click()
        expectScreen("a confirmed paste runs", "echo pasted\npasted")
    }

    /// The first screen of a new user has the panel open.
    func testStartingWithThePanelLeavesACleanScreen() throws {
        app.terminate()
        app.launchEnvironment["SHELL"] = "/bin/zsh"
        try app.launchForTest(panel: true)
        // The form in the panel has the keyboard, so nothing is typed here.
        XCTAssertTrue(wait { !self.screen().isEmpty }, "The shell is ready")
        let first = screen().split(separator: "\n", omittingEmptySubsequences: false).first.map(String.init) ?? ""
        XCTAssertNotEqual(first.trimmingCharacters(in: .whitespaces), "%", "The mark for a missing line end")
        keepPicture("Start with the panel")
    }

    /// Commands that are off do nothing, and the ones after them still work.
    func testCommandsThatAreOff() {
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        app.typeKey("j", modifierFlags: [.command, .shift])
        app.typeKey("9", modifierFlags: .command)
        app.typeKey("5", modifierFlags: .command)
        expectScreen("the terminal still has the keyboard", after: "printf 'off=%s\\n' $((3*3))\r", "off=9")
        app.typeKey("d", modifierFlags: .command)
        XCTAssertTrue(app.buttons["Remove split"].waitForExistence(timeout: 5), "A command that is on works once")
        XCTAssertEqual(app.buttons.matching(identifier: "splitMenu").count, 2)
    }

    func testVimAndTheEndOfAShell() {
        app.typeText("vim -u NONE -N\r")
        expectScreen("Vim opens", "VIM - Vi IMproved")
        app.typeText(":q!\r")
        expectScreen("leaving Vim restores the screen", "up=11")

        // The tab of an ended shell closes. Without a tab, Home opens to start the next one.
        app.typeText("exit\r")
        XCTAssertTrue(wait { self.app.descendants(matching: .any).matching(identifier: "tab").count == 0 }, "The tab closes")
        XCTAssertTrue(app.textFields["form.host"].waitForExistence(timeout: 5), "Home opens")
        app.openLocalShell()
        XCTAssertTrue(app.buttons["copyScreen"].waitForExistence(timeout: 10))
        XCTAssertFalse(screen().contains("up=11"))
        expectScreen("a new shell works", after: "printf 'new=%s\\n' $((6*6))\r", "new=36")
    }

    /// Without that choice the window stays, shows Home and opens no shell that nobody asked for.
    func testClosingTheLastTabKeepsTheWindow() {
        app.typeKey("w", modifierFlags: .command)
        XCTAssertTrue(app.textFields["form.host"].waitForExistence(timeout: 5), "Home opens")
        Thread.sleep(forTimeInterval: 2)
        XCTAssertEqual(app.descendants(matching: .any).matching(identifier: "tab").count, 0)
        XCTAssertEqual(app.state, .runningForeground)
    }

    /// With a split only the last tab of all panes counts.
    func testATabInAnotherPaneKeepsTheApp() throws {
        app.terminate()
        try app.launchForTest(#","CloseApplicationWithLastSession":true"#)
        expectScreen("the shell is ready", after: "printf 'up=%s\\n' $((10+1))\r", "up=11")
        app.typeKey("d", modifierFlags: .command)
        XCTAssertTrue(app.buttons["Remove split"].waitForExistence(timeout: 5))
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        app.openLocalShell()
        XCTAssertTrue(wait { self.app.buttons.matching(identifier: "copyScreen").count == 2 })
        app.typeKey("w", modifierFlags: .command)
        XCTAssertTrue(wait { self.app.buttons.matching(identifier: "copyScreen").count == 1 })
        XCTAssertEqual(app.state, .runningForeground)
        app.typeKey("w", modifierFlags: .command)
        XCTAssertTrue(app.wait(for: .notRunning, timeout: 15))
    }

    /// Closing the last tab, by leaving the shell or with ⌘W, ends the app when the user chose so. It once waited for itself.
    func testTheLastTabEndsTheApp() throws {
        for (way, close) in [("exit", { self.app.typeText("exit\r") }), ("Command+W", { self.app.typeKey("w", modifierFlags: .command) })] {
            app.terminate()
            try app.launchForTest(#","CloseApplicationWithLastSession":true"#)
            expectScreen("the shell is ready", after: "printf 'up=%s\\n' $((10+1))\r", "up=11")
            close()
            XCTAssertTrue(app.wait(for: .notRunning, timeout: 15), way)
        }
    }

    func testTabsAndPanes() {
        app.typeText("printf 'first=%s\\n' $((1+0))\r")
        expectScreen("the first tab answers", "first=1")
        app.typeKey("t", modifierFlags: .command)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Local shell'")).firstMatch.click()
        XCTAssertTrue(wait { self.app.descendants(matching: .any).matching(identifier: "tab").count == 2 })
        expectScreen("a second tab opens", after: "printf 'second=%s\\n' $((1+1))\r", "second=2")
        XCTAssertFalse(screen().contains("first="))
        app.typeKey("1", modifierFlags: .command)
        expectScreen("Command+1 shows the first tab", "first=1")
        app.typeKey("w", modifierFlags: .command)
        expectScreen("Command+W closes only this tab", "second=2")

        app.typeKey("d", modifierFlags: .command)
        XCTAssertTrue(app.buttons["Remove split"].waitForExistence(timeout: 5), "A split adds an empty pane")
        // The pane in use stays in use, so go to the new one first.
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        app.openLocalShell()
        XCTAssertTrue(wait { self.app.buttons.matching(identifier: "copyScreen").count == 2 })
        Thread.sleep(forTimeInterval: 2)
        app.typeText("printf 'right=%s\\n' $((4+4))\r")
        app.typeKey(.leftArrow, modifierFlags: [.command, .option])
        app.typeText("printf 'left=%s\\n' $((5+5))\r")
        Thread.sleep(forTimeInterval: 1)
        let screens = app.buttons.matching(identifier: "copyScreen").allElementsBoundByIndex
            .sorted { $0.frame.minX < $1.frame.minX }.map { button -> String in
                copy("")
                button.click()
                _ = wait(seconds: 2) { !self.clipboard.isEmpty }
                return clipboard
            }
        XCTAssertTrue(screens[0].contains("left=10") && !screens[0].contains("right="), screens[0])
        XCTAssertTrue(screens[1].contains("right=8") && !screens[1].contains("left="), screens[1])
        keepPicture("Panes")
        app.typeKey("j", modifierFlags: [.command, .shift])
        XCTAssertTrue(wait { self.app.buttons.matching(identifier: "copyScreen").count == 1 }, "Joining keeps both tabs in one pane")
        XCTAssertEqual(app.descendants(matching: .any).matching(identifier: "tab").count, 2)
    }

    /// The workflow starts a server and names it in SUTTY_TEST_SSH: port, user and key file.
    func testConnectingWithTheForm() throws {
        let values = (ProcessInfo.processInfo.environment["SUTTY_TEST_SSH"] ?? "").split(separator: " ").map(String.init)
        try XCTSkipUnless(values.count == 3, "NOT TESTED: SUTTY_TEST_SSH names no server")
        app.typeKey("n", modifierFlags: .command)
        func fill(_ field: String, _ text: String) {
            let element = app.textFields[field]
            XCTAssertTrue(element.waitForExistence(timeout: 5), field)
            element.click()
            app.typeKey("a", modifierFlags: .command)
            element.typeText(text)
        }
        fill("form.host", "127.0.0.1")
        fill("form.port", values[0])
        fill("form.user", values[1])
        app.buttons["Private key"].click()
        fill("form.keyPath", values[2])
        keepPicture("Form")
        app.buttons["form.connect"].click()

        let trust = app.buttons["Trust and save"]
        XCTAssertTrue(trust.waitForExistence(timeout: 20), "The host key is asked for")
        keepPicture("HostKey")
        trust.click()
        XCTAssertTrue(trust.waitForNonExistence(timeout: 10))
        let later = app.buttons["Not now"]
        XCTAssertTrue(later.waitForExistence(timeout: 10), "Saving the host is offered")
        later.click()
        // Type directly after dismissal. Clicking the terminal would hide a focus regression.
        XCTAssertTrue(later.waitForNonExistence(timeout: 10))
        expectScreen("the remote shell answers", after: "printf 'ssh=%s,%s\\n' $((7*7)) \"${SSH_CONNECTION%% *}\"\r", "ssh=49,127.0.0.1")
        keepPicture("Connected")
        app.typeText("exit\r")
        XCTAssertTrue(wait { self.app.descendants(matching: .any).matching(identifier: "tab").count == 1 }, "Logging out closes the tab")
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
