import SwiftUI

/// The saved host keys. Removing one is the only way to accept a changed key.
struct KnownHostsView: View {
    var store = KnownHosts.shared
    @State private var entries: [KnownHosts.Entry] = []
    @State private var problem: String?
    @State private var selection: Endpoint?
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Known Hosts").font(.headline)
            if let problem { Label(problem, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange) }
            Table(entries, selection: $selection) {
                TableColumn("Server") { Text(verbatim: $0.endpoint.description) }.width(min: 120, ideal: 160)
                TableColumn("Type") { Text(verbatim: $0.key.type) }.width(min: 80, ideal: 100)
                TableColumn("Fingerprint") { Text(verbatim: $0.key.fingerprint).font(.body.monospaced()) }
            }
            HStack {
                Button("Remove", role: .destructive) { remove() }.disabled(selection == nil)
                Spacer()
                Button("Done") { dismiss() }.keyboardShortcut(.defaultAction)
            }
        }
        .padding()
        .frame(width: 720, height: 360)
        .onAppear(perform: load)
    }

    private func load() {
        do {
            entries = try store.entries().sorted { $0.endpoint.host < $1.endpoint.host }
            problem = nil
        } catch {
            problem = ConnectionFailure.knownHosts(error.localizedDescription).localizedDescription
        }
    }

    private func remove() {
        guard let selection else { return }
        do { try store.remove(selection) } catch { problem = error.localizedDescription }
        load()
    }
}
