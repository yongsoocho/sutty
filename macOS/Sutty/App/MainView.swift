import SwiftUI

/// The layout of Sutty for Windows: rail, tab, information row, terminal. Only parts that work
/// are shown.
struct MainView: View {
    @ObservedObject var session: LocalSession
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

            VStack(spacing: 0) {
                tab
                information
                TerminalPane(view: session.view)
                    .padding(.leading, 6)
                    .background(Color(rgb: theme.background))
            }
        }
        .background(Color(rgb: theme.window))
        .onAppear { session.start() }
    }

    private var tab: some View {
        HStack(spacing: 8) {
            Circle()
                .fill(Color(rgb: statusColor))
                .frame(width: 8, height: 8)
            Text(verbatim: session.shellName)
                .foregroundStyle(Color(rgb: theme.primaryText))
        }
        .padding(.horizontal, 14)
        .frame(height: 34)
        .background(Color(rgb: theme.activeTab), in: UnevenRoundedRectangle(topLeadingRadius: 8, topTrailingRadius: 8))
        .padding([.top, .leading], 8)
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .combine)
    }

    private var information: some View {
        HStack(spacing: 10) {
            Image(systemName: "terminal")
                .foregroundStyle(Color(rgb: theme.accent))
                .accessibilityHidden(true)
            Text(verbatim: session.title.isEmpty ? session.shellName : session.title)
                .lineLimit(1)
                .truncationMode(.middle)
            Text(statusText)
                .font(.caption)
                .foregroundStyle(Color(rgb: statusColor))
                .padding(.horizontal, 8)
                .padding(.vertical, 3)
                .background(Color(rgb: theme.pill), in: Capsule())
                .accessibilityIdentifier("status")
            Text(verbatim: "PTY \(session.size.columns)×\(session.size.rows)")
                .font(.caption.monospaced())
                .foregroundStyle(Color(rgb: theme.accent))
            Spacer()
            if !session.isRunning {
                Button("Restart Shell") { session.restart() }
            }
            Button { session.copyScreen() } label: { Image(systemName: "doc.on.doc") }
                .help("Copy the text on screen")
                .accessibilityLabel("Copy the text on screen")
                .accessibilityIdentifier("copyScreen")
        }
        .foregroundStyle(Color(rgb: theme.foreground))
        .padding(.horizontal, 12)
        .frame(height: 40)
        .background(Color(rgb: theme.activeTab))
    }

    private var statusText: LocalizedStringKey {
        switch session.state {
        case .starting: "Starting"
        case .running: "Running"
        case .ended: "Ended"
        case .failed(let reason): "Not available: \(reason)"
        }
    }

    private var statusColor: UInt32 {
        switch session.state {
        case .starting: theme.ansi[3]
        case .running: theme.ansi[2]
        case .ended: theme.foreground
        case .failed: theme.ansi[1]
        }
    }
}
