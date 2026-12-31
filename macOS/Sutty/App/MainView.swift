import SwiftUI

/// The window: the rail, the panes with their tabs, and the open page beside or below them.
struct MainView: View {
    @ObservedObject var model: AppModel
    @ObservedObject var workspace: Workspace
    @ObservedObject private var settings = SettingsStore.shared
    @ObservedObject private var notices = Notices.shared
    @ObservedObject private var dialogs = DialogCenter.shared
    @State private var isFullScreen = false

    static let rail: CGFloat = 48
    /// The strip with the tabs, and with the window's buttons at its left end.
    static let strip: CGFloat = 38

    init(model: AppModel) { (self.model, workspace) = (model, model.workspace) }

    var body: some View {
        let palette = Palette.of(ThemeCatalog.application(settings.current.theme))
        GeometryReader { space in
            HStack(spacing: 0) {
                Rail(model: model, topInset: isFullScreen ? 12 : Self.strip).frame(width: Self.rail)
                content(CGSize(width: max(0, space.size.width - Self.rail), height: space.size.height), palette)
            }
        }
        .background(palette[.appBg])
        .overlay(alignment: .bottom) {
            if let text = notices.text {
                Text(verbatim: text).font(.system(size: 13)).foregroundStyle(palette[.textPrimary]).padding(.horizontal, 14).padding(.vertical, 8)
                    .background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 8)).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
                    .padding(16).padding(.bottom, 20).allowsHitTesting(false)
            }
        }
        .overlay { DialogHost(dialogs: dialogs) }
        .ignoresSafeArea()
        .environment(\.palette, palette)
        .tint(palette[.controlAccentFill])
        .preferredColorScheme(palette.theme.isDark ? .dark : .light)
        .background(WindowSetup(palette: palette, isFullScreen: $isFullScreen))
        .task { await model.start() }
    }

    // MARK: Layout

    @ViewBuilder
    private func content(_ size: CGSize, _ palette: Palette) -> some View {
        // Settings and Multi Command lie over the terminals. The tabs stay in view above them.
        let isStacked = model.page != nil && !model.coversTerminals && size.width + Self.rail < Self.stackedBelow
        let layout = isStacked ? AnyLayout(VStackLayout(spacing: 0)) : AnyLayout(HStackLayout(spacing: 0))
        let width = panelWidth(size.width)
        layout {
            PaneArea(workspace: workspace, model: model, leadingInset: isFullScreen ? 0 : 30)
                .environment(\.terminalsAreCovered, model.coversTerminals)
                .overlay {
                    if model.page == .multi {
                        MultiSessionGrid(workspace: workspace, multi: model.multi).padding(.top, Self.strip)
                    } else if model.page == .settings {
                        settingsPage(palette).padding(.top, Self.strip)
                    }
                }
            if let page = model.page, page != .settings {
                // The files page has the close button in its own first line, beside the name of the server.
                let ownsHeader = page == .transfers && !isStacked && size.height >= 560
                panel(page, palette, isStacked: isStacked, ownsHeader: ownsHeader)
                    .frame(width: isStacked ? nil : width, height: isStacked ? size.height / 2.2 : nil)
                    .overlay(alignment: .leading) { if !isStacked { splitter(size.width) } }
            }
        }
    }

    private func settingsPage(_ palette: Palette) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            Button(T("← 셸로 돌아가기", "← Back to shell")) { model.closePage() }
                .buttonStyle(.sutty(.standard, height: 32, fills: true)).frame(width: 132)
                // Escape belongs to a question that is open over the page.
                .keyboardShortcut(.cancelAction).disabled(dialogs.current != nil).padding(.horizontal, 16).padding(.vertical, 10)
            SettingsPage(model: model)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading).background(palette[.panelBg])
        .accessibilityElement(children: .contain).accessibilityIdentifier("panel.settings")
    }

    private func bounds(_ width: CGFloat) -> ClosedRange<CGFloat> {
        if model.page == .multi {
            let least = min(280, width * 0.45)
            return least...min(600, max(least, width * 0.4))
        }
        return 300...min(800, max(300, width - 520))
    }

    private func panelWidth(_ width: CGFloat) -> CGFloat {
        let bounds = bounds(width)
        let wanted = Self.panelWidth(chosen: model.panelWidth, window: model.page == .multi ? 0 : width + Self.rail)
        return min(max(wanted, bounds.lowerBound), bounds.upperBound)
    }

    /// A panel beside the terminals goes below them in a window that is narrower than this.
    static let stackedBelow: CGFloat = 1100

    /// The width the user dragged the panel to. Until then a wide window gives it more room. Multi Command passes no window.
    static func panelWidth(chosen: CGFloat, window: CGFloat) -> CGFloat { chosen > 0 ? chosen : window >= 1600 ? 420 : 316 }

    private func splitter(_ width: CGFloat) -> some View {
        Color.clear.frame(width: 8).contentShape(Rectangle()).padding(.top, Self.strip).offset(x: -4)
            .onHover { inside in if inside { NSCursor.resizeLeftRight.push() } else { NSCursor.pop() } }
            .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global).onChanged { drag in
                let start = panelStart ?? panelWidth(width)
                panelStart = start
                let bounds = bounds(width)
                model.resizePanel(to: min(max(start - drag.translation.width, bounds.lowerBound), bounds.upperBound))
            }.onEnded { _ in panelStart = nil })
            .accessibilityElement().accessibilityLabel(T("보조 패널 크기 조절", "Resize side panel"))
    }

    @State private var panelStart: CGFloat?

    /// What the first line of a page says beside its close button (R27 P01). The other pages have a line of their own.
    static func title(_ page: AppModel.Page) -> String? {
        switch page {
        case .home, .hosts: page.title
        case .commands: T("명령 모음집", "Command library")
        default: nil
        }
    }

    private func panel(_ page: AppModel.Page, _ palette: Palette, isStacked: Bool, ownsHeader: Bool) -> some View {
        VStack(spacing: 0) {
            if !isStacked { WindowDragArea().frame(height: Self.strip).background(palette[.appBg]) }
            VStack(spacing: 0) {
                if !ownsHeader {
                    HStack(spacing: 8) {
                        // The header of the chat has its own space in the middle. A second one would take half of it.
                        if page == .assistant { AssistantHeader(chats: model.chats) } else {
                            if let title = Self.title(page) { Title(title, size: 15).lineLimit(1).padding(.leading, 8).accessibilityAddTraits(.isHeader) }
                            Spacer(minLength: 0)
                        }
                        PanelCloseButton(model: model)
                    }
                    .padding(.horizontal, 8).padding(.vertical, 4)
                }
                Group {
                    switch page {
                    case .home: HomeView(form: model.home)
                    case .hosts: HostListView(list: model.hosts)
                    case .transfers: TransfersPage(workspace: workspace, model: model, closesPanel: ownsHeader)
                    case .commands:
                        VStack(alignment: .leading, spacing: 10) {
                            if let session = workspace.activeSession, !session.isRemote, !session.isTelnet {
                                Note(T("기본 명령은 Linux 서버용입니다. 이 Mac에서는 일부가 실행되지 않습니다.", "The built-in commands are for Linux servers. Some do not work on this Mac."))
                            }
                            CommandPanel(target: workspace.activeSession, model: model, showsTitle: false)
                        }
                        .padding(EdgeInsets(top: 8, leading: 16, bottom: 12, trailing: 16))
                    case .assistant: AssistantView(chats: model.chats, workspace: workspace)
                    case .multi: MultiCommandView(multi: model.multi, transfers: .shared)
                    case .settings: EmptyView()
                    }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            }
            .background(palette[.sidePanelBg])
            .overlay(alignment: isStacked ? .top : .leading) {
                Rectangle().fill(palette[.shellBorder]).frame(width: isStacked ? nil : 1, height: isStacked ? 1 : nil).allowsHitTesting(false)
            }
        }
        .accessibilityElement(children: .contain).accessibilityIdentifier("panel.\(page)")
    }
}

