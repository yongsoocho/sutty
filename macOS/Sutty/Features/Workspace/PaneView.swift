import SwiftUI

/// One pane: its tabs, the information row of the selected tab, and the terminal.
struct PaneView: View {
    @ObservedObject var workspace: Workspace
    let pane: PaneLayout.Pane
    let theme: Theme

    private var isActive: Bool { workspace.layout.activePane == pane.id }

    var body: some View {
        VStack(spacing: 0) {
            tabs
            if let session = pane.selected.flatMap({ workspace.sessions[$0] }) {
                SessionView(workspace: workspace, session: session, theme: theme, isActive: isActive).id(session.id)
            } else {
                EmptyPane(workspace: workspace, pane: pane)
            }
        }
        .background(Color(rgb: theme.background))
        // With one pane there is nothing to tell apart.
        .overlay {
            if isActive, workspace.layout.panes.count > 1 {
                Rectangle().strokeBorder(Color(rgb: theme.accent), lineWidth: 1.5).allowsHitTesting(false)
            }
        }
        .contentShape(Rectangle())
        .dropDestination(for: String.self) { items, _ in drop(items, at: nil) }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("pane\(pane.id)")
    }

    private var tabs: some View {
        HStack(spacing: 4) {
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 4) {
                    ForEach(Array(pane.tabs.enumerated()), id: \.element) { index, id in
                        if let session = workspace.sessions[id] {
                            TabLabel(workspace: workspace, session: session, isSelected: pane.selected == id, theme: theme)
                                .draggable(id.uuidString)
                                .dropDestination(for: String.self) { items, _ in drop(items, at: index) }
                        }
                    }
                }
            }
            .fixedSize(horizontal: false, vertical: true)
            Menu {
                Button("New Local Shell") { act { workspace.open(.local) } }
                Button("New Connection…") { act { workspace.form = .init(draft: ConnectionDraft()) } }
            } label: {
                Image(systemName: "plus")
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .disabled(!workspace.canOpen)
            .accessibilityLabel("New Tab")
            .accessibilityIdentifier("newTab\(pane.id)")
            Spacer(minLength: 0)
        }
        .padding([.top, .horizontal], 8)
        .frame(height: 42, alignment: .bottom)
        .background(Color(rgb: theme.window))
    }

    private func act(_ action: () -> Void) {
        workspace.activate(pane.id)
        action()
    }

    private func drop(_ items: [String], at index: Int?) -> Bool {
        guard let id = items.first.flatMap(UUID.init(uuidString:)), workspace.sessions[id] != nil else { return false }
        workspace.move(id, to: pane.id, at: index)
        return true
    }
}

private struct TabLabel: View {
    let workspace: Workspace
    @ObservedObject var session: TerminalSession
    let isSelected: Bool
    let theme: Theme

    var body: some View {
        HStack(spacing: 8) {
            Circle().fill(Color(rgb: theme.color(of: session.state))).frame(width: 8, height: 8)
            Text(verbatim: session.name).lineLimit(1)
            Button { workspace.close(session.id) } label: { Image(systemName: "xmark").font(.caption2) }
                .buttonStyle(.plain)
                .accessibilityLabel("Close Tab")
        }
        .foregroundStyle(Color(rgb: isSelected ? theme.primaryText : theme.foreground))
        .padding(.horizontal, 12)
        .frame(height: 34)
        .frame(maxWidth: 240)
        .background(isSelected ? Color(rgb: theme.activeTab) : .clear,
                    in: UnevenRoundedRectangle(topLeadingRadius: 8, topTrailingRadius: 8))
        .contentShape(Rectangle())
        .onTapGesture { workspace.select(session.id) }
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
        .accessibilityIdentifier("tab")
        .contextMenu {
            ForEach(workspace.layout.panes.filter { !$0.tabs.contains(session.id) }) { pane in
                let number = (workspace.layout.panes.firstIndex { $0.id == pane.id } ?? 0) + 1
                Button("Move to Pane \(number)") { workspace.move(session.id, to: pane.id) }
            }
            Button("Close Tab") { workspace.close(session.id) }
        }
    }
}

