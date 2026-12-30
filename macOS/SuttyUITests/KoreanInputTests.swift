import Carbon
import XCTest

/// Types with the Korean input method of macOS, key by key, as a person does. A plain text field of macOS is the control:
/// where that one cannot compose either, this is skipped, which is not a pass. Where it can, the terminal has to.
final class KoreanInputTests: XCTestCase {
    private let app = XCUIApplication()
    private var previous: TISInputSource?

    override func setUpWithError() throws {
        previous = TISCopyCurrentKeyboardInputSource().takeRetainedValue()
        try app.launchForTest()
        Thread.sleep(forTimeInterval: 3)
    }

    override func tearDown() {
        if let previous { TISSelectInputSource(previous) }
        app.terminate()
    }

    func testTwoSetKoreanIsComposedOnce() throws {
        try requireComposition()
        app.typeText("printf '%s=%s\\n' ")
        try selectKorean()
        type("gksrmf") // 한글
        try selectPrevious()
        app.typeText(" $((6*7))\r")
        let text = screen()
        try check(text.contains("한글=42"), text)
    }

    func testMovingToAnotherPaneFinishesTheSyllableWhereItWasTyped() throws {
        try requireComposition()
        app.typeKey("d", modifierFlags: .command)
        XCTAssertTrue(app.buttons["Remove split"].waitForExistence(timeout: 5))
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        app.openLocalShell()
        Thread.sleep(forTimeInterval: 3)
        app.typeText("printf '%s=%s\\n' ")
        try selectKorean()
        type("gks") // 한, still being composed
        app.typeKey(.leftArrow, modifierFlags: [.command, .option])
        type("rmf") // 글, for the left terminal
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        try selectPrevious()
        app.typeText(" $((3+3))\r")
        guard app.buttons.matching(identifier: "copyScreen").count == 2 else { return XCTFail("Two terminals are not shown") }
        let screens = app.buttons.matching(identifier: "copyScreen").allElementsBoundByIndex
            .sorted { $0.frame.minX < $1.frame.minX }.map(screen)
        try check(screens[1].contains("한=6") && screens[0].contains("글") && !screens[0].contains("한"), "\(screens[0])\n---\n\(screens[1])")
    }

    /// Right after it is switched on, the input method lets keys through as they are, in every app.
    private func requireComposition() throws {
        for _ in 0..<3 where try composesInTextField() { return }
        throw XCTSkip("NOT TESTED: the input method does not compose in a text field of macOS either")
    }

    /// What went wrong in the terminal counts unless the input method has stopped for the text field as well.
    private func check(_ isRight: Bool, _ text: String) throws {
        guard !isRight else { return }
        guard try composesInTextField() else { throw XCTSkip("NOT TESTED: the input method stopped composing in a text field of macOS as well. Terminal: \(text)") }
        XCTFail(text)
    }

    /// Types into the connection form, which connects to nothing, and goes back to the terminal.
    private func composesInTextField() throws -> Bool {
        app.typeKey("n", modifierFlags: .command)
        let field = app.textFields["form.host"]
        guard field.waitForExistence(timeout: 5) else {
            XCTFail("The connection form did not open")
            return false
        }
        field.click()
        app.typeKey("a", modifierFlags: .command)
        app.typeKey(.delete, modifierFlags: [])
        try selectKorean()
        type("gksrmf")
        try selectPrevious()
        let text = field.value as? String
        app.typeKey("a", modifierFlags: .command)
        app.typeKey(.delete, modifierFlags: [])
        app.descendants(matching: .any).matching(identifier: "tab").firstMatch.click()
        XCTAssertTrue(app.buttons["copyScreen"].firstMatch.waitForExistence(timeout: 5), "The terminal is back")
        return text == "한글"
    }

    private func type(_ keys: String) {
        for key in keys { app.typeKey(String(key), modifierFlags: []) }
    }

    private func selectKorean() throws {
        let identifier = "com.apple.inputmethod.Korean.2SetKorean"
        let filter = [kTISPropertyInputSourceID as String: identifier] as CFDictionary
        let sources = TISCreateInputSourceList(filter, true)?.takeRetainedValue() as? [TISInputSource] ?? []
        guard let source = sources.first else { throw XCTSkip("NOT TESTED: this Mac has no 2-Set Korean input method") }
        let parents = TISCreateInputSourceList([kTISPropertyBundleID as String: "com.apple.inputmethod.Korean"] as CFDictionary, true)?
            .takeRetainedValue() as? [TISInputSource] ?? []
        for parent in parents { TISEnableInputSource(parent) }
        guard TISSelectInputSource(source) == noErr else { throw XCTSkip("NOT TESTED: the Korean input method could not be selected") }
        Thread.sleep(forTimeInterval: 1)
    }

    private func selectPrevious() throws {
        TISSelectInputSource(try XCTUnwrap(previous))
        Thread.sleep(forTimeInterval: 1)
    }

    private func screen() -> String { screen(app.buttons["copyScreen"]) }

    private func screen(_ button: XCUIElement) -> String {
        Thread.sleep(forTimeInterval: 1)
        NSPasteboard.general.clearContents()
        button.click()
        Thread.sleep(forTimeInterval: 1)
        return NSPasteboard.general.string(forType: .string) ?? ""
    }
}
