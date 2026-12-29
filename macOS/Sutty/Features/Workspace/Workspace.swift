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
    /// The program of a tab ended, but transfers or edited files still use its connection.
    var onEndedInUse: (UUID) -> Void = { _ in }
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
            if session.hasOpenFiles { return onEndedInUse(session.id) }
            close(session.id, byItself: true)
            onAutoClose(session.id)
        }
        session.view.onFocus = { [weak self, weak session] in
            if let session { self?.select(session.id) }
        }
        session.view.onEnterWindow = { [weak self, weak session] in
            guard let self, let session, awaited === session.view else { return }
            DispatchQueue.main.async { self.giveKeyboard(isLate: true) }
        }
        change {
            sessions[session.id] = session
            layout.add(session.id)
        }
        fit(session)
        return session
    }

    /// A shell starts before its pane is drawn. With more columns than there will be, zsh leaves its mark for a missing line end.
    func fit(_ session: TerminalSession) {
        guard session.view.window == nil, let pane = layout.pane(of: session.id), let place = layout.arrange(in: area).panes[pane.id],
              place.width >= PaneLayout.smallest.width else { return }
        session.view.setFrameSize(NSSize(width: place.width - 12, height: max(place.height - 84, 60)))
    }

    func close(_ id: UUID, byItself: Bool = false) {
        guard let session = sessions[id] else { return }
        change(byItself: byItself) {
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
    /// - Parameter byItself: The user did nothing: a tab ended. The next terminal then takes the keyboard only from
    ///   another terminal. Taken from a field, the rest of what is typed there would run in a shell.
    private func change(byItself: Bool = false, _ body: () -> Void) {
        awaited = nil
        let previous = activeSession?.view
        let keyboard = previous?.window?.firstResponder
        previous?.commitComposition()
        let before = layout.panes, open = sessions.compactMapValues(\.section)
        body()
        keepSections(from: before, open)
        // An empty pane or an authentication card has no terminal to take focus.
        if let previous, previous !== activeSession?.view, let window = previous.window,
           window.firstResponder === previous {
            window.makeFirstResponder(nil)
        }
        let keepsKeyboard = byItself ? keyboard is NSView && !(keyboard is TerminalSurface)
            : keyboard is NSTextView && previous === activeSession?.view
        if !keepsKeyboard { focusActive() }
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
        awaited = nil
        guard let view = activeSession?.view else { return }
        view.commitComposition()
        if let window = view.window, window.firstResponder === view { window.makeFirstResponder(nil) }
    }

    /// The terminal that is to get the keyboard. It may not be in the window yet.
    private weak var awaited: TerminalSurface?

    func focusActive() {
        awaited = activeSession?.view
        // The view may be placed in the window only after this change is drawn. macOS 26 sometimes draws it later still.
        DispatchQueue.main.async { [weak self] in self?.giveKeyboard(isLate: false) }
    }

    /// Only to the terminal it was meant for, and once. One that is not in the window yet gets it when it is.
    /// - Parameter isLate: Time has passed. A field that has the keyboard by now was chosen since, and keeps it.
    private func giveKeyboard(isLate: Bool) {
        guard let view = awaited else { return }
        guard view === activeSession?.view, canFocus(), !(isLate && view.window?.firstResponder is NSTextView) else {
            awaited = nil
            return
        }
        guard let window = view.window else {
            // A field that has the keyboard now is left for the terminal. One that has it later was chosen since.
            if let window = sessions.values.lazy.compactMap({ $0.view.window }).first, window.firstResponder is NSTextView {
                window.makeFirstResponder(nil)
            }
            return
        }
        awaited = nil
        window.makeFirstResponder(view)
    }
}
