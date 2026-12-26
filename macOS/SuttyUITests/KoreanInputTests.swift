import Carbon
import XCTest

/// Types with the Korean input method of macOS, key by key, as a person does. A machine on
/// which the input method cannot be switched on skips this, which is not a pass.
final class KoreanInputTests: XCTestCase {
    private let app = XCUIApplication()
    private var previous: TISInputSource?

    override func setUpWithError() throws {
        previous = TISCopyCurrentKeyboardInputSource().takeRetainedValue()
        app.launchArguments = ["-AppleLanguages", "(en)", "-ApplePersistenceIgnoreState", "YES"]
        app.launch()
        XCTAssertTrue(app.windows.firstMatch.waitForExistence(timeout: 20))
        Thread.sleep(forTimeInterval: 3)
    }

    override func tearDown() {
        if let previous { TISSelectInputSource(previous) }
        app.terminate()
    }

    func testTwoSetKoreanIsComposedOnce() throws {
        app.typeText("printf '%s=%s\\n' ")
        try selectKorean()
        type("gksrmf") // 한글
        try selectPrevious()
        app.typeText(" $((6*7))\r")
        let text = screen()
        try XCTSkipIf(text.contains("gksrmf=42"), "NOT TESTED: the input method did not reach the app")
        XCTAssertTrue(text.contains("한글=42"), text)
    }

    func testMovingToAnotherPaneFinishesTheSyllableWhereItWasTyped() throws {
        app.typeKey("d", modifierFlags: .command)
        let open = app.buttons.matching(NSPredicate(format: "identifier BEGINSWITH 'openLocal'")).firstMatch
        XCTAssertTrue(open.waitForExistence(timeout: 5))
        open.click()
        Thread.sleep(forTimeInterval: 3)
        app.typeText("printf '%s=%s\\n' ")
        try selectKorean()
        type("gks") // 한, still being composed
        app.typeKey(.leftArrow, modifierFlags: [.command, .option])
        type("rmf") // 글, for the left terminal
        app.typeKey(.rightArrow, modifierFlags: [.command, .option])
        try selectPrevious()
        app.typeText(" $((3+3))\r")
        let screens = app.buttons.matching(identifier: "copyScreen").allElementsBoundByIndex
            .sorted { $0.frame.minX < $1.frame.minX }.map(screen)
        try XCTSkipIf(screens[1].contains("gks"), "NOT TESTED: the input method did not reach the app")
        XCTAssertTrue(screens[1].contains("한=6"), screens[1])
        XCTAssertTrue(screens[0].contains("글") && !screens[0].contains("한"), screens[0])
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
