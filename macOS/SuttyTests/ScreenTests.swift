import AppKit
import SwiftUI
import Testing
@testable import Sutty

/// What the user really gets on the screen, read from the views that are drawn. A dialog that is
/// only answered by a test can lack every control, and a card can keep showing an old state.
@MainActor
@Suite(.serialized, .timeLimit(.minutes(1)))
struct ScreenTests {
    init() { _ = NSApplication.shared }

    private static let size = NSSize(width: 900, height: 760)

    private func show(_ view: some View, size: NSSize = Self.size) -> NSWindow {
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let palette = Palette.of(ThemeCatalog.application("Dark"))
        window.contentView = NSHostingView(rootView: view.environment(\.palette, palette).frame(width: size.width, height: size.height))
        window.contentView?.layoutSubtreeIfNeeded()
        return window
    }

    private func all<Kind: NSView>(_ kind: Kind.Type, in window: NSWindow) -> [Kind] {
        func below(_ view: NSView) -> [Kind] { ((view as? Kind).map { [$0] } ?? []) + view.subviews.flatMap(below) }
        return window.contentView.map(below) ?? []
    }

    private func fields(_ window: NSWindow) -> [NSTextField] { all(NSTextField.self, in: window).filter(\.isEditable) }
    /// Buttons that show their state are check boxes. The others are the ones at the bottom of a dialog.
    private func checks(_ window: NSWindow) -> [NSButton] { all(NSButton.self, in: window).filter { ($0.cell as? NSButtonCell)?.showsStateBy.isEmpty == false } }

    private func picture(_ window: NSWindow) throws -> Data {
        let view = try #require(window.contentView)
        let picture = try #require(view.bitmapImageRepForCachingDisplay(in: view.bounds))
        view.cacheDisplay(in: view.bounds, to: picture)
        return try #require(picture.tiffRepresentation)
    }

    /// Opens a question of the app, looks at it and answers it. Another one, such as whether to bring back
    /// the last tabs when the app was started again in the middle of the tests, is out of the way first.
    private func ask<Value: Sendable>(_ title: String, _ answer: DialogCenter.Answer = .close, by work: @escaping @MainActor () async -> Value,
                                      _ look: () async throws -> Void = {}) async throws -> Value {
        let task = Task { await work() }
        try await eventually("the question is open: \(title)") {
            if let current = DialogCenter.shared.current, current.title != title { DialogCenter.shared.reply(.close) }
            return DialogCenter.shared.current?.title == title
        }
        try await look()
        DialogCenter.shared.reply(answer)
        return await task.value
    }

    private func eventually(_ what: String, _ condition: () throws -> Bool) async throws {
        for _ in 0..<200 {
            if try condition() { return }
            try await Task.sleep(for: .milliseconds(50))
        }
        Issue.record("Not in time: \(what)")
    }

    // MARK: Dialogs

    /// Both ways a dialog is drawn: as it is, and scrolling when it is too tall for the window.
    @Test(arguments: [1, 80]) func aDialogShowsEverythingItAsks(_ lines: Int) async throws {
        let center = DialogCenter(), one = Box("one"), two = Box("two"), check = Box(false)
        let answer = Task {
            await center.ask("Title", primary: "OK") {
                DialogText(Array(repeating: "Line", count: lines).joined(separator: "\n"))
                BoxField(box: one, label: "One")
                BoxField(box: two, label: "Two", focuses: false)
                BoxCheck(box: check, label: "Check")
            }
        }
        let window = show(DialogHost(dialogs: center))
        defer { window.close() }
        try await eventually("the dialog is open") { center.current != nil }
        try await eventually("two fields") { fields(window).map(\.stringValue) == ["one", "two"] }
        try await eventually("one check box") { checks(window).count == 1 }
        center.reply(.close)
        #expect(await answer.value == .close)
    }

    /// Return in a field must not press a button that is not marked for it.
    @Test(arguments: [DialogCenter.Answer.close, .primary])
    func returnPressesOnlyTheMarkedButton(_ standard: DialogCenter.Answer) async {
        let center = DialogCenter()
        let answer = Task { await center.ask("Title", primary: "OK", standard: standard) { EmptyView() } }
        while center.current == nil { await Task.yield() }
        center.submit()
        #expect((center.current == nil) == (standard == .primary))
        center.reply(.close)
        #expect(await answer.value == standard)
    }

