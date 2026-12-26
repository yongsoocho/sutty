import SwiftUI

@main
struct SuttyApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate

    var body: some Scene {
        // One window, as on Windows. Closing it ends the app and its sessions.
        Window("Sutty", id: "main") {
            MainView(workspace: delegate.workspace)
                .frame(minWidth: 560, minHeight: 360)
        }
        .defaultSize(width: 1100, height: 720)
        .commands { WorkspaceCommands(workspace: delegate.workspace) }
    }
}

/// App shortcuts use Command only. Control belongs to the terminal.
private struct WorkspaceCommands: Commands {
    @ObservedObject var workspace: Workspace

    var body: some Commands {
        CommandGroup(replacing: .newItem) {
            Button("New Local Shell") { workspace.open(.local) }
                .keyboardShortcut("t")
                .disabled(!workspace.canOpen)
            Button("New Connection…") { workspace.form = .init(draft: ConnectionDraft()) }
                .keyboardShortcut("n")
                .disabled(!workspace.canOpen)
            Divider()
            Button("Reconnect or Restart") { workspace.activeSession.map(workspace.reopen) }
                .keyboardShortcut("r")
                .disabled(workspace.activeSession == nil)
            Button("Known Hosts…") { workspace.showsKnownHosts = true }
        }
        CommandGroup(replacing: .saveItem) {
            Button("Close Tab") { workspace.closeActive() }
                .keyboardShortcut("w")
                .disabled(workspace.sessions.isEmpty && workspace.layout.panes.count == 1)
            Button("Close Window") { NSApp.keyWindow?.performClose(nil) }
                .keyboardShortcut("w", modifiers: [.command, .shift])
        }
        CommandGroup(after: .pasteboard) {
            Divider()
            Button("Find…") { TerminalFind.show() }
                .keyboardShortcut("f")
        }
        CommandMenu("Panes") {
            Button("Split Right") { workspace.split(.right) }
                .keyboardShortcut("d")
                .disabled(workspace.splitCheck(.right) != .allowed)
            Button("Split Down") { workspace.split(.down) }
                .keyboardShortcut("d", modifiers: [.command, .shift])
                .disabled(workspace.splitCheck(.down) != .allowed)
            Button("Join Newest Split") { workspace.merge() }
                .keyboardShortcut("j", modifiers: [.command, .shift])
                .disabled(workspace.layout.panes.count == 1)
            Divider()
            focus("Pane to the Left", .left, .leftArrow)
            focus("Pane to the Right", .right, .rightArrow)
            focus("Pane Above", .up, .upArrow)
            focus("Pane Below", .down, .downArrow)
            Divider()
            ForEach(1..<10) { number in
                Button((number == 9 ? "Last Tab" : "Tab \(number)") as LocalizedStringKey) { workspace.select(number: number) }
                    .keyboardShortcut(KeyEquivalent(Character("\(number)")))
                    .disabled(workspace.sessions.count < (number == 9 ? 1 : number))
            }
        }
    }

    private func focus(_ title: LocalizedStringKey, _ direction: FocusDirection, _ key: KeyEquivalent) -> some View {
        Button(title) { workspace.focus(direction) }
            .keyboardShortcut(key, modifiers: [.command, .option])
            .disabled(workspace.layout.panes.count == 1)
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    let workspace = Workspace()

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    // A link only fills in the form. The user decides whether to connect.
    func application(_ application: NSApplication, open urls: [URL]) {
        if let link = urls.lazy.compactMap(ConnectionLink.init).first { workspace.open(link) }
    }

    // Quit only after every shell has been told to end, and forced to if it does not.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        Task {
            await workspace.closeAll()
            sender.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }
}
