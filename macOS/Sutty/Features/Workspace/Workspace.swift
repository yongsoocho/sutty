import AppKit
import SwiftUI

/// The open tabs and panes of the window.
@MainActor
final class Workspace: ObservableObject {
    static let maximumTabs = 16

    /// The connection form, and the tab it connects again, if any.
    struct Form: Identifiable {
        let id = UUID()
        var draft: ConnectionDraft
        var session: TerminalSession?
    }

    @Published private(set) var layout = PaneLayout()
    @Published private(set) var sessions: [UUID: TerminalSession] = [:]
    @Published var form: Form?
    @Published var showsKnownHosts = false
    /// The space the panes share. The window tells it.
    var area = CGSize.zero

    private var closing: [UUID: Task<Void, Never>] = [:]

    var activeSession: TerminalSession? { layout.active.selected.flatMap { sessions[$0] } }
    var canOpen: Bool { sessions.count < Self.maximumTabs }

    // MARK: - Tabs

    func open(_ kind: TerminalSession.Kind) {
        guard canOpen else { return }
        let session = TerminalSession(kind)
        session.onEnded = { [weak self, weak session] in
            if let session { self?.close(session.id) }
        }
        session.onOpened = { [weak self, weak session] in
            // Only the terminal in use. One that opens later beside it must not take the keyboard.
            if let self, let session, session === activeSession { focusActive() }
        }
        session.view.onFocus = { [weak self, weak session] in
            if let session { self?.select(session.id) }
        }
        change {
            sessions[session.id] = session
            layout.add(session.id)
        }
    }

    func connect(_ kind: TerminalSession.Kind, in session: TerminalSession?) {
        form = nil
        guard let session, sessions[session.id] != nil else { return open(kind) }
        session.reopen(as: kind)
        focusActive()
    }

    func close(_ id: UUID) {
        guard let session = sessions[id] else { return }
        change {
            sessions[id] = nil
            layout.remove(id)
        }
        closing[id] = Task {
            await session.close()
            closing[id] = nil
        }
    }

    func closeActive() {
        if let id = layout.active.selected { close(id) } else { change { layout.fold(layout.activePane) } }
    }

    func select(_ id: UUID) {
        guard layout.active.selected != id else { return }
        change { layout.select(id) }
    }

    /// Counts from the left across all panes. Nine is the last tab.
    func select(number: Int) {
        let tabs = layout.tabs
        if let id = number == 9 ? tabs.last : tabs.dropFirst(number - 1).first { select(id) }
    }

    /// Opens the form again for a tab whose connection ended, or restarts a local shell.
    func reopen(_ session: TerminalSession) {
        switch session.kind {
        case .local: session.reopen()
        case .ssh(let target): form = Form(draft: ConnectionDraft(target), session: session)
        case .telnet: session.reopen()
        }
    }

    func open(_ link: ConnectionLink) { form = Form(draft: ConnectionDraft(link), session: nil) }

    /// Ends every session, for quitting.
    func closeAll() async {
        for id in layout.tabs { close(id) }
        for task in closing.values { await task.value }
    }

    // MARK: - Panes

    func splitCheck(_ direction: SplitDirection) -> PaneLayout.SplitCheck { layout.check(direction, in: area) }
    func split(_ direction: SplitDirection) { change { layout.split(direction, in: area) } }
    func merge() { change { layout.mergeNewest() } }
    func activate(_ pane: Int) {
        if pane != layout.activePane { change { layout.activate(pane) } }
    }
    func move(_ tab: UUID, to pane: Int, at index: Int? = nil) { change { layout.move(tab, to: pane, at: index) } }
    func moveBoundary(_ id: Int, to extent: CGFloat) { layout.moveBoundary(id, to: extent, in: area) }

    func focus(_ direction: FocusDirection) {
        if let pane = layout.neighbor(direction, in: area) { activate(pane) }
    }

    /// Every change that can move the keyboard goes through here. Text that is still being
    /// composed is finished first, in the terminal it was typed in.
    private func change(_ body: () -> Void) {
        let previous = activeSession?.view
        previous?.commitComposition()
        body()
        // An empty pane or an authentication card has no terminal to take focus.
        if let previous, previous !== activeSession?.view, let window = previous.window,
           window.firstResponder === previous {
            window.makeFirstResponder(nil)
        }
        focusActive()
    }

    private func focusActive() {
        // The view may be placed in the window only after this change is drawn.
        DispatchQueue.main.async { [weak self] in
            guard let self, form == nil, activeSession?.question == nil, let view = activeSession?.view, let window = view.window
            else { return }
            window.makeFirstResponder(view)
        }
    }
}
