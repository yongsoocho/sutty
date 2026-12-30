import SwiftUI

/// Files of the selected tab, with the queue of all tabs in one line below.
struct TransfersPage: View {
    @ObservedObject var workspace: Workspace
    let model: AppModel
    /// The panel has no line of its own for the button that closes it. The first line here then ends with that button.
    var closesPanel = false

    var body: some View {
        // The tab is observed by the view below, so its name and folder stay current.
        if let session = workspace.activeSession { Content(session: session, model: model, closesPanel: closesPanel).id(session.id) }
        else { Content.NoSession(model: model, closesPanel: closesPanel) }
    }

    private struct Content: View {
        @ObservedObject var session: TerminalSession
        let model: AppModel
        let closesPanel: Bool

        private var tooltip: String {
            if session.isTelnet { T("이 Mac의 로컬 파일입니다. Telnet 탭에서는 파일을 전송하지 않습니다.", "Local files of this Mac. Telnet tabs do not transfer files.") }
            else { T("이 Mac의 로컬 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.", "Local files of this Mac. The queue below shows the work of all tabs.") }
        }

        var body: some View {
            if let files = session.files {
                // The line of the server in the file lists names the tab. A second title would only repeat it.
                FileBrowserView(files, name: session.displayName, close: closesPanel ? AnyView(PanelCloseButton(model: model)) : nil, queue: .shared) { path in
                    Task { await model.offerDirectory(path, of: session) }
                }
            } else {
                LocalPage(title: "\(session.isTelnet ? "Telnet" : T("로컬", "Local")) · \(session.name)", tooltip: tooltip, offersConnection: !session.isTelnet,
                          model: model, closesPanel: closesPanel) {
                    LocalBrowserView(files: model.localFiles(for: session), shellFolder: session.localFolder.isEmpty ? nil : session.localFolder)
                }
            }
        }

        struct NoSession: View {
            let model: AppModel
            let closesPanel: Bool
            var body: some View {
                LocalPage(title: T("이 Mac · 로컬 파일", "This Mac · local files"),
                          tooltip: T("이 Mac의 로컬 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.", "Local files of this Mac. The queue below shows the work of all tabs."),
                          offersConnection: true, model: model, closesPanel: closesPanel) { LocalBrowserView(files: model.localFiles(for: nil), shellFolder: nil) }
            }
        }
    }

    /// A tab without a server: one line that names its shell, then the files of this Mac and the queue.
    private struct LocalPage<Files: View>: View {
        let title: String, tooltip: String, offersConnection: Bool, model: AppModel, closesPanel: Bool
        @ViewBuilder let files: Files
        @Environment(\.palette) private var palette

        var body: some View {
            GeometryReader { space in
                VStack(spacing: 0) {
                    HStack(spacing: 8) {
                        Text(verbatim: title).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1).help(title + "\n" + tooltip)
                        Spacer(minLength: 0)
                        if offersConnection {
                            Button(T("SSH 연결…", "Connect SSH…")) {
                                model.open(.home)
                                model.home.moveFocus(to: .host)
                            }
                            .buttonStyle(.sutty(.standard, height: 28)).help(T("원격 파일과 전송은 SSH 연결에서 사용할 수 있습니다.", "Remote files and transfers need an SSH connection."))
                        }
                        if closesPanel { PanelCloseButton(model: model) }
                    }
                    .padding(.leading, 12).padding(.trailing, 6).frame(height: 36)
                    FilePage(isShort: space.size.height < 480, needed: 360, least: 200, queue: .shared, browser: nil) { files } below: {}
                }
            }
        }
    }
}
