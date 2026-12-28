import AppKit
import SwiftUI

/// The open tabs and panes of the window.
@MainActor
final class Workspace: ObservableObject {
    static let maximumTabs = 16

    @Published private(set) var layout = PaneLayout()
    @Published private(set) var sessions: [UUID: TerminalSession] = [:]
    /// False while something else on the window needs the keyboard.
    var canFocus: () -> Bool = { true }
    /// The tabs or panes have changed.
    var onChange: () -> Void = {}
    /// A tab closed because its program ended.
    var onAutoClose: (UUID) -> Void = { _ in }
    /// The space the panes share. The window tells it.
    var area = CGSize.zero

    /// What the last tab of a pane had open beside it, for the tab that takes its place.
    private var leftSections: [Int: TerminalSession.Section] = [:]
    private var closing: [UUID: Task<Void, Never>] = [:]

    var activeSession: TerminalSession? { layout.active.selected.flatMap { sessions[$0] } }
    var canOpen: Bool { sessions.count < Self.maximumTabs }
    /// In the order of the tabs, from the left.
    var ordered: [TerminalSession] { layout.tabs.compactMap { sessions[$0] } }

    // MARK: - Tabs

    /// Adds a tab in the active pane. The caller starts or connects it.
    func add(_ kind: TerminalSession.Kind) -> TerminalSession {
        let session = TerminalSession(kind)
        session.onEnded = { [weak self, weak session] in
            guard let self, let session, sessions[session.id] != nil, SettingsStore.shared.current.autoCloseDisconnectedTabs else { return }
            close(session.id)
            onAutoClose(session.id)
        }
        session.view.onFocus = { [weak self, weak session] in
            if let session { self?.select(session.id) }
        }
        change {
            sessions[session.id] = session
            layout.add(session.id)
        }
        return session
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
        let before = layout.panes, open = sessions.compactMapValues(\.section)
        body()
        keepSections(from: before, open)
        // An empty pane or an authentication card has no terminal to take focus.
        if let previous, previous !== activeSession?.view, let window = previous.window,
           window.firstResponder === previous {
            window.makeFirstResponder(nil)
        }
        focusActive()
        onChange()
    }

    /// The tools beside a terminal belong to the place, not to the tab: another tab in the same pane shows the same
    /// tools with its own data, and closed ones stay closed. Only tabs that are shown have a section.
    private func keepSections(from before: [PaneLayout.Pane], _ open: [UUID: TerminalSession.Section]) {
        let panes = layout.panes, wereShown = Set(before.compactMap(\.selected)), shown = Set(panes.compactMap(\.selected))
        for pane in panes {
            let old = before.first { $0.id == pane.id }?.selected
            guard let id = pane.selected else {
                if let old { leftSections[pane.id] = open[old] }
                continue
            }
            let left = leftSections.removeValue(forKey: pane.id)
            // A tab that was shown in another pane brings its own.
            if id != old, !wereShown.contains(id) { sessions[id]?.section = old.map { open[$0] } ?? left }
        }
        for (id, session) in sessions where session.section != nil && !shown.contains(id) { session.section = nil }
    }

    /// A page takes the place of the tools.
    func closeSections() {
        leftSections = [:]
        for session in sessions.values where session.section != nil { session.section = nil }
    }

    /// For a page that covers the terminals. What was being composed is finished in the terminal first.
    func releaseKeyboard() {
        guard let view = activeSession?.view else { return }
        view.commitComposition()
        if let window = view.window, window.firstResponder === view { window.makeFirstResponder(nil) }
    }

    func focusActive() {
        // The view may be placed in the window only after this change is drawn.
        DispatchQueue.main.async { [weak self] in
            guard let self, canFocus(), let view = activeSession?.view, let window = view.window
            else { return }
            window.makeFirstResponder(view)
        }
    }
}
