import SwiftUI

/// The server and this Mac in two lists, and what is on its way between them.
struct FileBrowserView: View {
    @ObservedObject var browser: FileBrowser
    @ObservedObject var ssh: SSHSession
    /// Opens a terminal in a folder of the server.
    let openTerminal: (String) -> Void
    /// What the saved host is called now. Without it the name the connection was made with.
    var name: String?
    /// The button that closes the panel. On the page of transfers it ends the line of the server.
    var close: AnyView?
    /// The queue of all tabs below the lists. The tools of a session have none.
    var queue: QueueFold?
    @ObservedObject private var fold: QueueFold
    /// Stands for the queue where the page has none. It never opens.
    private static let noQueue = QueueFold()
    /// What is typed as the folder of the server, and whether its tree shows. The menu in the line of the server needs both.
    @State private var typed = ""
    @State private var showsTree = false
    @Environment(\.palette) private var palette

    init(_ browser: FileBrowser, name: String? = nil, close: AnyView? = nil, queue: QueueFold? = nil, openTerminal: @escaping (String) -> Void) {
        (self.browser, ssh, self.name, self.close, self.queue, self.openTerminal) = (browser, browser.ssh, name, close, queue, openTerminal)
        fold = queue ?? Self.noQueue
    }

    var body: some View {
        GeometryReader { space in
            let isWide = space.size.width >= 900
            VStack(spacing: 0) {
                // Above what scrolls, so that the server is named whatever the lists show.
                if !isWide { title }
                FilePage(isShort: space.size.height < 480, needed: isWide ? 360 : 560, least: isWide ? 320 : fold.isOpen ? 400 : 560, queue: queue, browser: browser) {
                    lists(isWide)
                } below: {
                    if browser.showsEdits { RemoteEditsView(browser: browser).padding(8) }
                    // The open queue lists the same transfers. Twice they would leave no room for the buttons between the lists.
                    if !fold.isOpen, !browser.rows.isEmpty || browser.canResumeRestored { TransferRows(browser: browser) }
                    if let status = browser.status {
                        Text(verbatim: status).font(.system(size: 10.5)).foregroundStyle(palette[browser.isNotice ? .textMuted : .statusRed])
                            .fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
                            .help(browser.statusDetail).accessibilityHint(browser.statusDetail)
                            .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 10).padding(.vertical, 5)
                    }
                }
            }
        }
    }

    private var title: some View {
        RemoteTitle(browser: browser, ssh: ssh, name: (name ?? ssh.request.displayName).trimmed, typed: $typed, showsTree: $showsTree, close: close)
    }

    @ViewBuilder
    private func lists(_ isWide: Bool) -> some View {
        let local = LocalSide(browser: browser, files: browser.local)
        let remote = RemoteSide(browser: browser, ssh: ssh, path: $typed, showsTree: $showsTree, openTerminal: openTerminal)
        if isWide {
            HStack(spacing: 0) {
                local
                TransferBar(browser: browser, local: browser.local, isColumn: true).frame(width: 170)
                VStack(spacing: 0) {
                    title
                    remote
                }
            }
        } else {
            // One above the other, the server is always the upper one (R27 D4) and gets six parts of ten.
            GeometryReader { space in
                let rest = max(0, space.size.height - TransferBar.height)
                VStack(spacing: 0) {
                    remote.frame(height: rest * 0.6)
                    TransferBar(browser: browser, local: browser.local, isColumn: false).frame(height: TransferBar.height)
                    local.frame(height: rest * 0.4)
                }
            }
        }
    }
}

/// A page of files under its first line: the lists, what belongs to them, and the queue of all tabs where the page has one.
/// The lists share the height of a tall panel. A short one gives them the height they need and scrolls, so that every file,
/// the transfer buttons and the queue stay within reach (R27 D1).
struct FilePage<Lists: View, Below: View>: View {
    /// The whole page is lower than 480.
    let isShort: Bool
    /// The height of the lists on a short page.
    let needed: CGFloat
    /// Keep the lists usable even with an expanded queue. At 300 pt the lower list would have
    /// (300 - 46) × 0.4 - 36 - 36 - 26 = 3.6 pt left for its rows. Scroll the page instead.
    /// The 400 pt beside an open queue leave it 43.6 pt, which is one file and the start of the next.
    let least: CGFloat
    let queue: QueueFold?
    /// Takes what is dropped on the queue.
    let browser: FileBrowser?
    @ViewBuilder let lists: Lists
    @ViewBuilder let below: Below

    var body: some View {
        GeometryReader { space in
            let height = isShort ? needed : least
            ScrollViewReader { scroll in
                ScrollView {
                    VStack(spacing: 0) {
                        lists.frame(minHeight: height, idealHeight: height, maxHeight: .infinity)
                        below
                        if let queue {
                            // The queue can open below what is on screen.
                            QueueSection(fold: queue, height: isShort ? 260 : max(200, space.size.height * 0.4), browser: browser) {
                                withAnimation { scroll.scrollTo("queue", anchor: .bottom) }
                            }
                            .id("queue")
                        }
                    }
                    .frame(minHeight: space.size.height)
                }
            }
        }
    }
}

