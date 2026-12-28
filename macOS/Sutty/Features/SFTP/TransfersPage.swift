import SwiftUI

/// Files of the selected tab, with the queue of all tabs below.
struct TransfersPage: View {
    @ObservedObject var workspace: Workspace
    let model: AppModel

    var body: some View {
        // The tab is observed by the view below, so its name and folder stay current.
        if let session = workspace.activeSession { Content(session: session, model: model).id(session.id) } else { Content.NoSession(model: model) }
    }

    private struct Content: View {
        @ObservedObject var session: TerminalSession
        let model: AppModel

        private var tooltip: String {
            if session.isRemote { T("선택한 SSH 연결의 원격 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.", "Remote files of the selected SSH connection. The queue below shows the work of all tabs.") }
            else if session.isTelnet { T("이 Mac의 로컬 파일입니다. Telnet 탭에서는 파일을 전송하지 않습니다.", "Local files of this Mac. Telnet tabs do not transfer files.") }
            else { T("이 Mac의 로컬 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.", "Local files of this Mac. The queue below shows the work of all tabs.") }
        }

        private var title: String {
            if let ssh = session.ssh { return "SSH · \(ssh.request.identity)" + (session.displayName.trimmed.isEmpty ? "" : " · \(session.displayName)") }
            return "\(session.isTelnet ? "Telnet" : T("로컬", "Local")) · \(session.name)"
        }

        var body: some View {
            Frame(title: title, tooltip: tooltip, browser: session.files, offersConnection: !session.isRemote && !session.isTelnet, model: model) {
                if let files = session.files {
                    FileBrowserView(files) { path in Task { await model.offerDirectory(path, of: session) } }
                } else { LocalBrowserView(files: model.localFiles(for: session), shellFolder: session.localFolder.isEmpty ? nil : session.localFolder) }
            }
        }

        struct NoSession: View {
            let model: AppModel
            var body: some View {
                Frame(title: T("이 Mac · 로컬 파일", "This Mac · local files"),
                      tooltip: T("이 Mac의 로컬 파일입니다. 아래 전송 큐는 모든 탭의 작업을 표시합니다.", "Local files of this Mac. The queue below shows the work of all tabs."),
                      browser: nil, offersConnection: true, model: model) { LocalBrowserView(files: model.localFiles(for: nil), shellFolder: nil) }
            }
        }
    }

    /// The files get most of the room. In a small window the page scrolls, so that some of them always show.
    private struct Frame<Files: View>: View {
        let title: String, tooltip: String, browser: FileBrowser?, offersConnection: Bool, model: AppModel
        @ViewBuilder let files: Files
        @Environment(\.palette) private var palette

        var body: some View {
            GeometryReader { space in
                let height = max(space.size.height, 600)
                ScrollView { content(queue: max(190, height * 0.3)).frame(height: height) }
            }
        }

        private func content(queue: CGFloat) -> some View {
            VStack(alignment: .leading, spacing: 12) {
                HStack {
                    Text(verbatim: title).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1).help(tooltip)
                    Spacer(minLength: 0)
                    if offersConnection {
                        Button(T("SSH 연결…", "Connect SSH…")) {
                            model.open(.home)
                            model.home.moveFocus(to: .host)
                        }
                        .buttonStyle(.sutty).help(T("원격 파일과 전송은 SSH 연결에서 사용할 수 있습니다.", "Remote files and transfers need an SSH connection."))
                    }
                }
                files.background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 10))
                    .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(palette[.cardBorder])).frame(maxHeight: .infinity)
                VStack(alignment: .leading, spacing: 4) {
                    Title(T("전송 큐", "Transfer queue"), size: 14).padding([.horizontal, .top], 12)
                    TransferCenterView(isCompact: true)
                }
                .card(padding: 0).frame(height: queue)
                .fileDrop(hint: { browser?.queueHint($0) }, drop: { browser?.dropOnQueue($0) })
            }
            .padding(12)
        }
    }
}
