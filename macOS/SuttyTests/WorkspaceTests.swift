import SwiftUI
import XCTest
@testable import Sutty

final class WorkspaceTests: XCTestCase {
    private let size = CGSize(width: 1200, height: 800)

    func testSplitsStayWithinTheLimits() {
        var layout = PaneLayout()
        for _ in 0..<2 { XCTAssertEqual(layout.split(.right, in: size), .allowed) }
        layout.activate(layout.panes.last!.id)
        XCTAssertEqual(layout.split(.right, in: size), .allowed)
        XCTAssertEqual(layout.panes.count, 4)
        XCTAssertEqual(layout.split(.right, in: size), .tooManyColumns)
        XCTAssertEqual(layout.split(.down, in: size), .allowed)
        XCTAssertEqual(layout.split(.down, in: size), .tooManyRows)
        for pane in layout.panes where layout.arrange(in: size).panes[pane.id]!.height == size.height {
            layout.activate(pane.id)
            XCTAssertEqual(layout.split(.down, in: size), .allowed)
        }
        XCTAssertEqual(layout.panes.count, 8)
        XCTAssertEqual(PaneLayout().check(.right, in: CGSize(width: 485, height: 800)), .tooSmall)
        XCTAssertEqual(PaneLayout().check(.right, in: CGSize(width: 486, height: 800)), .allowed)

        let places = layout.arrange(in: size)
        for (id, place) in places.panes {
            XCTAssertGreaterThanOrEqual(place.width, PaneLayout.smallest.width)
            XCTAssertGreaterThanOrEqual(place.height, PaneLayout.smallest.height)
            for (other, area) in places.panes where other != id { XCTAssertFalse(place.intersects(area)) }
        }
    }

    func testMovingFoldingAndJoiningKeepEveryTab() {
        var layout = PaneLayout()
        let tabs = (0..<4).map { _ in UUID() }
        tabs.forEach { layout.add($0) }
        let left = layout.activePane
        layout.split(.right, in: size)
        XCTAssertEqual(layout.activePane, left, "The pane in use stays in use")
        let right = layout.panes[1].id
        layout.move(tabs[1], to: right)
        XCTAssertEqual(layout.activePane, right)
        XCTAssertEqual(layout.tabs, [tabs[0], tabs[2], tabs[3], tabs[1]])
        layout.move(tabs[3], to: right, at: 0)
        layout.move(tabs[3], to: right, at: 2)
        XCTAssertEqual(layout.pane(right)?.tabs, [tabs[1], tabs[3]], "A tab moves within its own strip")

        layout.mergeNewest()
        XCTAssertEqual(layout.panes.count, 1)
        XCTAssertEqual(layout.tabs, [tabs[0], tabs[2], tabs[1], tabs[3]])
        XCTAssertEqual(layout.active.selected, tabs[3], "The session in use stays selected")

        layout.split(.down, in: size)
        let below = layout.panes[1].id
        layout.move(tabs[0], to: below)
        layout.remove(tabs[0])
        XCTAssertEqual(layout.panes.count, 1, "A pane without tabs folds")
        for tab in layout.tabs { layout.remove(tab) }
        XCTAssertEqual(layout.panes.count, 1, "The last pane stays")
        XCTAssertNil(layout.active.selected)
    }

    func testNeighborsAndBoundaries() {
        var layout = PaneLayout()
        let one = layout.activePane
        layout.split(.right, in: size)
        let two = layout.panes[1].id
        layout.activate(two)
        layout.split(.down, in: size)
        let three = layout.panes[2].id
        layout.activate(one)
        XCTAssertEqual(layout.neighbor(.right, in: size), two)
        XCTAssertNil(layout.neighbor(.left, in: size), "It stops at the edge")
        layout.activate(three)
        XCTAssertEqual(layout.neighbor(.up, in: size), two)
        XCTAssertEqual(layout.neighbor(.left, in: size), one)

        let upright = layout.arrange(in: size).boundaries.first { $0.direction == .right }!
        layout.moveBoundary(upright.id, to: 10, in: size)
        XCTAssertEqual(layout.arrange(in: size).panes[one]?.width, PaneLayout.smallest.width, "Panes keep a usable size")
    }