private extension View {
    /// A line of a list: its name or its tools.
    func fileLine(leading: CGFloat = 10) -> some View { padding(.leading, leading).padding(.trailing, 6).frame(height: 36) }
}

/// The buttons that copy the selection to the other side, and where it goes.
private struct TransferBar: View {
    static let height: CGFloat = 46

    @ObservedObject var browser: FileBrowser
    @ObservedObject var local: LocalFiles
    /// Between two lists that are side by side. Otherwise it is a line between an upper and a lower list.
    let isColumn: Bool
    @Environment(\.palette) private var palette

    var body: some View {
        let canDownload = browser.isReady && !browser.selection.isEmpty && !local.path.isEmpty
        let canUpload = browser.isReady && !local.selection.isEmpty
        let layout = isColumn ? AnyLayout(VStackLayout(alignment: .leading, spacing: 8)) : AnyLayout(HStackLayout(spacing: 8))
        let places = destinations(downloads: canDownload ? browser.selection.count : 0, uploads: canUpload ? local.selection.count : 0)
        VStack(spacing: 0) {
            Line(role: .divider)
            layout {
                // Only the side that has a selection is lit.
                Button {
                    let items = browser.items.filter { browser.selection.contains($0.path) }
                    Task { await browser.download(items) }
                } label: { label("arrow.down.to.line", T("받기", "Download")) }
                    .buttonStyle(.sutty(canDownload ? .accent : .standard, height: 30)).disabled(!canDownload)
                    .help(T("로컬 현재 폴더로 전송", "Transfer to the current local folder")).accessibilityLabel(T("선택한 원격 항목 다운로드", "Download selected remote items"))
                Button {
                    let paths = local.items.map(\.path).filter(local.selection.contains)
                    Task { await browser.upload(paths) }
                } label: { label("arrow.up.to.line", T("올리기", "Upload")) }
                    .buttonStyle(.sutty(canUpload ? .accent : .standard, height: 30)).disabled(!canUpload)
                    .help(T("원격 현재 폴더로 전송", "Transfer to the current remote folder")).accessibilityLabel(T("선택한 로컬 항목 업로드", "Upload selected local items"))
                Text(verbatim: places.isEmpty ? T("파일을 선택하세요", "Select files") : places.joined(separator: " · "))
                    .font(.system(size: 11)).foregroundStyle(palette[.textMuted]).lineLimit(isColumn ? 4 : 1).truncationMode(.middle)
                    .help(places.joined(separator: "\n"))
                if !isColumn { Spacer(minLength: 0) }
            }
            .padding(.horizontal, 8).frame(maxWidth: .infinity, maxHeight: isColumn ? nil : .infinity, alignment: .leading).padding(.vertical, isColumn ? 10 : 0)
            Line(role: .divider)
        }
        .frame(maxHeight: .infinity)
    }

    private func label(_ symbol: String, _ text: String) -> some View {
        HStack(spacing: 6) {
            Image(systemName: symbol).font(.system(size: 11, weight: .medium))
            Text(verbatim: text)
        }
    }

    /// Both lists can have a selection. Then both places are named, as each button has its own.
    private func destinations(downloads: Int, uploads: Int) -> [String] {
        var places: [String] = []
        if downloads > 0 { places.append(T("\(downloads)개 → \(local.path)", "\(downloads) → \(local.path)")) }
        if uploads > 0 { places.append(T("\(uploads)개 → \(browser.path)", "\(uploads) → \(browser.path)")) }
        return places
    }
}

// MARK: The two sides

/// The words for what a drop would do, over the list it would go to.
private struct DropHint: ViewModifier {
    let text: String?
    @Environment(\.palette) private var palette
    func body(content: Content) -> some View {
        content.overlay(alignment: .bottom) {
            if let text {
                Text(verbatim: text).font(.system(size: 11, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(2)
                    .padding(.horizontal, 12).padding(.vertical, 7)
                    .background(palette[.panelBg], in: Capsule()).overlay(Capsule().strokeBorder(palette[.accentTeal]))
                    .padding(8).allowsHitTesting(false)
            }
        }
    }
}

/// The folder of a list. Return opens what was typed.
struct PathField: View {
    let name: String
    var prompt = ""
    @Binding var text: String
    let open: () -> Void
    @Environment(\.palette) private var palette
    @FocusState private var isFocused: Bool

    var body: some View {
        TextField("", text: $text, prompt: Text(verbatim: prompt).foregroundColor(palette[.textPlaceholder]))
            .textFieldStyle(.plain).labelsHidden()
            .font(.system(size: 12, design: .monospaced)).foregroundStyle(palette[.textPrimary])
            .focused($isFocused).onSubmit(open)
            // Pasted text can bring line breaks, which the one line cannot show.
            .onChange(of: text) { if $1.contains(where: \.isNewline) { text = String($1.filter { !$0.isNewline }) } }
            .padding(.horizontal, 8).frame(height: 30)
            .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[isFocused ? .accentBlue : .inputBorder]))
            .contentShape(Rectangle()).onTapGesture { isFocused = true }
            .accessibilityLabel(name)
    }
}

