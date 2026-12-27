import SwiftUI
import UniformTypeIdentifiers

extension UTType {
    /// A tab that is dragged inside this window.
    static let suttyTab = UTType(exportedAs: "io.github.yongsoocho.sutty.tab")
}

/// All panes, with the borders between them that can be dragged.
struct PaneArea: View {
    @ObservedObject var workspace: Workspace
    let model: AppModel
    /// Room for the window's buttons, left of the first tab.
    var leadingInset: CGFloat = 0
    @Environment(\.palette) private var palette

    var body: some View {
        GeometryReader { space in
            let size = space.size
            let arrangement = workspace.layout.arrange(in: size)
            ZStack(alignment: .topLeading) {
                palette[.panelBg]
                ForEach(workspace.layout.panes) { pane in
                    if let frame = arrangement.panes[pane.id] {
                        PaneView(workspace: workspace, model: model, pane: pane, inset: frame.minX < 1 && frame.minY < 1 ? leadingInset : 0,
                                 isTop: frame.minY < 1)
                            .frame(width: frame.width, height: frame.height).offset(x: frame.minX, y: frame.minY)
                    }
                }
                ForEach(arrangement.boundaries) { boundary in BoundaryHandle(workspace: workspace, boundary: boundary) }
                if workspace.sessions.isEmpty, workspace.layout.panes.count == 1 {
                    VStack(spacing: 10) {
                        Text(verbatim: T("로컬 셸을 시작하는 중입니다", "Starting a local shell")).font(.system(size: 14, weight: .semibold)).foregroundStyle(palette[.textPrimary])
                        Text(verbatim: T("+ 메뉴에서 로컬 셸을 열 수 있습니다.", "Open a local shell from the + menu.")).font(.system(size: 12)).foregroundStyle(palette[.textMuted])
                    }
                    .frame(width: size.width, height: size.height).allowsHitTesting(false)
                }
            }
            .onAppear { workspace.area = size }
            .onChange(of: size) { workspace.area = size }
        }
        .clipped()
    }
}

private struct BoundaryHandle: View {
    let workspace: Workspace
    let boundary: PaneLayout.Boundary
    @State private var start: CGFloat?
    @State private var isHovered = false
    @Environment(\.palette) private var palette

    var body: some View {
        let isVertical = boundary.direction == .right
        let line = boundary.bounds
        ZStack {
            Rectangle().fill(palette[isHovered || start != nil ? .accentTeal : .shellBorder]).frame(width: isVertical ? 1 : nil, height: isVertical ? nil : 1)
        }
        .frame(width: isVertical ? 8 : line.width, height: isVertical ? line.height : 8)
        .contentShape(Rectangle())
        .onHover { inside in
            isHovered = inside
            if inside { (isVertical ? NSCursor.resizeLeftRight : .resizeUpDown).push() } else { NSCursor.pop() }
        }
        .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global).onChanged { drag in
            let begin = start ?? (isVertical ? line.minX - boundary.area.minX : line.minY - boundary.area.minY)
            start = begin
            workspace.moveBoundary(boundary.id, to: begin + (isVertical ? drag.translation.width : drag.translation.height))
        }.onEnded { _ in start = nil })
        .offset(x: isVertical ? line.midX - 4 : line.minX, y: isVertical ? line.minY : line.midY - 4)
        .accessibilityElement().accessibilityLabel(T("분할 영역 크기 조절", "Resize split panes"))
    }
}

struct PaneView: View {
    @ObservedObject var workspace: Workspace
    let model: AppModel
    let pane: PaneLayout.Pane
    let inset: CGFloat
    let isTop: Bool
    private let stripHeight: CGFloat = 38
    @State private var isTargeted = false
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            TabStrip(workspace: workspace, model: model, pane: pane, inset: inset).frame(height: stripHeight)
                .background { if isTop { WindowDragArea() } }.background(palette[.appBg])
            if let session = pane.selected.flatMap({ workspace.sessions[$0] }) {
                SessionContent(session: session, model: model).id(session.id)
            } else { empty }
        }
        .overlay {
            // With one pane there is nothing to tell apart. The border starts below the tabs, clear of the window's buttons.
            if workspace.layout.activePane == pane.id, workspace.layout.panes.count > 1 {
                Rectangle().strokeBorder(palette[.accentTeal]).padding(.top, stripHeight).allowsHitTesting(false)
            }
        }
        .simultaneousGesture(TapGesture().onEnded { workspace.activate(pane.id) })
        .accessibilityElement(children: .contain).accessibilityLabel(T("분할 영역", "Split pane")).accessibilityIdentifier("pane\(pane.id)")
    }

    private var empty: some View {
        VStack(spacing: 10) {
            if workspace.layout.panes.count > 1 {
                Text(verbatim: T("+로 새 탭을 열거나 탭을 여기로 드래그하세요", "Open a tab with + or drag one here")).font(.system(size: 13))
                    .foregroundStyle(palette[.textMuted]).multilineTextAlignment(.center)
                Button(T("분할 해제", "Remove split")) {
                    workspace.activate(pane.id)
                    workspace.closeActive()
                }
                .buttonStyle(.sutty)
            }
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity).background(palette[isTargeted ? .selectionBg : .panelBg]).contentShape(Rectangle())
        .onTapGesture { workspace.activate(pane.id) }
        .onDrop(of: [.suttyTab], isTargeted: $isTargeted) { providers in
            TabDrag.drop(providers) { workspace.move($0, to: pane.id) }
        }
    }
}