/// Closes the page beside the terminals. The files page shows it at the end of its own first line.
struct PanelCloseButton: View {
    let model: AppModel
    @State private var isHovered = false
    @Environment(\.palette) private var palette

    var body: some View {
        Button { model.closePage() } label: {
            Image(systemName: "xmark").font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.textPrimary]).frame(width: 37, height: 26)
                .background(palette[isHovered ? .cardBgHover : .cardBg], in: RoundedRectangle(cornerRadius: 7))
                .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.cardBorder])).contentShape(Rectangle())
        }
        .buttonStyle(.plain).onHover { isHovered = $0 }
        .named(T("보조 패널 닫기", "Close supporting pane")).accessibilityIdentifier("closePanel")
    }
}

private struct Rail: View {
    @ObservedObject var model: AppModel
    let topInset: CGFloat
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(spacing: 4) {
            WindowDragArea().frame(height: topInset).background(palette[.appBg])
            Logo().frame(width: 24, height: 24).padding(.bottom, 8)
            ForEach(AppModel.Page.allCases, id: \.self) { page in item(page) }
            Spacer(minLength: 0)
        }
        .background(palette[.railBg]).overlay(alignment: .trailing) { Rectangle().fill(palette[.shellBorder]).frame(width: 1).padding(.top, topInset > 20 ? topInset : 0) }
        .accessibilityElement(children: .contain).accessibilityLabel(T("앱 메뉴", "App menu"))
    }

    private func item(_ page: AppModel.Page) -> some View {
        let isSelected = model.page == page
        return RailButton(symbol: page.symbol, isSelected: isSelected) { page == .hosts ? model.openHostsAndSearch() : model.toggle(page) }
            .help("⌥⌘\(page.rawValue) · \(page.title)").accessibilityLabel(page.title).accessibilityAddTraits(isSelected ? .isSelected : [])
            .accessibilityIdentifier("rail.\(page)")
    }
}