/// The titles above a list. A click sorts by that column, and a second one turns the order around.
private struct ColumnTitles: View {
    @Binding var sort: FileSort
    @Binding var isDescending: Bool
    let showsDate: Bool
    @Environment(\.palette) private var palette

    var body: some View {
        HStack(spacing: FileColumns.gap) {
            title(.name).frame(maxWidth: .infinity, alignment: .leading)
            title(.size).frame(width: FileColumns.size, alignment: .trailing)
            if showsDate { title(.modified).frame(width: FileColumns.date, alignment: .trailing) }
        }
        .padding(.horizontal, FileColumns.edge).frame(height: 26)
        .overlay(alignment: .bottom) { Line(role: .divider) }
    }

    private func title(_ column: FileSort) -> some View {
        let isSorted = sort == column
        let order = isDescending ? T("내림차순", "descending") : T("오름차순", "ascending")
        return Button {
            let turns = isSorted && !isDescending
            sort = column
            isDescending = turns
        } label: {
            Text(verbatim: isSorted ? "\(column.title) \(isDescending ? "↓" : "↑")" : column.title)
                .font(.system(size: 10.5)).foregroundStyle(palette[.textMuted]).lineLimit(1).frame(height: 24).contentShape(Rectangle())
        }
        .buttonStyle(.plain).accessibilityLabel(isSorted ? "\(column.title), \(order)" : column.title)
    }
}

private struct FavoritesMenu: View {
    let host: String?
    let path: String
    let name: String
    let open: (String) -> Void
    let fail: (Error) -> Void
    var showInFinder: (() -> Void)?
    @ObservedObject private var favorites = FolderFavorites.shared

    init(host: String?, path: String, name: String, showInFinder: (() -> Void)? = nil, open: @escaping (String) -> Void, fail: @escaping (Error) -> Void) {
        (self.host, self.path, self.name, self.open, self.fail, self.showInFinder) = (host, path, name, open, fail, showInFinder)
    }

    var body: some View {
        IconMenu(symbol: "star", name: name, size: 30, kind: .iconPlain) {
            let paths = Result { try favorites.paths(host) }
            if let showInFinder { Button(T("Finder에서 보기", "Show in Finder"), action: showInFinder) }
            switch paths {
            case .success(let paths):
                let isFavorite = paths.contains(path)
                Button(isFavorite ? T("현재 폴더 즐겨찾기 해제", "Remove current folder from favorites") : T("현재 폴더 즐겨찾기 추가", "Add current folder to favorites")) {
                    do { try favorites.set(path, !isFavorite, for: host) } catch { fail(error) }
                }
                .disabled(path.isEmpty)
                if !paths.isEmpty { Divider() }
                ForEach(paths, id: \.self) { folder in Button(folder) { open(folder) } }
            case .failure:
                Text(verbatim: T("즐겨찾기를 읽거나 저장할 수 없습니다.", "Favorites cannot be read or saved."))
            }
        }
    }
}