    /// The dialogs of the files, opened by the functions behind the menu.
    @Test func theFileDialogsHaveTheirControls() async throws {
        let server = try SSHServer(), root = server.folder.path + "/files"
        try FileManager.default.createDirectory(atPath: root + "/folder", withIntermediateDirectories: true)
        #expect(FileManager.default.createFile(atPath: root + "/private.txt", contents: Data("x".utf8), attributes: [.posixPermissions: 0o600]))
        let ssh = SSHSession(SSHRequest(target: SSHTarget(login: server.login())))
        try await ssh.connect(Answers().make(), knownHosts: KnownHosts(file: server.folder.appendingPathComponent("known")))
        let browser = FileBrowser(ssh, title: { "files" })
        await browser.local.open(root)
        try await browser.open(on: #require(ssh.connection))
        await browser.open(root)
        let folder = try #require(browser.items.first { $0.name == "folder" }), file = try #require(browser.items.first { $0.name == "private.txt" })
        let window = show(DialogHost(dialogs: .shared))
        defer { window.close() }

        try await ask(T("원격 폴더 영구 삭제", "Permanently delete remote folder"), by: { await browser.delete(folder) }) {
            try await eventually("the deletion can be confirmed") { checks(window).count == 1 }
        }
        let mode = T("원격 권한 변경", "Change remote permissions")
        try await ask(mode, by: { await browser.changePermissions(folder) }) {
            try await eventually("the mode and the choice for what is below") { fields(window).count == 1 && checks(window).count == 1 }
        }
        // Nobody sees a private file become readable for all by accepting what is there.
        try await ask(mode, .primary, by: { await browser.changePermissions(file) }) {
            try await eventually("the mode the file has") { fields(window).map(\.stringValue) == ["0600"] }
        }
        #expect(try FileManager.default.attributesOfItem(atPath: root + "/private.txt")[.posixPermissions] as? Int == 0o600)
        browser.close()
        await ssh.close()
    }

    // MARK: Files

    /// The panel gets less than half of a small window. The files of this Mac then had no height at all.
    @Test(arguments: [NSSize(width: 850, height: 280), NSSize(width: 670, height: 180), NSSize(width: 420, height: 780)])
    func thePageOfTransfersAlwaysShowsFiles(_ size: NSSize) async throws {
        let window = show(TransfersPage(workspace: Workspace(), model: .shared), size: size)
        defer { window.close() }
        try await eventually("the list has room for a few files") {
            window.contentView?.layoutSubtreeIfNeeded()
            return all(NSTableView.self, in: window).first?.enclosingScrollView.map { $0.frame.height >= 120 } ?? false
        }
    }

    /// In a narrow panel only one side fits. It is the server's, whose list used to be below the edge.
    @Test func aNarrowPanelShowsTheServerFirst() async throws {
        let browser = FileBrowser(SSHSession(SSHRequest(target: SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "example.com", port: 22)!, user: "me", method: .password(""))))), title: { "" })
        let window = show(FileBrowserView(browser) { _ in }, size: NSSize(width: 480, height: 560))
        defer { window.close() }
        try await eventually("the server's list is in sight") {
            window.contentView?.layoutSubtreeIfNeeded()
            let table = all(NSTableView.self, in: window).first { $0.accessibilityLabel() == T("원격 파일 목록", "Remote file list") }
            return (table?.enclosingScrollView?.visibleRect.height ?? 0) >= 100
        }
    }

    /// S06: opening the queue must not squeeze the local table below a single selectable row.
    @Test(arguments: [480, 560, 780])
    func anOpenQueueLeavesRoomForBothFileLists(_ height: Int) async throws {
        let login = SSHLogin(endpoint: Endpoint(host: "example.test", port: 22)!, user: "me", method: .agent)
        let browser = FileBrowser(SSHSession(SSHRequest(target: SSHTarget(login: login))), title: { "" })
        let fold = QueueFold()
        fold.isOpen = true
        let window = show(FileBrowserView(browser, queue: fold) { _ in }, size: NSSize(width: 316, height: CGFloat(height)))
        defer { window.close() }
        try await eventually("both file tables retain a selectable row inside the scrolling page") {
            window.contentView?.layoutSubtreeIfNeeded()
            let tables = all(NSTableView.self, in: window)
            return [T("원격 파일 목록", "Remote file list"), T("로컬 파일 목록", "Local file list")].allSatisfy { label in
                let table = tables.first { $0.accessibilityLabel() == label }
                return (table?.enclosingScrollView?.frame.height ?? 0) >= 30
            }
        }
    }

    /// S06: a transfer that opens the queue leaves the files where they are. Only the user's own press scrolls to the queue.
    @Test func aTransferOpensTheQueueWithoutMovingTheFiles() async throws {
        let login = SSHLogin(endpoint: Endpoint(host: "example.test", port: 22)!, user: "me", method: .agent)
        let browser = FileBrowser(SSHSession(SSHRequest(target: SSHTarget(login: login))), title: { "" })
        let fold = QueueFold()
        // Lower than the lists and the open queue need together.
        let window = show(FileBrowserView(browser, queue: fold) { _ in }, size: NSSize(width: 316, height: 560))
        defer { window.close() }
        func page() -> NSScrollView? {
            window.contentView?.layoutSubtreeIfNeeded()
            return all(NSTableView.self, in: window).first?.enclosingScrollView?.superview?.enclosingScrollView
        }
        try await eventually("the page is drawn") { page() != nil }
        fold.isOpen = true
        try await eventually("the open queue makes the page higher than the window") {
            guard let page = page(), let content = page.documentView else { return false }
            return content.frame.height > page.contentSize.height + 100
        }
        // Longer than a scroll takes.
        try await Task.sleep(for: .milliseconds(800))
        #expect(page()?.contentView.bounds.minY == 0)
    }

    /// S06: the open queue lists the transfers of the tab too. Its own list makes way, so the buttons between the lists stay in sight (#405).
    @Test func anOpenQueueReplacesTheTransfersOfTheTab() async throws {
        let server = try SSHServer(), root = server.folder.path + "/files"
        try FileManager.default.createDirectory(atPath: root, withIntermediateDirectories: true)
        let ssh = SSHSession(SSHRequest(target: SSHTarget(login: server.login())))
        try await ssh.connect(Answers().make(), knownHosts: KnownHosts(file: server.folder.appendingPathComponent("known")))
        let browser = FileBrowser(ssh, title: { "files" })
        await browser.local.open(root)
        try await browser.open(on: #require(ssh.connection))
        let job = browser.job(.upload, root + "/a", root + "/b", 3, .skip), fold = QueueFold()
        try browser.queue.add([job])
        browser.queue.update(job.id, try #require(browser.identity), .interrupted, bytes: 1, total: 3)
        browser.close()
        let next = FileBrowser(ssh, title: { "files" })
        await next.local.open(root)
        try await next.open(on: #require(ssh.connection))
        #expect(next.rows.count == 1 && next.canResumeRestored)

        fold.isOpen = true
        let window = show(FileBrowserView(next, queue: fold) { _ in }, size: NSSize(width: 316, height: 780))
        defer { window.close() }
        /// How much of the page is below the window.
        func rest() -> CGFloat? {
            window.contentView?.layoutSubtreeIfNeeded()
            guard let page = all(NSTableView.self, in: window).first?.enclosingScrollView?.superview?.enclosingScrollView else { return nil }
            return page.documentView.map { $0.frame.height - page.contentSize.height }
        }
        try await eventually("the page is drawn") { rest() != nil }
        // Until the page has settled.
        try await Task.sleep(for: .milliseconds(800))
        #expect(try #require(rest()) <= 0.5, "The lists and the open queue fit together")
        _ = try next.queue.cancelUnclaimed(job.id, #require(next.identity))
        next.close()
        await ssh.close()
    }

    // MARK: Multi Command

    /// S09: nine cells fit in a window of 1280 × 800, also with two pages of tabs (R27 P02).
    @Test func nineCellsFitInTheStandardWindow() async throws {
        let workspace = Workspace()
        for _ in 0..<10 { workspace.add(.local) }
        let size = NSSize(width: 1280 - MainView.rail - 316, height: 800 - MainView.strip)
        let window = show(MultiSessionGrid(workspace: workspace, multi: MultiCommand(workspace)), size: size)
        defer { window.close() }
        try await eventually("all cells are in sight") {
            window.contentView?.layoutSubtreeIfNeeded()
            guard let grid = all(NSScrollView.self, in: window).max(by: { $0.frame.height < $1.frame.height }), let cells = grid.documentView else { return false }
            return cells.frame.height >= 3 * 200 && cells.frame.height <= grid.contentSize.height + 0.5 && cells.frame.width <= grid.contentSize.width + 0.5
        }
        await workspace.closeAll()
    }

    /// What there is none of is not mentioned, and the states are those of the line above the terminal.
    @Test func theGridSaysOnlyWhatThereIs() async throws {
        #expect(MultiSessionGrid.notice(ssh: 0, terminals: 0, excluded: 0, pages: 1).isEmpty)
        #expect(MultiSessionGrid.notice(ssh: 2, terminals: 0, excluded: 1, pages: 1) == T("SSH 실행 2개 · 선택 불가 1개", "SSH exec: 2 · Unavailable: 1"))
        #expect(MultiSessionGrid.notice(ssh: 0, terminals: 9, excluded: 0, pages: 2)
            == T("터미널 입력 9개 (별도 승인 필요) · 페이지를 바꾸면 선택이 해제됩니다.", "Terminal input: 9 (separate approval required) · Changing pages clears the selection."))

        let server = try SSHServer(), session = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: server.login())))), ssh = try #require(session.ssh)
        try await session.connect(Answers().make())
        #expect(SSHSessionView.state(of: session, ssh).label == "RUNNING" && SSHSessionView.state(of: session, ssh).tone == .green)
        session.type("exit 0\r")
        try await eventually("the end of the shell shows") { SSHSessionView.state(of: session, ssh).label == "DISCONNECTED" }
        await session.close()
    }

    /// No time limit ends a command. It ends by itself, when the user stops waiting, or with its connection, and the card says which.
    @Test func aCommandRunsUntilItEndsOrIsStopped() async throws {
        let server = try SSHServer(), workspace = Workspace(), multi = MultiCommand(workspace)
        let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
        try await session.connect(Answers().make())
        let review = T("일괄 실행 대상·명령 확인", "Review broadcast targets and command"), running = T("실행 중", "running")
        multi.selectPage()

        let stopped = Task { try await ask(review, .primary) { await multi.run("sleep 30") } }
        try await eventually("the command runs") { multi.results[session.id]?.text == running }
        multi.stop()
        #expect(try await stopped.value)
        #expect(multi.results[session.id]?.text == T("취소 요청 · 종료 미확인", "cancellation requested · termination unknown"))

        let lost = Task { try await ask(review, .primary) { await multi.run("sleep 30") } }
        try await eventually("the command runs again") { multi.results[session.id]?.text == running }
        await session.ssh?.connection?.close()
        #expect(try await lost.value)
        #expect(multi.results[session.id]?.text == T("연결 끊김 · 종료 미확인", "disconnected · termination unknown"))
        await workspace.closeAll()
    }

    /// The command library can be open while its tab turns out to be a saved server, or while that one is renamed. How it is filed is not marked (R11).
    @Test func theCommandLibraryNamesItsTargetAsItIsNow() async throws {
        let workspace = Workspace(), endpoint = try #require(Endpoint(host: "127.0.0.1", port: 1))
        let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: SSHLogin(endpoint: endpoint, user: "u", method: .agent)))))
        let window = show(CommandPanel(target: session, model: .shared))
        defer { window.close() }
        try await Task.sleep(for: .milliseconds(300))
        var before = try picture(window)
        try await Task.sleep(for: .milliseconds(300))
        #expect(try picture(window) == before, "Nothing changes by itself")

        session.displayName = "Main server"
        try await eventually("the new name is shown") { try picture(window) != before }
        try await Task.sleep(for: .milliseconds(300))
        before = try picture(window)
        var host = HostProfile()
        host.environment = .production
        session.ssh?.organized(as: host)
        try await Task.sleep(for: .milliseconds(300))
        #expect(try picture(window) == before, "The environment draws no mark")
        await workspace.closeAll()
    }

    @Test func theCardsFollowTheSelectionAndTheResult() async throws {
        let server = try SSHServer(), workspace = Workspace(), multi = MultiCommand(workspace)
        let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
        try await session.connect(Answers().make())
        let window = show(MultiSessionGrid(workspace: workspace, multi: multi))
        defer { window.close() }
        try await eventually("nothing is selected") { checks(window).map(\.state) == [.off] }
        multi.selectPage()
        try await eventually("the card shows the selection") { checks(window).map(\.state) == [.on] }
        multi.clearSelection()
        try await eventually("and that it is gone") { checks(window).map(\.state) == [.off] }

        multi.selectPage()
        try await eventually("selected again") { checks(window).map(\.state) == [.on] }
        let before = try picture(window)
        #expect(try await ask(T("일괄 실행 대상·명령 확인", "Review broadcast targets and command"), .primary) { await multi.run("echo card-$((6*7))") })
        #expect(multi.results[session.id]?.output.contains("card-42") == true)
        try await eventually("the card shows the result") { try picture(window) != before }
        await workspace.closeAll()
    }

    /// macOS 26 sometimes places a box only after it was to get the keyboard.
    @Test func aBoxPlacedLateTakesTheKeyboard() async throws {
        let window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 400, height: 200), styleMask: [.titled], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let content = try #require(window.contentView), box = TextBox.Scroll.Box(frame: NSRect(x: 0, y: 0, width: 200, height: 40))
        box.string = "한글"
        box.awaitsKeyboard = true
        box.takeKeyboard()
        content.addSubview(box)
        try await eventually("the box has the keyboard") { window.firstResponder === box }
        #expect(box.selectedRange() == NSRange(location: 2, length: 0), "The cursor is at the end")
        // It gets it once.
        window.makeFirstResponder(nil)
        box.removeFromSuperview()
        content.addSubview(box)
        try await Task.sleep(for: .milliseconds(200))
        #expect(!(window.firstResponder === box))
        window.close()
    }

    /// The page covers the terminals, so nothing that is typed there may reach them.
    @Test func theMultiPageTakesTheKeyboard() async throws {
        let model = AppModel.shared
        try await eventually("the app has started") {
            DialogCenter.shared.cancelAll()
            return model.hasStarted && !model.workspace.sessions.isEmpty
        }
        let window = try #require(NSApp.windows.first { $0.identifier == AppModel.windowID }, "The app that hosts the tests has its window")
        model.closePage()
        for _ in 0..<2 { _ = await model.openLocal(.bash) }
        let session = try #require(model.workspace.activeSession), terminal = session.view
        let other = try #require(model.workspace.ordered.first { $0 !== session })
        try await eventually("the terminal has the keyboard") { window.firstResponder === terminal && session.state == .open }
        func type(_ text: String) {
            (window.firstResponder as? NSTextInputClient)?.insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0))
        }
        func isOnBox() -> Bool { (window.firstResponder as? NSTextView)?.accessibilityLabel() == T("명령 일괄 실행", "Broadcast command") }

        // What was being composed still belongs to the terminal.
        terminal.setMarkedText("한", selectedRange: NSRange(location: 1, length: 0), replacementRange: NSRange(location: NSNotFound, length: 0))
        model.open(.multi)
        #expect(window.firstResponder !== terminal, "From the first key on")
        #expect(!terminal.hasMarkedText())
        try await eventually("the command field has the keyboard") { isOnBox() }
        type("covered")
        try await eventually("the text is in the command field") { model.multi.draft == "covered" }
        try await eventually("the syllable arrived") { terminal.visibleText.contains("한") }

        // Neither the Tab key nor another tab leads to a covered terminal.
        for _ in 0..<30 {
            window.selectNextKeyView(nil)
            #expect(!(window.firstResponder is TerminalSurface))
        }
        for tab in [other, session] {
            model.choose(tab.id)
            try await Task.sleep(for: .milliseconds(300))
            #expect(!(window.firstResponder is TerminalSurface))
        }
        #expect(!terminal.visibleText.contains("covered") && !other.view.visibleText.contains("covered"))

        model.multi.draft = ""
        model.closePage()
        try await eventually("the terminal has the keyboard again") { window.firstResponder === terminal && !terminal.isHiddenOrHasHiddenAncestor }
        type("; echo back-$((6*7))\r")
        try await eventually("and works") { terminal.visibleText.contains("back-42") }
        for tab in [other, session] { model.workspace.close(tab.id) }
    }

    /// One above the other, the server's list is the upper one (R27 D4), and every file has one line with its size and date in columns (R15).
    @Test func theServerIsAboveThisMac() async throws {
        let browser = FileBrowser(SSHSession(SSHRequest(target: SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "example.com", port: 22)!, user: "me", method: .password(""))))), title: { "" })
        let window = show(FileBrowserView(browser) { _ in }, size: NSSize(width: 480, height: 640))
        defer { window.close() }
        try await eventually("both lists are drawn, the server's first") {
            window.contentView?.layoutSubtreeIfNeeded()
            let tables = all(NSTableView.self, in: window)
            guard let remote = tables.first(where: { $0.accessibilityLabel() == T("원격 파일 목록", "Remote file list") })?.enclosingScrollView,
                  let local = tables.first(where: { $0.accessibilityLabel() == T("로컬 파일 목록", "Local file list") })?.enclosingScrollView else { return false }
            // In the window up is the larger number.
            return remote.convert(remote.bounds, to: nil).minY >= local.convert(local.bounds, to: nil).maxY && tables.allSatisfy { $0.rowHeight == 29 }
        }
    }
}