/// What a dragged tab carries: its identifier. Only this window understands it.
enum TabDrag {
    static func provider(_ id: UUID) -> NSItemProvider {
        let provider = NSItemProvider()
        provider.registerDataRepresentation(forTypeIdentifier: UTType.suttyTab.identifier, visibility: .ownProcess) { done in
            done(Data(id.uuidString.utf8), nil)
            return nil
        }
        return provider
    }

    static func drop(_ providers: [NSItemProvider], _ body: @escaping @MainActor (UUID) -> Void) -> Bool {
        guard let provider = providers.first(where: { $0.hasItemConformingToTypeIdentifier(UTType.suttyTab.identifier) }) else { return false }
        _ = provider.loadDataRepresentation(forTypeIdentifier: UTType.suttyTab.identifier) { data, _ in
            guard let id = data.flatMap({ UUID(uuidString: String(decoding: $0, as: UTF8.self)) }) else { return }
            Task { @MainActor in body(id) }
        }
        return true
    }
}

private struct TabFrames: PreferenceKey {
    static let defaultValue: [UUID: CGRect] = [:]
    static func reduce(value: inout [UUID: CGRect], nextValue: () -> [UUID: CGRect]) { value.merge(nextValue()) { $1 } }
}

/// The tabs of one pane, then the buttons for a new tab and for splitting.
private struct TabStrip: View {
    @ObservedObject var workspace: Workspace
    @ObservedObject var model: AppModel
    let pane: PaneLayout.Pane
    let inset: CGFloat
    @State private var frames: [UUID: CGRect] = [:]
    @State private var mark: Int?
    @Environment(\.palette) private var palette

    var body: some View {
        HStack(alignment: .bottom, spacing: 4) {
            ScrollViewReader { scroll in
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(alignment: .bottom, spacing: 0) {
                        ForEach(pane.tabs, id: \.self) { id in
                            if let session = workspace.sessions[id] {
                                TabLabel(session: session, isSelected: pane.selected == id, model: model).id(id)
                                    .background(GeometryReader { Color.clear.preference(key: TabFrames.self, value: [id: $0.frame(in: .named("strip\(pane.id)"))]) })
                                    .onDrag { TabDrag.provider(id) }
                            }
                        }
                    }
                }
                .frame(maxWidth: width).fixedSize(horizontal: false, vertical: true)
                .onChange(of: pane.selected) { if let id = pane.selected { scroll.scrollTo(id) } }
                // A split leaves less room. The selected tab stays in it.
                .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { _ in if let id = pane.selected { scroll.scrollTo(id) } }
            }
            newTab
            SplitMenu(workspace: workspace, model: model, pane: pane.id)
            Spacer(minLength: 0)
        }
        .padding(.leading, 8 + inset).padding(.trailing, 8).frame(maxHeight: .infinity, alignment: .bottom)
        .coordinateSpace(name: "strip\(pane.id)")
        .onPreferenceChange(TabFrames.self) { frames = $0 }
        .overlay(alignment: .bottomLeading) {
            if let mark { Rectangle().fill(palette[.accentTeal]).frame(width: 2, height: 28).offset(x: position(of: mark) - 1, y: -2).allowsHitTesting(false) }
        }
        .onDrop(of: [.suttyTab], delegate: StripDrop(place: place, mark: $mark) { id, index in
            // A tab from the left of the mark leaves a gap behind.
            let old = pane.tabs.firstIndex(of: id)
            workspace.move(id, to: pane.id, at: old.map { $0 < index } == true ? index - 1 : index)
        })
        .accessibilityElement(children: .contain)
    }

    private func place(_ x: CGFloat) -> Int { pane.tabs.firstIndex { x < frames[$0]?.midX ?? 0 } ?? pane.tabs.count }

    private func position(of index: Int) -> CGFloat {
        if index < pane.tabs.count { return frames[pane.tabs[index]]?.minX ?? 0 }
        return pane.tabs.last.flatMap { frames[$0]?.maxX } ?? 8 + inset
    }

    /// As much as the tabs need, so that the buttons follow the last one.
    private var width: CGFloat { pane.tabs.reduce(0) { $0 + (frames[$1]?.width ?? 88) } }

    private var newTab: some View {
        Button {
            workspace.activate(pane.id)
            model.showsNewTabMenu = true
        } label: { Image(systemName: "plus").font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.textPrimary]) }
            .buttonStyle(.sutty(.iconPlain, height: 28)).named(T("새 탭 메뉴 (⌘T)", "New tab menu (⌘T)")).accessibilityIdentifier("newTab").padding(.bottom, 3)
            .popover(isPresented: Binding { model.showsNewTabMenu && workspace.layout.activePane == pane.id } set: { model.showsNewTabMenu = $0 }, arrowEdge: .bottom) {
                NewTabMenu(model: model).environment(\.palette, palette)
            }
    }
}