private struct LocalSide: View {
    @ObservedObject var browser: FileBrowser
    @ObservedObject var files: LocalFiles
    @State private var path = ""
    @State private var showsTree = false
    @State private var hint: String?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 6) {
                Image(systemName: "laptopcomputer").font(.system(size: 12)).foregroundStyle(palette[.accentBlue])
                Text(verbatim: T("이 Mac", "This Mac")).font(.system(size: 12, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1)
                Spacer(minLength: 4)
                // What is not needed for every file: the same functions as before, out of the way of the list.
                IconMenu(symbol: "ellipsis", name: T("로컬 더 보기", "Local more actions"), size: 30, kind: .iconPlain) {
                    Button(T("입력한 경로 열기", "Open the typed path")) { open(path) }
                    Button(T("폴더 선택…", "Choose folder…")) { choose() }
                    Button(T("Finder에서 보기", "Show in Finder")) { files.showInFinder() }.disabled(files.path.isEmpty)
                    Divider()
                    Toggle(isOn: $showsTree) { Text(verbatim: T("로컬 폴더 트리", "Local folder tree")) }
                }
            }
            .fileLine()
            HStack(spacing: 2) {
                IconButton("arrow.left", T("로컬 뒤로", "Local back"), isPlain: true) { run { await files.back() } }.disabled(files.history.back == nil)
                IconButton("arrow.right", T("로컬 앞으로", "Local forward"), isPlain: true) { run { await files.forward() } }.disabled(files.history.forward == nil)
                IconButton("arrow.up", T("로컬 상위 폴더", "Local parent folder"), isPlain: true) { run { await files.openParent() } }.disabled(!files.canGoUp)
                PathField(name: T("로컬 폴더 경로", "Local folder path"), text: $path) { open(path) }.padding(.horizontal, 4)
                IconButton("arrow.clockwise", T("로컬 새로 고침", "Refresh local folder"), isPlain: true) { run { await files.refresh() } }
                FavoritesMenu(host: nil, path: files.path, name: T("로컬 즐겨찾기", "Local favorites"), showInFinder: files.showInFinder, open: open, fail: fail)
            }
            .fileLine(leading: 6)
            if showsTree { FolderTreeView(tree: browser.localTree, current: files.path, open: open).padding(.horizontal, 8).padding(.bottom, 4) }
            GeometryReader { space in
                let showsDate = space.size.width >= FileColumns.dateFrom
                VStack(spacing: 0) {
                    ColumnTitles(sort: $files.sort, isDescending: $files.isDescending, showsDate: showsDate)
                    list(showsDate)
                }
            }
            if let error = files.error {
                Text(verbatim: error).font(.system(size: 10)).foregroundStyle(palette[.statusRed]).fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 10).padding(.vertical, 4)
            }
        }
        .onAppear { path = files.path }
        .onChange(of: files.path) { path = files.path }
        .onChange(of: showsTree) { if showsTree, browser.localTree.expanded.isEmpty { browser.localTree.toggle("/") } }
    }

    private func list(_ showsDate: Bool) -> some View {
        FileTable(
            entries: files.items, selection: $files.selection, label: T("로컬 파일 목록", "Local file list"), isEnabled: !files.isLoading,
            showsColumns: true, showsDate: showsDate,
            open: { item in
                if item.isFolder { open(item.path) } else if !NSWorkspace.shared.open(URL(fileURLWithPath: item.path)) {
                    files.error = T("파일을 열 수 없습니다.", "Could not open the file.")
                }
            },
            actions: { item in
                [.init(title: T("원격 현재 폴더로 업로드", "Upload to current remote folder"), symbol: "arrow.up.doc") {
                    let paths = files.selection.contains(item.path) ? files.items.map(\.path).filter(files.selection.contains) : [item.path]
                    run { await browser.upload(paths) }
                }, .init(title: T("경로 복사", "Copy path"), symbol: "doc.on.doc") { Clipboard.copy(item.path) }]
            },
            drag: { $0.map { NSURL(fileURLWithPath: $0.path) } },
            hint: { info, item in
                guard !browser.draggedItems(info).isEmpty, !files.path.isEmpty, item?.isLink != true else { return nil }
                return T("\(item?.path ?? files.path)에 복사", "Copy to \(item?.path ?? files.path)")
            },
            drop: { info, item in
                let items = browser.draggedItems(info), folder = item?.path ?? files.path
                run { await browser.download(items, to: folder) }
            },
            showHint: { hint = $0 }
        )
        .modifier(DropHint(text: hint))
        .overlay {
            if files.isLoading { ProgressView().controlSize(.small) } else if files.items.isEmpty, files.error == nil {
                Text(verbatim: T("이 폴더가 비어 있습니다", "This folder is empty")).font(.system(size: 11)).foregroundStyle(palette[.textMuted]).allowsHitTesting(false)
            }
        }
    }

    private func run(_ body: @escaping () async -> Void) { Task { await body() } }
    private func open(_ path: String) { run { await files.open(path) } }
    private func fail(_ error: Error) {
        browser.status = T("즐겨찾기를 읽거나 저장할 수 없습니다", "Favorites cannot be read or saved") + ": " + error.localizedDescription
    }

    private func choose() {
        let panel = NSOpenPanel()
        (panel.canChooseDirectories, panel.canChooseFiles) = (true, false)
        if !files.path.isEmpty { panel.directoryURL = URL(fileURLWithPath: files.path) }
        panel.begin { if $0 == .OK, let url = panel.url { open(url.path) } }
    }
}

/// The one line that names the server: what the user calls it, then who is signed in where. Nothing else on the page repeats it.
private struct RemoteTitle: View {
    @ObservedObject var browser: FileBrowser
    @ObservedObject var ssh: SSHSession
    let name: String
    @Binding var typed: String
    @Binding var showsTree: Bool
    let close: AnyView?
    @Environment(\.palette) private var palette

