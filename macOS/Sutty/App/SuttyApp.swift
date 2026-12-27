import SwiftUI

@main
struct SuttyApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate

    var body: some Scene {
        // One window, as on Windows. Closing it ends the app and its shell.
        Window("Sutty", id: "main") {
            MainView(session: delegate.session)
                .frame(minWidth: 560, minHeight: 360)
        }
        .defaultSize(width: 1100, height: 720)
        .commands {
            CommandGroup(after: .newItem) {
                Button("Restart Shell") { delegate.session.restart() }
                    .keyboardShortcut("r")
            }
            CommandGroup(after: .pasteboard) {
                Divider()
                Button("Find…") { TerminalFind.show() }
                    .keyboardShortcut("f")
            }
        }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    let session = LocalSession()

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }

    // Quit only after the shell has been told to end, and forced to if it does not.
    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        Task {
            await session.close()
            sender.reply(toApplicationShouldTerminate: true)
        }
        return .terminateLater
    }
}
