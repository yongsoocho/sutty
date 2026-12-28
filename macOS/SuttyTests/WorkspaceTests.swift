import SwiftUI
import Testing
@testable import Sutty

@Suite(.serialized) struct WorkspaceTests {
    private let size = CGSize(width: 1200, height: 800)

    @Test func splitsStayWithinTheLimits() {
        var layout = PaneLayout()
        for _ in 0..<2 { #expect(layout.split(.right, in: size) == .allowed) }
        layout.activate(layout.panes.last!.id)
        #expect(layout.split(.right, in: size) == .allowed)
        #expect(layout.panes.count == 4)
        #expect(layout.split(.right, in: size) == .tooManyColumns)
        #expect(layout.split(.down, in: size) == .allowed)
        #expect(layout.split(.down, in: size) == .tooManyRows)
        for pane in layout.panes where layout.arrange(in: size).panes[pane.id]!.height == size.height {
            layout.activate(pane.id)
            #expect(layout.split(.down, in: size) == .allowed)
        }
        #expect(layout.panes.count == 8)
        #expect(PaneLayout().check(.right, in: CGSize(width: 485, height: 800)) == .tooSmall)
        #expect(PaneLayout().check(.right, in: CGSize(width: 486, height: 800)) == .allowed)

        let places = layout.arrange(in: size)
        for (id, place) in places.panes {
            #expect(place.width >= PaneLayout.smallest.width)
            #expect(place.height >= PaneLayout.smallest.height)
            for (other, area) in places.panes where other != id { #expect(!place.intersects(area)) }
        }
    }

    /// The mark is before the tab that is there now, also when the dragged one comes from its left.
    @Test func aDroppedTabGoesToTheMark() {
        let tabs = (0..<4).map { _ in UUID() }
        for tab in tabs {
            for mark in 0...4 {
                var layout = PaneLayout()
                tabs.forEach { layout.add($0) }
                layout.move(tab, to: layout.activePane, at: mark)
                let before: [UUID] = tabs[..<mark].filter { $0 != tab }, after: [UUID] = tabs[mark...].filter { $0 != tab }
                #expect(layout.tabs == before + [tab] + after)
            }
        }
    }

    /// The rest of what is typed into a field must not go to a shell because another tab ended.
    @MainActor @Test func aTabThatEndsLeavesTheKeyboardInAField() async throws {
        let workspace = Workspace()
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: PaneArea(workspace: workspace, model: .shared))
        window.makeKeyAndOrderFront(nil)
        SettingsStore.shared.change { $0.autoCloseDisconnectedTabs = true }
        let tabs = (0..<3).map { _ in workspace.add(.local) }
        for tab in tabs { tab.start() }
        try await eventually("the terminal has the keyboard") { window.firstResponder === tabs[2].view && !tabs[2].view.visibleText.isEmpty }
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 200, height: 24))
        window.contentView?.addSubview(field)
        #expect(window.makeFirstResponder(field) && window.firstResponder is NSTextView)
        // First one behind, then the very tab in front, whose place another terminal takes.
        for (tab, text) in [(tabs[0], "one"), (tabs[2], "two")] {
            tab.type("exit\r")
            try await eventually("the tab has closed") { workspace.sessions[tab.id] == nil }
            try await Task.sleep(for: .milliseconds(300))
            (window.firstResponder as? NSTextInputClient)?.insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0))
        }
        #expect(field.currentEditor()?.string == "onetwo")
        #expect(workspace.activeSession === tabs[1] && !tabs[1].view.visibleText.contains("two"))
        // Another tab in front of the user is what the user asked for.
        let new = workspace.add(.local)
        try await eventually("the new terminal has the keyboard") { window.firstResponder === new.view }
        await workspace.closeAll()
        window.close()
    }

    /// Why a program failed can only be read while its tab is there.
    @MainActor @Test func aFailedProgramStaysOnTheScreen() async throws {
        SettingsStore.shared.change { $0.autoCloseDisconnectedTabs = true }
        let workspace = Workspace()
        for (line, stays) in [("ls /not-there", true), ("ls /", false)] {
            let session = workspace.add(.command(try LaunchCommand(line), name: "test"))
            session.start()
            try await eventually("\(line) has ended") { session.state == .closed && (stays || workspace.sessions[session.id] == nil) }
            try await Task.sleep(for: .milliseconds(300))
            #expect((workspace.sessions[session.id] != nil) == stays)
        }
        await workspace.closeAll()
    }

    @Test func movingFoldingAndJoiningKeepEveryTab() {
        var layout = PaneLayout()
        let tabs = (0..<4).map { _ in UUID() }
        tabs.forEach { layout.add($0) }
        let left = layout.activePane
        layout.split(.right, in: size)
        #expect(layout.activePane == left, "The pane in use stays in use")
        let right = layout.panes[1].id
        layout.move(tabs[1], to: right)
        #expect(layout.activePane == right)
        #expect(layout.tabs == [tabs[0], tabs[2], tabs[3], tabs[1]])
        layout.move(tabs[3], to: right, at: 0)
        layout.move(tabs[3], to: right, at: 2)
        #expect(layout.pane(right)?.tabs == [tabs[1], tabs[3]], "A tab moves within its own strip")

        layout.mergeNewest()
        #expect(layout.panes.count == 1)
        #expect(layout.tabs == [tabs[0], tabs[2], tabs[1], tabs[3]])
        #expect(layout.active.selected == tabs[3], "The session in use stays selected")

        layout.split(.down, in: size)
        let below = layout.panes[1].id
        layout.move(tabs[0], to: below)
        layout.remove(tabs[0])
        #expect(layout.panes.count == 1, "A pane without tabs folds")
        for tab in layout.tabs { layout.remove(tab) }
        #expect(layout.panes.count == 1, "The last pane stays")
        #expect(layout.active.selected == nil)
    }

    @Test func neighborsAndBoundaries() {
        var layout = PaneLayout()
        let one = layout.activePane
        layout.split(.right, in: size)
        let two = layout.panes[1].id
        layout.activate(two)
        layout.split(.down, in: size)
        let three = layout.panes[2].id
        layout.activate(one)
        #expect(layout.neighbor(.right, in: size) == two)
        #expect(layout.neighbor(.left, in: size) == nil, "It stops at the edge")
        layout.activate(three)
        #expect(layout.neighbor(.up, in: size) == two)
        #expect(layout.neighbor(.left, in: size) == one)

        let upright = layout.arrange(in: size).boundaries.first { $0.direction == .right }!
        layout.moveBoundary(upright.id, to: 10, in: size)
        #expect(layout.arrange(in: size).panes[one]?.width == PaneLayout.smallest.width, "Panes keep a usable size")
    }

    /// A real window with real shells: what is typed goes to the terminal in use, and nowhere else.
    @MainActor @Test func typingFollowsTheActivePane() async throws {
        let workspace = Workspace()
        workspace.area = size
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: PaneArea(workspace: workspace, model: .shared, leadingInset: 0))
        window.makeKeyAndOrderFront(nil)
        workspace.add(.local).start()
        workspace.split(.right)
        let left = try #require(workspace.activeSession)
        try await eventually("left has focus") { window.firstResponder === left.view }
        workspace.activate(workspace.layout.panes[1].id)
        #expect(workspace.activeSession == nil)
        #expect(!(window.firstResponder === left.view))
        workspace.add(.local).start()
        let sessions = workspace.layout.tabs.compactMap { workspace.sessions[$0] }
        #expect(sessions.count == 2)
        for session in sessions { try await eventually("running") { session.state == .open && session.view.window === window } }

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
        #expect(!sessions[0].view.visibleText.contains("right="))
        #expect(!sessions[1].view.visibleText.contains("left="))

        // A syllable that is still being composed belongs to the terminal it was started in.
        type("printf '%s=%s\\n' ")
        sessions[0].view.setMarkedText("한", selectedRange: NSRange(location: 1, length: 0), replacementRange: NSRange(location: NSNotFound, length: 0))
        workspace.focus(.right)
        try await eventually("the keyboard moved back") { window.firstResponder === sessions[1].view }
        #expect(!sessions[0].view.hasMarkedText())
        workspace.focus(.left)
        try await eventually("and left again") { window.firstResponder === sessions[0].view }
        type(" $((3+3))\r")
        try await eventually("the syllable arrived") { sessions[0].view.visibleText.contains("한=6") }
        #expect(!sessions[1].view.visibleText.contains("한"))

        // Joining and moving keep the shells and what they show.
        workspace.merge()
        #expect(workspace.layout.panes.count == 1)
        #expect(workspace.sessions.count == 2)
        try await eventually("the view is placed again") { workspace.activeSession?.view.window === window }
        #expect(sessions[1].view.visibleText.contains("right=2"))

        SettingsStore.shared.change { $0.autoCloseDisconnectedTabs = true }
        type("exit\r")
        try await eventually("the tab closed itself") { workspace.sessions.count == 1 }
        await workspace.closeAll()
        window.close()
    }

    /// What happens after a terminal was to get the keyboard and before it does.
    enum Meanwhile: CaseIterable { case nothing, field, page, question, otherTab }

    /// macOS 26 sometimes places a new terminal only after the call that gives it the keyboard.
    @MainActor @Test(arguments: Meanwhile.allCases)
    func aTerminalPlacedLateGetsTheKeyboardUnlessTheUserMovedOn(_ meanwhile: Meanwhile) async throws {
        let workspace = Workspace()
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let content = try #require(window.contentView), field = NSTextField(frame: NSRect(x: 0, y: 0, width: 100, height: 24))
        content.addSubview(field)
        let first = workspace.add(.local), second = workspace.add(.local), pause = Duration.milliseconds(200)
        // The call has run by then, and found no window.
        try await Task.sleep(for: pause)
        content.addSubview(first.view)
        switch meanwhile {
        case .field: window.makeFirstResponder(field)
        case .page: workspace.releaseKeyboard()
        case .question: workspace.canFocus = { false }
        case .nothing, .otherTab: break
        }
        content.addSubview(second.view)
        // The terminal is in the window, but does not have the keyboard yet.
        if meanwhile == .otherTab { workspace.select(first.id) }
        switch meanwhile {
        case .nothing: try await eventually("the terminal has the keyboard") { window.firstResponder === second.view }
        case .otherTab: try await eventually("the other tab has the keyboard") { window.firstResponder === first.view }
        case .field, .page, .question:
            try await Task.sleep(for: pause)
            #expect(!(window.firstResponder is TerminalSurface))
            #expect((window.firstResponder is NSTextView) == (meanwhile == .field), "The field keeps the keyboard")
        }

        // Nothing is left of it that takes the keyboard another time.
        workspace.canFocus = { true }
        window.makeFirstResponder(nil)
        for view in [first.view, second.view] {
            view.removeFromSuperview()
            content.addSubview(view)
        }
        try await Task.sleep(for: pause)
        #expect(!(window.firstResponder is TerminalSurface))
        await workspace.closeAll()
        window.close()
    }

    /// A question takes the keyboard from the terminal. After the last answer the terminal has it again without a click.
    @MainActor @Test func theTerminalTypesAgainAfterAQuestion() async throws {
        let workspace = Workspace()
        workspace.area = size
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.contentView = NSHostingView(rootView: PaneArea(workspace: workspace, model: .shared, leadingInset: 0))
        window.makeKeyAndOrderFront(nil)
        let session = workspace.add(.local)
        session.start()
        try await eventually("the terminal is in the window") { session.view.window === window }
        workspace.focusActive()
        try await eventually("the terminal has the keyboard") { window.firstResponder === session.view }

        let dialogs = DialogCenter()
        dialogs.window = { window }
        let first = Task { await dialogs.ask("First", "Text", primary: "OK") }
        let second = Task { await dialogs.ask("Second", "Text", primary: "OK") }
        try await eventually("both questions wait") { dialogs.requests.count == 2 }
        #expect(!(window.firstResponder === session.view))
        dialogs.reply(.close)
        #expect(!(window.firstResponder === session.view), "Another question is still open")
        dialogs.reply(.primary)
        #expect(window.firstResponder === session.view)
        #expect(await first.value == .close)
        #expect(await second.value == .primary)

        // A terminal that has gone in the meantime is left alone.
        let last = Task { await dialogs.ask("Last", "Text") }
        try await eventually("the question is open") { dialogs.current != nil }
        await workspace.closeAll()
        try await eventually("the terminal has left the window") { session.view.window == nil }
        dialogs.reply(.close)
        #expect(await last.value == .close)
        #expect(!(window.firstResponder is TerminalSurface))
        window.close()
    }

    @MainActor @Test func noMoreThanSixteenTabs() async {
        let workspace = Workspace()
        for _ in 0..<20 where workspace.canOpen { workspace.add(.local).start() }
        #expect(workspace.sessions.count == 16)
        workspace.select(number: 2)
        #expect(workspace.layout.active.selected == workspace.layout.tabs[1])
        workspace.select(number: 9)
        #expect(workspace.layout.active.selected == workspace.layout.tabs[15])
        await workspace.closeAll()
        #expect(workspace.sessions.isEmpty)
    }

    @MainActor
    private func eventually(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<300 {
            if condition() { return }
            try await Task.sleep(for: .milliseconds(50))
        }
        Issue.record("Not in time: \(what)")
    }
}