    var body: some View {
        let identity = ssh.request.identity
        let isNamed = !name.isEmpty && name != ssh.request.target.login.endpoint.host && !identity.hasPrefix(name)
        // A connection that had worked and is gone. One that is being made is not lost.
        let isLost = !ssh.isConnected && ssh.state != .connecting && ssh.connected != nil
        // The state comes before the address, so that a narrow panel cuts the address.
        let words = Text(verbatim: isNamed ? name : identity).font(.system(size: 12, weight: .semibold)).foregroundColor(palette[.textPrimary])
            + Text(verbatim: isLost ? "  " + T("연결 끊김", "disconnected") : "").font(.system(size: 11)).foregroundColor(palette[.statusRed])
            + Text(verbatim: isNamed ? "  " + identity : "").font(.system(size: 11)).foregroundColor(palette[.textMuted])
        HStack(spacing: 6) {
            Image(systemName: "server.rack").font(.system(size: 12)).foregroundStyle(palette[.accentTeal])
            words.lineLimit(1).truncationMode(.tail)
                .help("SFTP · \(identity)\n\n" + T(
                    "터미널 안에서 실행한 ssh는 Files 대상을 바꾸지 않습니다. 다른 서버의 파일은 새 연결에서 목적지 서버를 입력한 뒤, 고급 연결 옵션 → 연결 경로 → SSH Jump에 현재 서버를 경유 서버로 지정하세요.",
                    "Running ssh inside the terminal does not change the Files target. For another server's files, enter that destination in a new connection, then choose Advanced connection options → Connection route → SSH Jump and use the current server as the relay."))
            Spacer(minLength: 4)
            IconMenu(symbol: "ellipsis", name: T("원격 더 보기", "Remote more actions"), size: 30, kind: .iconPlain) {
                Button(T("입력한 경로 열기", "Open the typed path")) { run { await browser.open(typed) } }.disabled(browser.sftp == nil)
                Button(T("현재 폴더에 새 폴더…", "New folder here…")) { run { await browser.makeFolder() } }.disabled(browser.sftp == nil)
                Divider()
                Button(T("폴더 비교…", "Compare folders…")) { run { await browser.compare() } }.disabled(!browser.isReady || browser.isLoading)
                Toggle(isOn: $browser.showsEdits) {
                    Text(verbatim: browser.edits.isEmpty ? T("편집본", "Edits") : T("편집본 (\(browser.edits.count))", "Edits (\(browser.edits.count))"))
                }
                Divider()
                Toggle(isOn: $showsTree) { Text(verbatim: T("원격 폴더 트리", "Remote folder tree")) }.disabled(browser.sftp == nil)
            }
            if let close { close }
        }
        .fileLine()
    }

    private func run(_ body: @escaping () async -> Void) { Task { await body() } }
}