private struct StripDrop: DropDelegate {
    let place: (CGFloat) -> Int
    @Binding var mark: Int?
    let drop: (UUID, Int) -> Void

    func validateDrop(info: DropInfo) -> Bool { info.hasItemsConforming(to: [.suttyTab]) }
    func dropUpdated(info: DropInfo) -> DropProposal? {
        mark = place(info.location.x)
        return DropProposal(operation: .move)
    }
    func dropExited(info: DropInfo) { mark = nil }
    func performDrop(info: DropInfo) -> Bool {
        let index = place(info.location.x)
        mark = nil
        return TabDrag.drop(info.itemProviders(for: [.suttyTab])) { drop($0, index) }
    }
}

private struct TabLabel: View {
    @ObservedObject var session: TerminalSession
    let isSelected: Bool
    let model: AppModel
    @State private var isHovered = false
    @Environment(\.palette) private var palette

    var body: some View {
        let shape = UnevenRoundedRectangle(topLeadingRadius: 8, topTrailingRadius: 8)
        HStack(spacing: 8) {
            Group { if let ssh = session.ssh { SSHDot(ssh: ssh) } else { Circle().fill(palette[dot]) } }.frame(width: 7, height: 7)
            Text(verbatim: session.name).font(.system(size: 12, weight: .semibold)).foregroundStyle(palette[isSelected ? .textPrimary : .textMuted]).lineLimit(1)
                .frame(maxWidth: 240).fixedSize()
            if !session.isRemote, !session.isTelnet {
                Text(verbatim: TerminalSession.machine).font(.system(size: 11)).foregroundStyle(palette[.textFaint]).lineLimit(1).fixedSize()
            }
            IconButton("xmark", T("탭 닫기", "Close tab"), size: 20, fontSize: 9, isPlain: true) { Task { await model.close(session.id) } }
        }
        .padding(.leading, 12).padding(.trailing, 6).frame(minWidth: 88, minHeight: 32, maxHeight: 32)
        .background(isSelected ? palette[.panelBg] : isHovered ? palette[.cardBgHover] : .clear, in: shape)
        .overlay { if isSelected { shape.strokeBorder(palette[.cardBorder]).mask(alignment: .top) { Rectangle().padding(.bottom, 1) } } }
        .contentShape(Rectangle())
        .onHover { isHovered = $0 }
        .onTapGesture { model.choose(session.id) }
        .help(session.identity.tooltip)
        .accessibilityElement(children: .contain)
        .accessibilityLabel(session.name).accessibilityAddTraits(isSelected ? [.isButton, .isSelected] : .isButton)
        .accessibilityAction { model.choose(session.id) }
        .accessibilityIdentifier("tab")
    }

    private var dot: Palette.Role {
        switch session.state {
        case .open: .statusGreen
        case .opening: .statusAmber
        case .failed: .statusRed
        case .closed: .statusIdle
        }
    }
}

private struct SSHDot: View {
    @ObservedObject var ssh: SSHSession
    @Environment(\.palette) private var palette

    var body: some View {
        let role: Palette.Role = switch ssh.state {
        case .connected: ssh.files == .unavailable ? .statusAmber : .statusGreen
        case .connecting, .disconnecting: .statusAmber
        case .failed: .statusRed
        case .disconnected: .statusIdle
        }
        Circle().fill(palette[role])
    }
}

// MARK: - Menus

struct MenuRow: View {
    let title: String
    var detail = ""
    var isBold = false
    let action: () -> Void
    @State private var isHovered = false
    @Environment(\.palette) private var palette
    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        Button(action: action) {
            HStack {
                Text(verbatim: title).font(.system(size: 12.5, weight: isBold ? .semibold : .regular)).foregroundStyle(palette[.textPrimary])
                Spacer(minLength: 24)
                Text(verbatim: detail).font(.system(size: 11)).foregroundStyle(palette[.textMuted])
            }
            .padding(.horizontal, 10).frame(height: 30).frame(maxWidth: .infinity)
            .background(isHovered && isEnabled ? palette[.selectionBg] : .clear, in: RoundedRectangle(cornerRadius: 5)).contentShape(Rectangle())
        }
        .buttonStyle(.plain).opacity(isEnabled ? 1 : 0.45).onHover { isHovered = $0 }.accessibilityLabel(title)
    }
}

