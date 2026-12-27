import SwiftUI

/// The layout of Sutty for Windows: rail, and panes with tabs, information and terminal. Only
/// parts that work are shown.
struct MainView: View {
    @ObservedObject var workspace: Workspace
    @Environment(\.colorScheme) private var colorScheme

    private var theme: Theme { .matching(colorScheme) }

    var body: some View {
        HStack(spacing: 0) {
            VStack {
                Image("Logo")
                    .resizable()
                    .frame(width: 36, height: 36)
                    .accessibilityLabel("Sutty")
                Spacer()
            }
            .padding(.top, 12)
            .frame(width: 60)
            .background(Color(rgb: theme.rail))
            panes
        }
        .background(Color(rgb: theme.window))
        .sheet(item: $workspace.form) { form in
            ConnectionForm(draft: form.draft) { workspace.connect($0, in: form.session) }
        }
        .sheet(isPresented: $workspace.showsKnownHosts) { KnownHostsView() }
        .onAppear {
            if workspace.sessions.isEmpty, workspace.form == nil { workspace.open(.local) }
        }
    }

    private var panes: some View {
        GeometryReader { space in
            let places = workspace.layout.arrange(in: space.size)
            ZStack(alignment: .topLeading) {
                ForEach(workspace.layout.panes) { pane in
                    let place = places.panes[pane.id] ?? .zero
                    PaneView(workspace: workspace, pane: pane, theme: theme)
                        .frame(width: place.width, height: place.height)
                        .offset(x: place.minX, y: place.minY)
                }
                ForEach(places.boundaries) { BoundaryHandle(workspace: workspace, boundary: $0, theme: theme) }
            }
            .coordinateSpace(name: "panes")
            .onChange(of: space.size, initial: true) { _, size in workspace.area = size }
        }
    }
}

private struct BoundaryHandle: View {
    let workspace: Workspace
    let boundary: PaneLayout.Boundary
    let theme: Theme

    var body: some View {
        let isUpright = boundary.direction == .right
        Rectangle()
            .fill(Color(rgb: theme.window))
            .overlay(Rectangle().fill(.separator).frame(width: isUpright ? 1 : nil, height: isUpright ? nil : 1))
            .frame(width: boundary.bounds.width, height: boundary.bounds.height)
            .contentShape(Rectangle())
            .offset(x: boundary.bounds.minX, y: boundary.bounds.minY)
            .onHover { inside in
                if inside { (isUpright ? NSCursor.resizeLeftRight : .resizeUpDown).push() } else { NSCursor.pop() }
            }
            .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .named("panes")).onChanged { drag in
                let extent = isUpright ? drag.location.x - boundary.area.minX : drag.location.y - boundary.area.minY
                workspace.moveBoundary(boundary.id, to: extent - PaneLayout.boundary / 2)
            })
            .accessibilityHidden(true)
    }
}