private struct RemoteSide: View {
    @ObservedObject var browser: FileBrowser
    @ObservedObject var ssh: SSHSession
    @Binding var path: String
    @Binding var showsTree: Bool
    let openTerminal: (String) -> Void
    @State private var hint: String?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 2) {
                IconButton("arrow.left", T("원격 뒤로", "Remote back"), isPlain: true) { run { await browser.back() } }.disabled(browser.history.back == nil)
                IconButton("arrow.right", T("원격 앞으로", "Remote forward"), isPlain: true) { run { await browser.forward() } }.disabled(browser.history.forward == nil)
                IconButton("arrow.up", T("원격 상위 폴더", "Remote parent folder"), isPlain: true) { open(RemotePath.parent(browser.path)) }.disabled(browser.path == "/")
                PathField(name: T("원격 폴더 경로", "Remote folder path"), prompt: "/var/www", text: $path) { open(path) }.padding(.horizontal, 4)
                IconButton("arrow.clockwise", T("원격 새로 고침", "Refresh remote folder"), isPlain: true) { run { await browser.refresh() } }
                FavoritesMenu(host: favoritesKey, path: browser.isReady ? browser.path : "", name: T("이 호스트의 즐겨찾는 폴더", "Favorite folders for this host"), open: open) {
                    browser.status = T("즐겨찾기를 읽거나 저장할 수 없습니다", "Favorites cannot be read or saved") + ": " + $0.localizedDescription
                }
                IconButton("magnifyingglass", T("현재 폴더 아래에서 파일명 검색", "Search filenames below the current folder"), isPlain: true) { run { await browser.search() } }
            }
            .fileLine(leading: 6).disabled(browser.sftp == nil)
            if showsTree {
                FolderTreeView(tree: browser.remoteTree, current: browser.path, open: open).padding(.horizontal, 8).padding(.bottom, 4).disabled(browser.sftp == nil)
            }
            GeometryReader { space in
                let showsDate = space.size.width >= FileColumns.dateFrom
                VStack(spacing: 0) {
                    ColumnTitles(sort: $browser.sort, isDescending: $browser.isDescending, showsDate: showsDate)
                    list(showsDate)
                }
            }
        }
        .onAppear { path = browser.path }
        .onChange(of: browser.path) { path = browser.path }
        .onChange(of: showsTree) { if showsTree, browser.sftp != nil, browser.remoteTree.expanded.isEmpty { browser.remoteTree.toggle("/") } }
    }

    private var favoritesKey: String {
        ssh.request.hostID.map { "profile:\($0)" } ?? "endpoint:\(ssh.request.identity.lowercased())"
    }

    private func list(_ showsDate: Bool) -> some View {
        FileTable(
            entries: browser.items, selection: $browser.selection, label: T("원격 파일 목록", "Remote file list"), isEnabled: !browser.isLoading && browser.isReady,
            showsColumns: true, showsDate: showsDate,
            open: { item in if item.isFolder { open(item.path) } else { run { await browser.edit(item) } } },
            actions: actions,
            drag: { $0.map(browser.dragged) },
            hint: { info, item in
                guard browser.isReady, item?.isLink != true, info.draggingPasteboard.canReadObject(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) else { return nil }
                return T("\(item?.path ?? browser.path)에 업로드", "Upload to \(item?.path ?? browser.path)")
            },
            drop: { info, item in
                let paths = info.droppedFiles, folder = item?.path ?? browser.path
                run { await browser.upload(paths, to: folder) }
            },
            showHint: { hint = $0 }
        )
        .modifier(DropHint(text: hint))
        .overlay { state }
    }

    @ViewBuilder
    private var state: some View {
        if browser.isLoading || ssh.files == .connecting {
            ProgressView().controlSize(.small)
        } else if ssh.files == .unavailable {
            notice("exclamationmark.triangle", .statusRed, T("SFTP 사용 불가", "SFTP unavailable"),
                   ssh.filesError?.text ?? T("SSH 터미널은 계속 사용할 수 있습니다.", "The SSH terminal is still available."))
        } else if !browser.isReady, browser.sftp == nil {
            notice("externaldrive.badge.xmark", .textMuted, T("활성 세션 없음", "No active session"),
                   T("서버에 연결하면 원격 파일이 표시됩니다", "Connect to a server to browse remote files"))
        }
    }

    private func notice(_ symbol: String, _ role: Palette.Role, _ title: String, _ text: String) -> some View {
        VStack(spacing: 8) {
            Image(systemName: symbol).font(.system(size: 24)).foregroundStyle(palette[role])
            Text(verbatim: title).font(.system(size: 13, weight: .semibold)).foregroundStyle(palette[.textPrimary])
            Text(verbatim: text).font(.system(size: 11)).foregroundStyle(palette[.textMuted]).multilineTextAlignment(.center)
        }
        .frame(maxWidth: 240)
    }

    private func actions(_ item: RemoteItem) -> [FileTable<RemoteItem>.Action] {
        typealias Action = FileTable<RemoteItem>.Action
        let canDownload = item.attributes.isFile || item.attributes.isDirectory && !item.isLink
        var actions: [Action] = []
        if canDownload {
            actions.append(Action(title: T("로컬 현재 폴더로 다운로드", "Download to current local folder"), symbol: "arrow.down.doc") {
                let items = browser.selection.contains(item.path) ? browser.items.filter { browser.selection.contains($0.path) } : [item]
                run { await browser.download(items) }
            })
            actions.append(Action(title: T("다른 이름으로 다운로드…", "Download / Save as…"), symbol: "square.and.arrow.down") { run { await browser.downloadAs(item) } })
        }
        if item.attributes.isFile, !item.isLink {
            actions.append(Action(title: T("외부 편집기로 열기", "Edit with external editor"), symbol: "pencil") { run { await browser.edit(item) } })
        }
        if item.isFolder {
            actions.append(Action(title: T("새 폴더…", "New folder…"), symbol: "folder.badge.plus") { run { await browser.makeFolder(in: item.path) } })
        }
        actions += [
            Action(title: T("이름 바꾸기…", "Rename…"), symbol: "character.cursor.ibeam") { run { await browser.rename(item) } },
            Action(title: T("다른 폴더로 이동…", "Move to another folder…"), symbol: "arrow.right.doc.on.clipboard") { run { await browser.move(item) } },
            Action(title: T("권한 변경…", "Change permissions…"), symbol: "lock") { run { await browser.changePermissions(item) } },
            Action(title: T("삭제…", "Delete…"), symbol: "trash") { run { await browser.delete(item) } },
            Action(title: T("여기서 터미널 열기", "Open in terminal"), symbol: "terminal", isSeparated: true) { openTerminal(item.folder) },
            Action(title: T("경로 복사", "Copy path"), symbol: "doc.on.doc") { Clipboard.copy(item.path) },
        ]
        return actions
    }

    private func run(_ body: @escaping () async -> Void) { Task { await body() } }
    private func open(_ path: String) { run { await browser.open(path) } }
}

extension NSDraggingInfo {
    @MainActor var droppedFiles: [String] {
        let urls = draggingPasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL]
        return urls?.map(\.path) ?? []
    }
}

extension FileBrowser {
    private var dragMark: String { "\(ObjectIdentifier(self).hashValue)/\(version)\n" }

    func dragged(_ item: RemoteItem) -> NSPasteboardWriting {
        let board = NSPasteboardItem()
        board.setString(dragMark + item.path, forType: .suttyRemoteFiles)
        return board
    }