private struct RailButton: View {
    let symbol: String
    let isSelected: Bool
    let action: () -> Void
    @State private var isHovered = false
    @Environment(\.palette) private var palette

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 15)).foregroundStyle(palette[isSelected ? .selectionForeground : .textFaint]).frame(width: 40, height: 36)
                .background(isSelected ? palette[.selectionBg] : isHovered ? palette[.cardBgHover] : .clear, in: RoundedRectangle(cornerRadius: 8))
                .overlay(alignment: .leading) {
                    if isSelected { RoundedRectangle(cornerRadius: 2).fill(palette.accentIndicator).frame(width: 3, height: 16) }
                }
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain).onHover { isHovered = $0 }
    }
}

// MARK: - Window

/// Settles what SwiftUI leaves open about its window.
private struct WindowSetup: NSViewRepresentable {
    let palette: Palette
    @Binding var isFullScreen: Bool

    final class Probe: NSView {
        var onWindow: (NSWindow) -> Void = { _ in }
        override func viewDidMoveToWindow() { if let window { onWindow(window) } }
    }

    final class Coordinator {
        var observers: [NSObjectProtocol] = []
        deinit { observers.forEach(NotificationCenter.default.removeObserver) }
    }

    func makeCoordinator() -> Coordinator { Coordinator() }

    func makeNSView(context: Context) -> Probe {
        let probe = Probe()
        let coordinator = context.coordinator
        probe.onWindow = { window in
            guard coordinator.observers.isEmpty else { return }
            // Tabs are dragged in the strip at the top, so only its free parts move the window.
            window.isMovable = false
            window.identifier = AppModel.windowID
            window.titlebarAppearsTransparent = true
            window.titleVisibility = .hidden
            window.tabbingMode = .disallowed
            window.isRestorable = false
            // The red button ends the app, as closing the window does on Windows. ⌘W closes a tab.
            window.standardWindowButton(.closeButton)?.target = NSApp
            window.standardWindowButton(.closeButton)?.action = #selector(NSApplication.terminate(_:))
            // The window starts inside the usable part of its screen. Sutty chose this frame, so it is not saved as the user's.
            DispatchQueue.main.async { [weak window] in
                MainActor.assumeIsolated {
                    guard let window, !window.styleMask.contains(.fullScreen), let screen = (window.screen ?? NSScreen.main)?.visibleFrame else { return }
                    let placed = WindowSize.placed(window.frame, in: screen)
                    if placed != window.frame { window.setFrame(placed, display: true) }
                }
            }
            let center = NotificationCenter.default
            for (name, value) in [(NSWindow.willEnterFullScreenNotification, true), (NSWindow.willExitFullScreenNotification, false)] {
                coordinator.observers.append(center.addObserver(forName: name, object: window, queue: .main) { _ in isFullScreen = value })
            }
            coordinator.observers.append(center.addObserver(forName: NSWindow.didEndLiveResizeNotification, object: window, queue: .main) { [weak window] _ in
                MainActor.assumeIsolated {
                    guard let window, !window.styleMask.contains(.fullScreen), !window.isZoomed else { return }
                    let size = window.contentLayoutRect.size
                    SettingsStore.shared.change {
                        $0.mainWindowWidth = Int(size.width)
                        $0.mainWindowHeight = Int(window.frame.height)
                    }
                }
            })
        }
        return probe
    }

    func updateNSView(_ probe: Probe, context: Context) { probe.window?.backgroundColor = NSColor(palette[.appBg]) }
}