private struct SessionView: View {
    let workspace: Workspace
    @ObservedObject var session: TerminalSession
    let theme: Theme
    let isActive: Bool

    var body: some View {
        VStack(spacing: 0) {
            information
            TerminalPane(view: session.view)
                .padding(.leading, 6)
                .overlay {
                    if let question = session.question {
                        QuestionCard(question: question, isActive: isActive)
                            .id(session.questionNumber)
                            .simultaneousGesture(TapGesture().onEnded { workspace.select(session.id) })
                    } else if case .failed(let reason) = session.state {
                        problem(reason)
                    }
                }
        }
        // The size of the terminal is known only once it has been laid out.
        .onAppear { DispatchQueue.main.async { session.start() } }
    }

    private var information: some View {
        HStack(spacing: 10) {
            Image(systemName: session.kind == .local ? "terminal" : "network")
                .foregroundStyle(Color(rgb: theme.accent))
                .accessibilityHidden(true)
            Text(verbatim: session.title.isEmpty ? session.name : session.title)
                .lineLimit(1)
                .truncationMode(.middle)
                .layoutPriority(-1)
            Text(statusText)
                .font(.caption)
                .fixedSize()
                .foregroundStyle(Color(rgb: theme.color(of: session.state)))
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Color(rgb: theme.pill), in: Capsule())
                .accessibilityIdentifier("status")
            Text(verbatim: "PTY \(session.size.columns)×\(session.size.rows)")
                .font(.caption.monospaced())
                .fixedSize()
                .foregroundStyle(Color(rgb: theme.accent))
            Spacer(minLength: 0)
            Button { session.copyScreen() } label: { Image(systemName: "doc.on.doc") }
                .help("Copy the text on screen")
                .accessibilityLabel("Copy the text on screen")
                .accessibilityIdentifier("copyScreen")
        }
        .foregroundStyle(Color(rgb: theme.foreground))
        .padding(.horizontal, 12)
        .frame(height: 40)
        .background(Color(rgb: theme.activeTab))
        .contentShape(Rectangle())
        .onTapGesture { workspace.select(session.id) }
    }

    private func problem(_ reason: String) -> some View {
        VStack(spacing: 12) {
            Text(verbatim: reason)
                .multilineTextAlignment(.leading)
                .textSelection(.enabled)
                .accessibilityIdentifier("problem")
            HStack {
                Button("Close Tab") { workspace.close(session.id) }
                Button("Connect Again…") { workspace.reopen(session) }
            }
        }
        .padding(20)
        .frame(maxWidth: 440)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
        .padding()
    }

    private var statusText: LocalizedStringKey {
        switch session.state {
        case .starting: session.kind == .local ? "Starting" : "Connecting"
        case .running: "Running"
        case .ended: "Ended"
        case .failed: "Not connected"
        }
    }
}

private struct EmptyPane: View {
    let workspace: Workspace
    let pane: PaneLayout.Pane

    var body: some View {
        VStack(spacing: 12) {
            Text("Open a tab, or drag one here").foregroundStyle(.secondary)
            Button("New Local Shell") { act { workspace.open(.local) } }
                .accessibilityIdentifier("openLocal\(pane.id)")
            Button("New Connection…") { act { workspace.form = .init(draft: ConnectionDraft()) } }
            if workspace.layout.panes.count > 1 {
                Button("Remove Split") { act { workspace.closeActive() } }
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .contentShape(Rectangle())
        .onTapGesture { workspace.activate(pane.id) }
    }

    private func act(_ action: () -> Void) {
        workspace.activate(pane.id)
        action()
    }
}

extension Theme {
    func color(of state: TerminalSession.State) -> UInt32 {
        switch state {
        case .starting: ansi[3]
        case .running: ansi[2]
        case .ended: foreground
        case .failed: ansi[1]
        }
    }
}