    /// The files that were dragged out of this list, unless the connection has changed since.
    func draggedItems(_ info: NSDraggingInfo) -> [RemoteItem] {
        guard isReady else { return [] }
        let paths = (info.draggingPasteboard.pasteboardItems ?? []).compactMap { $0.string(forType: .suttyRemoteFiles) }
            .filter { $0.hasPrefix(dragMark) }.map { String($0.dropFirst(dragMark.count)) }
        return items.filter { paths.contains($0.path) }
    }

    func queueHint(_ info: NSDraggingInfo) -> String? {
        guard isReady, !isLoading else { return nil }
        if !draggedItems(info).isEmpty, !local.path.isEmpty {
            return T("\(server) → \(local.path)에 다운로드", "Download from \(server) to \(local.path)")
        }
        return info.droppedFiles.isEmpty ? nil : T("\(server):\(path)에 업로드", "Upload to \(server):\(path)")
    }

    func dropOnQueue(_ info: NSDraggingInfo) {
        let items = draggedItems(info), paths = info.droppedFiles, (here, there) = (local.path, path)
        Task { if items.isEmpty { await upload(paths, to: there) } else { await download(items, to: here) } }
    }
}

/// Takes files that are dropped anywhere on what it covers.
struct FileDropArea: NSViewRepresentable {
    let hint: (NSDraggingInfo) -> String?
    let drop: (NSDraggingInfo) -> Void
    let show: (String?) -> Void

    func makeNSView(context: Context) -> Area { Area() }
    func updateNSView(_ view: Area, context: Context) { view.parent = self }

    final class Area: NSView {
        var parent: FileDropArea?
        override init(frame: NSRect) {
            super.init(frame: frame)
            registerForDraggedTypes([.fileURL, .suttyRemoteFiles])
        }
        @available(*, unavailable) required init?(coder: NSCoder) { fatalError("Not used") }
        /// Only for drops. Clicks go to what is behind it.
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
        override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation { draggingUpdated(sender) }
        override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation {
            let hint = parent?.hint(sender)
            parent?.show(hint)
            return hint == nil ? [] : .copy
        }
        override func draggingExited(_ sender: NSDraggingInfo?) { parent?.show(nil) }
        override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
            parent?.show(nil)
            guard parent?.hint(sender) != nil else { return false }
            parent?.drop(sender)
            return true
        }
    }
}

extension View {
    func fileDrop(hint: @escaping (NSDraggingInfo) -> String?, drop: @escaping (NSDraggingInfo) -> Void) -> some View { modifier(FileDrop(hint: hint, drop: drop)) }
}

private struct FileDrop: ViewModifier {
    let hint: (NSDraggingInfo) -> String?
    let drop: (NSDraggingInfo) -> Void
    @State private var text: String?
    func body(content: Content) -> some View {
        content.overlay { FileDropArea(hint: hint, drop: drop) { text = $0 } }.modifier(DropHint(text: text))
    }
}

// MARK: Transfers and edits below the lists

/// Goes on with what an earlier connection has left. It is above the transfers of the tab, or beside the title of the open queue.
struct ResumeRestored: View {
    @ObservedObject var browser: FileBrowser

    var body: some View {
        if browser.canResumeRestored {
            Button(T("복원 작업 재개", "Resume restored")) { browser.resumeRestored() }.buttonStyle(.sutty(.standard, height: 24)).fixedSize()
                .accessibilityIdentifier("resumeRestored")
        }
    }
}

private struct TransferRows: View {
    @ObservedObject var browser: FileBrowser
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Line(role: .divider).padding(.horizontal, -8)
            HStack(spacing: 6) {
                Text(verbatim: T("전송", "TRANSFERS")).font(.system(size: 10.5, weight: .semibold)).foregroundStyle(palette[.textMuted])
                Spacer()
                ResumeRestored(browser: browser)
            }
            .frame(minHeight: 24)
            ScrollView {
                // Only three have room: what is copied now, then the latest.
                LazyVStack(spacing: 6) { ForEach(browser.rows.filter(\.isActive) + browser.rows.filter { !$0.isActive }.reversed()) { TransferRowView(row: $0, resume: browser.resume, cancel: browser.cancel) } }
            }
            .frame(height: min(100, CGFloat(browser.rows.count) * 34))
        }
        .padding(.horizontal, 8).padding(.bottom, 8)
        .fileDrop(hint: browser.queueHint, drop: browser.dropOnQueue)
    }
}

private struct TransferRowView: View {
    @ObservedObject var row: TransferRow
    let resume: (TransferRow) -> Void
    let cancel: (TransferRow) -> Void
    @Environment(\.palette) private var palette