struct NewTabMenu: View {
    @ObservedObject var model: AppModel
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            MenuRow(title: T("새 SSH 연결", "New SSH connection"), isBold: true) { act { model.open(.home); model.home.moveFocus(to: .host) } }
            MenuRow(title: T("저장 호스트 열기", "Open a saved host")) { act { model.open(.hosts) } }
            Line(role: .cardBorder).padding(.vertical, 4)
            MenuRow(title: T("로컬 셸 (\(ShellConfiguration.current(readsProfile: false).name))", "Local shell (\(ShellConfiguration.current(readsProfile: false).name))")) {
                act { Task { await model.openLocal() } }
            }
            MenuRow(title: T("로컬 bash", "Local bash")) { act { Task { await model.openLocal(.bash) } } }
            MenuRow(title: T("호스트 가져오기", "Import hosts")) { act { model.openSettings(.connection) } }
        }
        .padding(6).frame(width: 236).background(palette[.panelBg])
    }

    private func act(_ body: () -> Void) {
        model.showsNewTabMenu = false
        body()
    }
}

struct SplitMenu: View {
    @ObservedObject var workspace: Workspace
    let model: AppModel
    let pane: Int
    @ObservedObject private var settings = SettingsStore.shared
    @State private var isOpen = false
    @Environment(\.palette) private var palette

    var body: some View {
        Button {
            workspace.activate(pane)
            isOpen = true
        } label: { Image(systemName: "rectangle.split.2x1").font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.textPrimary]) }
            .buttonStyle(.sutty(.iconPlain, height: 28)).accessibilityLabel(T("화면 분할 메뉴", "Split menu")).help(help).accessibilityIdentifier("splitMenu").padding(.bottom, 3)
            .popover(isPresented: $isOpen, arrowEdge: .bottom) { menu.environment(\.palette, palette) }
    }

    private var help: String {
        func line(_ action: String, _ key: String) -> String { PaneShortcut.display(key).isEmpty ? action : "\(action) (\(PaneShortcut.display(key)))" }
        return [T("화면 분할 (최대 4열 × 2행)", "Split panes (up to 4 columns × 2 rows)"),
                line(T("오른쪽으로 분할", "Split right"), settings.current.splitPaneShortcut),
                line(T("아래로 분할", "Split down"), settings.current.splitPaneDownShortcut),
                line(T("마지막 분할 합치기", "Join the newest split"), settings.current.mergePaneShortcut)].joined(separator: "\n")
    }

    private var menu: some View {
        VStack(alignment: .leading, spacing: 0) {
            row(T("오른쪽으로 분할", "Split right"), settings.current.splitPaneShortcut, workspace.splitCheck(.right)) { model.split(.right) }
            row(T("아래로 분할", "Split down"), settings.current.splitPaneDownShortcut, workspace.splitCheck(.down)) { model.split(.down) }
            Line(role: .cardBorder).padding(.vertical, 4)
            MenuRow(title: T("마지막 분할 합치기", "Merge last split"), detail: PaneShortcut.display(settings.current.mergePaneShortcut)) {
                isOpen = false
                model.mergePanes()
            }
            .disabled(workspace.layout.panes.count == 1)
        }
        .padding(6).frame(width: 268).background(palette[.panelBg])
    }

    @ViewBuilder
    private func row(_ title: String, _ shortcut: String, _ check: PaneLayout.SplitCheck, _ action: @escaping () -> Void) -> some View {
        MenuRow(title: title, detail: PaneShortcut.display(shortcut)) {
            isOpen = false
            action()
        }
        .disabled(check != .allowed)
        if check != .allowed { Note(AppModel.describe(check), size: 10.5).padding(.horizontal, 10).padding(.bottom, 4) }
    }
}

/// Moves the window. The title bar itself does not, so that a tab can be dragged there.
struct WindowDragArea: NSViewRepresentable {
    final class DragView: NSView {
        override func mouseDown(with event: NSEvent) {
            guard let window else { return }
            if event.clickCount == 2 {
                let action = UserDefaults.standard.string(forKey: "AppleActionOnDoubleClick")
                if action == "Minimize" { window.miniaturize(nil) } else if action != "None" { window.zoom(nil) }
            } else { window.performDrag(with: event) }
        }
    }
    func makeNSView(context: Context) -> DragView { DragView() }
    func updateNSView(_ view: DragView, context: Context) {}
}