    /// A real window with real shells: what is typed goes to the terminal in use, and nowhere else.
    @MainActor
    func testTypingFollowsTheActivePane() async throws {
        let workspace = Workspace()
        workspace.area = size
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: MainView(workspace: workspace))
        window.makeKeyAndOrderFront(nil)
        workspace.open(.local)
        workspace.split(.right)
        let left = try XCTUnwrap(workspace.activeSession)
        try await eventually("left has focus") { window.firstResponder === left.view }
        workspace.activate(workspace.layout.panes[1].id)
        XCTAssertNil(workspace.activeSession)
        XCTAssertFalse(window.firstResponder === left.view)
        workspace.open(.local)
        let sessions = workspace.layout.tabs.compactMap { workspace.sessions[$0] }
        XCTAssertEqual(sessions.count, 2)
        for session in sessions { try await eventually("running") { session.isRunning && session.view.window === window } }

        func type(_ text: String) {
            for character in text {
                (window.firstResponder as? NSTextInputClient)?.insertText(String(character), replacementRange: NSRange(location: NSNotFound, length: 0))
            }
        }
        try await eventually("the new terminal has the keyboard") { window.firstResponder === sessions[1].view }
        type("printf 'right=%s\\n' $((1+1))\r")
        workspace.focus(.left)
        try await eventually("the keyboard moved") { window.firstResponder === sessions[0].view }
        type("printf 'left=%s\\n' $((2+2))\r")
        try await eventually("both answered") {
            sessions[1].view.visibleText.contains("right=2") && sessions[0].view.visibleText.contains("left=4")
        }
        XCTAssertFalse(sessions[0].view.visibleText.contains("right="))
        XCTAssertFalse(sessions[1].view.visibleText.contains("left="))

        // A syllable that is still being composed belongs to the terminal it was started in.
        type("printf '%s=%s\\n' ")
        sessions[0].view.setMarkedText("한", selectedRange: NSRange(location: 1, length: 0), replacementRange: NSRange(location: NSNotFound, length: 0))
        workspace.focus(.right)
        try await eventually("the keyboard moved back") { window.firstResponder === sessions[1].view }
        XCTAssertFalse(sessions[0].view.hasMarkedText())
        workspace.focus(.left)
        try await eventually("and left again") { window.firstResponder === sessions[0].view }
        type(" $((3+3))\r")
        try await eventually("the syllable arrived") { sessions[0].view.visibleText.contains("한=6") }
        XCTAssertFalse(sessions[1].view.visibleText.contains("한"))

        // Joining and moving keep the shells and what they show.
        workspace.merge()
        XCTAssertEqual(workspace.layout.panes.count, 1)
        XCTAssertEqual(workspace.sessions.count, 2)
        try await eventually("the view is placed again") { workspace.activeSession?.view.window === window }
        XCTAssertTrue(sessions[1].view.visibleText.contains("right=2"))

        type("exit\r")
        try await eventually("the tab closed itself") { workspace.sessions.count == 1 }
        await workspace.closeAll()
        window.close()
    }

    @MainActor
    func testNoMoreThanSixteenTabs() async {
        let workspace = Workspace()
        for _ in 0..<20 { workspace.open(.local) }
        XCTAssertEqual(workspace.sessions.count, 16)
        workspace.select(number: 2)
        XCTAssertEqual(workspace.layout.active.selected, workspace.layout.tabs[1])
        workspace.select(number: 9)
        XCTAssertEqual(workspace.layout.active.selected, workspace.layout.tabs[15])
        await workspace.closeAll()
        XCTAssertTrue(workspace.sessions.isEmpty)
    }

    @MainActor
    private func eventually(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<300 {
            if condition() { return }
            try await Task.sleep(for: .milliseconds(50))
        }
        XCTFail("Not in time: \(what)")
    }
}