    var body: some View {
        HStack(spacing: 7) {
            Image(systemName: row.job.direction == .upload ? "arrow.up" : "arrow.down").font(.system(size: 11)).foregroundStyle(palette[.accentTeal]).frame(width: 18)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: row.job.name).font(.system(size: 10.5)).foregroundStyle(palette[.textPrimary]).lineLimit(1).truncationMode(.middle)
                HStack(spacing: 6) {
                    ProgressLine(fraction: row.fraction).frame(width: 56)
                    Text(verbatim: row.percent).font(.system(size: 10, weight: .semibold)).foregroundStyle(palette[.accentTeal]).frame(minWidth: 38, alignment: .trailing)
                    Text(verbatim: row.details).font(.system(size: 9.5)).foregroundStyle(palette[.textFaint]).lineLimit(1).help(row.details)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            if row.canPause { button("pause.fill", T("전송 일시 정지", "Pause transfer")) { row.pause() } }
            if row.canResume { button("play.fill", T("전송 재개", "Resume transfer")) { resume(row) } }
            if row.canCancel { button("xmark", T("전송 취소", "Cancel transfer")) { cancel(row) } }
        }
    }

    private func button(_ symbol: String, _ name: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) { Image(systemName: symbol).font(.system(size: 9)).foregroundStyle(palette[.textMuted]).frame(width: 18, height: 18).contentShape(Rectangle()) }
            .buttonStyle(.plain).named(name)
    }
}

private struct RemoteEditsView: View {
    @ObservedObject var browser: FileBrowser
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if !browser.edits.isEmpty {
                Choice(selection: Binding(get: { browser.selectedEdit ?? browser.edits[0].id }, set: { browser.selectedEdit = $0 }),
                       options: browser.edits.map { ($0.id, "\($0.name) — \($0.server)") }, label: T("원격 편집본", "Remote working copies"))
            }
            if let edit = browser.currentEdit { RemoteEditView(browser: browser, edit: edit) } else {
                Note(T("원격 파일 메뉴에서 외부 편집기로 열기를 선택하세요. 이전 편집본은 보관 폴더에서 복구할 수 있습니다.",
                       "Choose Edit with external editor from a remote file's menu. Earlier copies can be recovered from the recovery folder."), size: 12)
                Button(T("보관 폴더", "Recovery folder")) { browser.openRecoveryFolder() }.buttonStyle(.sutty)
            }
        }
        .card(padding: 10, radius: 8)
    }
}

private struct RemoteEditView: View {
    @ObservedObject var browser: FileBrowser
    @ObservedObject var edit: RemoteEdit
    @Environment(\.palette) private var palette

    var body: some View {
        let isUsable = edit.isReady && !edit.isBusy, isConnected = browser.isConnected(edit)
        VStack(alignment: .leading, spacing: 8) {
            ScrollView {
                VStack(alignment: .leading, spacing: 4) {
                    Text(verbatim: "\(edit.environment) · \(edit.server)\n\(edit.remote)\n\(edit.file?.path ?? edit.folder.path)").foregroundStyle(palette[.textPrimary])
                    Text(verbatim: edit.status).foregroundStyle(palette[edit.failure == nil ? .textPrimary : .statusRed])
                    if edit.failure != nil {
                        Text(verbatim: T("원래 서버에 재연결하고 서버 신원·경로를 확인하세요. 새 편집본을 열어 보관된 변경을 검토해 옮긴 뒤 반영하세요.",
                                         "Reconnect to the original server and verify its identity and path. Open a fresh working copy, review and move the retained changes, then upload."))
                    }
                    Text(verbatim: T("보관본에 민감한 서버 설정이 남을 수 있습니다. 자동 삭제하지 않으며, 작업 후 보관 폴더에서 확인해 로컬 파일을 직접 정리하세요. 서버 파일은 삭제되지 않습니다.",
                                     "Copies may contain sensitive server settings. They are not deleted automatically; review and remove local files in the recovery folder when you finish. Server files are not deleted."))
                }
                .font(.system(size: 12)).foregroundStyle(palette[.textMuted]).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 130).fixedSize(horizontal: false, vertical: true)
            FlowLayout {
                Button(T("서버에 반영", "Upload changes")) { Task { await browser.apply(edit) } }.disabled(!isUsable || !isConnected || !(edit.isDirty || edit.needsReview))
                Button(T("편집기 열기", "Open editor")) { browser.launchEditor(edit) }.disabled(!isUsable)
                Button(T("다시 내려받기", "Download again")) { Task { await browser.reload(edit) } }.disabled(edit.isBusy || !isConnected)
                Button(T("보관 폴더", "Recovery folder")) { browser.openRecoveryFolder() }
                Button(T("편집 종료", "Finish editing")) { Task { await browser.finish(edit) } }.disabled(edit.isBusy)
            }
            .buttonStyle(.sutty)
            Check(T("이번 파일만 저장 시 자동 반영", "Automatically upload saves for this file only"), isOn: $edit.uploadsOnSave)
                .disabled(!isUsable || !isConnected || edit.needsReview)
        }
    }
}
