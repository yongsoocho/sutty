import AppKit
import SwiftUI

enum FileSort: Int, CaseIterable {
    case name, size, modified
    @MainActor var title: String {
        switch self {
        case .name: T("이름", "Name")
        case .size: T("크기", "Size")
        case .modified: T("수정일", "Modified")
        }
    }
}

/// The columns of a list that has one line for each file. The titles above the list use the same widths.
enum FileColumns {
    static let size: CGFloat = 64, date: CGFloat = 108, gap: CGFloat = 8, edge: CGFloat = 6
    /// A narrower list has no room for the date beside the name.
    static let dateFrom: CGFloat = 330
}

/// What a list needs to know about a file on either side.
protocol FileEntry: Identifiable where ID == String {
    var path: String { get }
    var name: String { get }
    var isFolder: Bool { get }
    var bytes: Int64 { get }
    var changed: Date? { get }
}

extension Sequence where Element: FileEntry {
    /// Folders first, as in the Windows app. Equal entries keep the order of their names.
    func ordered(by sort: FileSort, descending: Bool) -> [Element] {
        sorted { a, b in
            if a.isFolder != b.isFolder { return a.isFolder }
            let order: ComparisonResult = switch sort {
            case .name: a.name.compare(b.name, options: .caseInsensitive)
            case .size: a.bytes == b.bytes ? .orderedSame : a.bytes < b.bytes ? .orderedAscending : .orderedDescending
            case .modified: (a.changed ?? .distantPast).compare(b.changed ?? .distantPast)
            }
            return order == .orderedSame ? a.name < b.name : (order == .orderedAscending) != descending
        }
    }
}

enum FileText {
    static func size(_ bytes: Int64) -> String {
        let value = Double(bytes)
        return switch value {
        case ..<1024: "\(bytes) B"
        case ..<1_048_576: number(value / 1024) + " KB"
        case ..<1_073_741_824: number(value / 1_048_576) + " MB"
        default: number(value / 1_073_741_824) + " GB"
        }
    }

    private static func number(_ value: Double) -> String { value.formatted(.number.precision(.fractionLength(0...1)).grouping(.never)) }

    static func date(_ date: Date?) -> String {
        guard let date else { return "—" }
        return date.formatted(.verbatim("\(year: .defaultDigits)-\(month: .twoDigits)-\(day: .twoDigits) \(hour: .twoDigits(clock: .twentyFourHour, hourCycle: .zeroBased)):\(minute: .twoDigits)",
                                        timeZone: .current, calendar: Calendar(identifier: .gregorian)))
    }

    static func kind(_ entry: some FileEntry) -> String {
        if entry.isFolder { return "DIR" }
        let suffix = (entry.name as NSString).pathExtension
        return suffix.isEmpty ? "FILE" : suffix.uppercased()
    }
}

/// Where the user has been, for the back and forward buttons.
struct FileHistory {
    private var paths: [String] = []
    private var index = -1
    var back: String? { index > 0 ? paths[index - 1] : nil }
    var forward: String? { index >= 0 && index < paths.count - 1 ? paths[index + 1] : nil }

    mutating func record(_ path: String, step: Int = 0) {
        if step != 0, paths.indices.contains(index + step), paths[index + step] == path { return index += step }
        if index >= 0, paths[index] == path { return }
        paths.removeSubrange((index + 1)...)
        paths.append(path)
        if paths.count > 100 { paths.removeFirst() }
        index = paths.count - 1
    }
}

struct LocalItem: FileEntry, Equatable, Sendable {
    let path: String
    let name: String
    let isFolder: Bool
    let isLink: Bool
    let bytes: Int64
    let changed: Date?
    var id: String { path }

    init(_ url: URL) throws {
        let keys: Set<URLResourceKey> = [.isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey, .contentModificationDateKey]
        let values = try url.resourceValues(forKeys: keys)
        path = url.path
        name = url.lastPathComponent
        isLink = values.isSymbolicLink ?? false
        // A link counts as what it leads to, so that it can be opened.
        isFolder = isLink ? (try? url.resolvingSymlinksInPath().resourceValues(forKeys: [.isDirectoryKey]).isDirectory) ?? false
            : values.isDirectory ?? false
        bytes = Int64(values.fileSize ?? 0)
        changed = values.contentModificationDate
    }
}

/// One folder of this Mac.
@MainActor
final class LocalFiles: ObservableObject {
    @Published private(set) var path = ""
    @Published private(set) var items: [LocalItem] = []
    @Published private(set) var isLoading = false
    @Published var error: String?
    @Published var sort = FileSort.name { didSet { order() } }
    @Published var isDescending = false { didSet { order() } }
    @Published var selection: Set<String> = []
    private(set) var history = FileHistory()
    private var loading: Task<Void, Never>?

    /// Reads a folder. Replaced in tests.
    var read: @Sendable (String) throws -> [LocalItem] = { folder in
        let urls = try FileManager.default.contentsOfDirectory(at: URL(fileURLWithPath: folder), includingPropertiesForKeys: [
            .isDirectoryKey, .isSymbolicLinkKey, .fileSizeKey, .contentModificationDateKey,
        ])
        guard urls.count <= 100_000 else {
            throw TransferError(.other, "폴더 항목이 100,000개를 초과합니다. 하위 경로를 직접 입력하세요.",
                                "This folder exceeds 100,000 entries. Enter a subfolder path directly.")
        }
        return urls.compactMap { try? LocalItem($0) }
    }

    /// Runs work that can wait long, such as for the user to allow a folder, away from the few threads that all tasks share.
    static func waiting<Value: Sendable>(_ work: @escaping @Sendable () -> Value) async -> Value {
        await withCheckedContinuation { continuation in DispatchQueue.global(qos: .userInitiated).async { continuation.resume(returning: work()) } }
    }

    var firstFolder: @Sendable () -> String = {
        // A test must not make macOS ask for the user's folders.
        if AppFolder.isTestHost(ProcessInfo.processInfo.environment) { return NSTemporaryDirectory() }
        let downloads = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Downloads").path
        return LocalFiles.isFolder(downloads) ? downloads : NSHomeDirectory()
    }

    nonisolated static func isFolder(_ path: String) -> Bool {
        var isFolder: ObjCBool = false
        return FileManager.default.fileExists(atPath: path, isDirectory: &isFolder) && isFolder.boolValue
    }

    var canGoUp: Bool { !path.isEmpty && path != "/" }

    func open(_ target: String, step: Int = 0) async {
        let text = target.trimmed.trimmingCharacters(in: CharacterSet(charactersIn: "\""))
        guard !text.isEmpty else { return error = T("로컬 폴더 경로를 입력하세요.", "A local folder path is required.") }
        let expanded = (text as NSString).expandingTildeInPath
        guard expanded.hasPrefix("/") else { return error = T("전체 경로를 입력하세요.", "The local folder path must be absolute.") }
        let folder = (expanded as NSString).standardizingPath
        await load(folder, step: step)
    }

    private func load(_ target: String?, step: Int) async {
        loading?.cancel()
        isLoading = true
        error = nil
        let task = Task {
            // Even checking whether Downloads exists can wait on the filesystem.
            let (folder, result) = await Self.waiting { [read, firstFolder] in
                let folder = target ?? firstFolder()
                return (folder, Result { try read(folder) })
            }
            guard !Task.isCancelled else { return }
            isLoading = false
            switch result {
            case .success(let found):
                if path != folder { selection = [] }
                path = folder
                history.record(folder, step: step)
                items = found
                order()
            case .failure(let failure): error = failure.localizedDescription
            }
        }
        loading = task
        await task.value
    }

    func refresh() async { await load(path.isEmpty ? nil : path, step: 0) }
    func openParent() async { path.isEmpty ? await refresh() : await open((path as NSString).deletingLastPathComponent) }
    func back() async { if let path = history.back { await open(path, step: -1) } }
    func forward() async { if let path = history.forward { await open(path, step: 1) } }

    private func order() {
        items = items.ordered(by: sort, descending: isDescending)
        selection.formIntersection(items.map(\.path))
    }

    func showInFinder() {
        guard !path.isEmpty else { return }
        if !NSWorkspace.shared.open(URL(fileURLWithPath: path)) { error = T("폴더를 열 수 없습니다.", "Could not open folder.") }
    }
}

/// The folders of one side as a tree. A folder is read when it is opened, and long ones are shown in parts.
@MainActor
final class FolderTree: ObservableObject {
    struct Row: Identifiable {
        enum Kind { case folder, more(Int), problem }
        let id: String
        let kind: Kind
        let text: String
        let path: String
        let depth: Int
    }

    private static let pageSize = 256
    let root: String
    private let list: (String) async throws -> [String]
    @Published private(set) var expanded: Set<String> = []
    @Published private var children: [String: [String]] = [:]
    @Published private var shown: [String: Int] = [:]
    @Published private var problems: [String: String] = [:]
    @Published private var loading: Set<String> = []

    init(root: String, list: @escaping (String) async throws -> [String]) { (self.root, self.list) = (root, list) }

    var rows: [Row] {
        var rows: [Row] = []
        func add(_ path: String, _ name: String, _ depth: Int) {
            rows.append(Row(id: path, kind: .folder, text: name, path: path, depth: depth))
            guard expanded.contains(path) else { return }
            if let problem = problems[path] {
                rows.append(Row(id: path + "\n!", kind: .problem, text: T("폴더를 읽을 수 없음", "Cannot read folder") + " · " + problem, path: path, depth: depth + 1))
            }
            guard let names = children[path] else { return }
            let limit = shown[path] ?? Self.pageSize
            for name in names.prefix(limit) { add(RemotePath.join(path, name), name, depth + 1) }
            if names.count > limit {
                let next = min(Self.pageSize, names.count - limit)
                rows.append(Row(id: path + "\n+", kind: .more(next), text: T("다음 폴더 \(next)개 표시", "Show next \(next) folders"), path: path, depth: depth + 1))
            }
        }
        add(root, root, 0)
        return rows
    }

    func isLoading(_ path: String) -> Bool { loading.contains(path) }
    func showMore(_ path: String) { shown[path, default: Self.pageSize] += Self.pageSize }

    func toggle(_ path: String) {
        if expanded.remove(path) == nil {
            expanded.insert(path)
            if children[path] == nil { load(path) }
        }
    }

    private func load(_ path: String) {
        guard loading.insert(path).inserted else { return }
        Task {
            defer { loading.remove(path) }
            do {
                children[path] = try await list(path).sorted { $0.compare($1, options: .caseInsensitive) == .orderedAscending }
                problems[path] = nil
            } catch is CancellationError { expanded.remove(path) } catch { problems[path] = error.localizedDescription }
        }
    }
}

struct FolderTreeView: View {
    @ObservedObject var tree: FolderTree
    let current: String
    let open: (String) -> Void
    @Environment(\.palette) private var palette

    var body: some View {
        ScrollView {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(tree.rows) { row in
                    HStack(spacing: 4) {
                        if case .folder = row.kind {
                            Button { tree.toggle(row.path) } label: {
                                Image(systemName: tree.expanded.contains(row.path) ? "chevron.down" : "chevron.right")
                                    .font(.system(size: 9, weight: .semibold)).frame(width: 16, height: 22).contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .named(tree.expanded.contains(row.path) ? T("접기", "Collapse") : T("펼치기", "Expand"))
                        } else { Color.clear.frame(width: 16, height: 22) }
                        Button {
                            switch row.kind {
                            case .folder: open(row.path)
                            case .more: tree.showMore(row.path)
                            case .problem: break
                            }
                        } label: {
                            Text(verbatim: row.text).font(.system(size: 11.5)).lineLimit(1).truncationMode(.middle)
                                .frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                        if tree.isLoading(row.path), case .folder = row.kind { ProgressView().controlSize(.mini) }
                    }
                    .foregroundStyle(palette[isCurrent(row) ? .accentBlue : .textPrimary])
                    .padding(.leading, CGFloat(row.depth) * 12)
                    .background(isCurrent(row) ? palette[.selectionBg] : .clear, in: RoundedRectangle(cornerRadius: 5))
                }
            }
        }
        .frame(maxHeight: 145)
    }

    private func isCurrent(_ row: FolderTree.Row) -> Bool {
        if case .folder = row.kind { row.path == current } else { false }
    }
}

/// A list of files in which several can be chosen, dragged and dropped. SwiftUI's own list cannot
/// drag a selection or take files on a single row.
struct FileTable<Entry: FileEntry>: NSViewRepresentable {
    struct Action {
        let title: String
        let symbol: String
        var isSeparated = false
        let run: () -> Void
    }

    let entries: [Entry]
    @Binding var selection: Set<String>
    let label: String
    var isEnabled = true
    var showsKind = false
    /// One line for each file, with its size and its date in columns of their own. Otherwise they are a second line below the name.
    var showsColumns = false
    /// The column of the date. A narrow list leaves it out.
    var showsDate = true
    let open: (Entry) -> Void
    var actions: (Entry) -> [Action] = { _ in [] }
    /// What goes to the pasteboard for each dragged entry.
    var drag: ([Entry]) -> [NSPasteboardWriting] = { _ in [] }
    /// The words for a drop on an entry or on the whole list. Nil refuses it.
    var hint: (NSDraggingInfo, Entry?) -> String? = { _, _ in nil }
    var drop: (NSDraggingInfo, Entry?) -> Void = { _, _ in }
    var showHint: (String?) -> Void = { _ in }
    @Environment(\.palette) private var palette

    func makeCoordinator() -> Coordinator { Coordinator(self) }

    func makeNSView(context: Context) -> NSScrollView {
        let table = Table()
        table.addTableColumn(NSTableColumn(identifier: .init("file")))
        table.headerView = nil
        // With the line between the rows a file takes 30.
        table.rowHeight = showsColumns ? 29 : 38
        table.intercellSpacing = NSSize(width: 0, height: 1)
        table.style = .plain
        table.backgroundColor = .clear
        table.allowsMultipleSelection = true
        table.columnAutoresizingStyle = .firstColumnOnlyAutoresizingStyle
        table.dataSource = context.coordinator
        table.delegate = context.coordinator
        table.target = context.coordinator
        table.doubleAction = #selector(Coordinator.openClicked)
        table.openSelected = { [weak coordinator = context.coordinator] in coordinator?.openSelected() }
        table.makeMenu = { [weak coordinator = context.coordinator] in coordinator?.menu(for: $0) }
        table.registerForDraggedTypes([.fileURL, .suttyRemoteFiles])
        table.setDraggingSourceOperationMask(.copy, forLocal: true)
        table.setDraggingSourceOperationMask(.copy, forLocal: false)
        let scroll = NSScrollView()
        scroll.documentView = table
        scroll.hasVerticalScroller = true
        scroll.drawsBackground = false
        scroll.autohidesScrollers = true
        // A scroller of its own width would push the columns away from their titles.
        if showsColumns { scroll.scrollerStyle = .overlay }
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        guard let table = scroll.documentView as? Table else { return }
        let coordinator = context.coordinator
        let old = coordinator.parent
        coordinator.parent = self
        coordinator.palette = palette
        table.isEnabled = isEnabled
        table.setAccessibilityLabel(label)
        let isNew = old.entries.count != entries.count || !zip(old.entries, entries).allSatisfy { $0.path == $1.path && $0.bytes == $1.bytes && $0.changed == $1.changed }
        coordinator.isUpdating = true
        defer { coordinator.isUpdating = false }
        if isNew || coordinator.drawnTheme != palette.theme.id || coordinator.drawnDate != showsDate || table.numberOfRows != entries.count {
            (coordinator.drawnTheme, coordinator.drawnDate) = (palette.theme.id, showsDate)
            table.reloadData()
        }
        let wanted = IndexSet(entries.indices.filter { selection.contains(entries[$0].path) })
        if table.selectedRowIndexes != wanted {
            table.selectRowIndexes(wanted, byExtendingSelection: false)
            if let first = wanted.first { table.scrollRowToVisible(first) }
        }
    }

    final class Table: NSTableView {
        var openSelected: () -> Void = {}
        var makeMenu: (Int) -> NSMenu? = { _ in nil }

        override func keyDown(with event: NSEvent) {
            if event.keyCode == 36 || event.keyCode == 76 { openSelected() } else { super.keyDown(with: event) }
        }

        override func menu(for event: NSEvent) -> NSMenu? {
            let row = row(at: convert(event.locationInWindow, from: nil))
            guard row >= 0 else { return nil }
            if !selectedRowIndexes.contains(row) { selectRowIndexes([row], byExtendingSelection: false) }
            return makeMenu(row)
        }
    }

    @MainActor
    final class Coordinator: NSObject, NSTableViewDataSource, NSTableViewDelegate {
        var parent: FileTable
        var palette = Palette.of(ThemeCatalog.application("Dark"))
        var drawnTheme = ""
        var drawnDate = true
        var isUpdating = false

        init(_ parent: FileTable) { self.parent = parent }

        func numberOfRows(in tableView: NSTableView) -> Int { parent.entries.count }

        func tableView(_ tableView: NSTableView, viewFor column: NSTableColumn?, row: Int) -> NSView? {
            let entry = parent.entries[row]
            if parent.showsColumns {
                let cell = tableView.makeView(withIdentifier: .init("row"), owner: nil) as? FileRowCell ?? FileRowCell()
                cell.show(entry.name, size: entry.isFolder ? "" : FileText.size(entry.bytes), date: parent.showsDate ? FileText.date(entry.changed) : nil,
                          isFolder: entry.isFolder, palette, hint: entry.path)
                return cell
            }
            let cell = tableView.makeView(withIdentifier: .init("cell"), owner: nil) as? FileCell ?? FileCell()
            let details = [parent.showsKind ? FileText.kind(entry) : "", entry.isFolder ? "" : FileText.size(entry.bytes), FileText.date(entry.changed)]
            cell.show(entry.name, details.filter { !$0.isEmpty }.joined(separator: "   "), isFolder: entry.isFolder, palette, hint: entry.path)
            return cell
        }

        func tableView(_ tableView: NSTableView, rowViewForRow row: Int) -> NSTableRowView? {
            let view = SelectionRow()
            view.color = palette.rgb(.selectionBg).nsColor
            return view
        }

        func tableViewSelectionDidChange(_ notification: Notification) {
            guard !isUpdating, let table = notification.object as? NSTableView else { return }
            let chosen = Set(table.selectedRowIndexes.compactMap { parent.entries.indices.contains($0) ? parent.entries[$0].path : nil })
            if chosen != parent.selection { parent.selection = chosen }
        }

        @objc func openClicked(_ table: NSTableView) {
            if parent.isEnabled, parent.entries.indices.contains(table.clickedRow) { parent.open(parent.entries[table.clickedRow]) }
        }

        func openSelected() {
            if parent.isEnabled, let entry = parent.entries.first(where: { parent.selection.contains($0.path) }) { parent.open(entry) }
        }

        func menu(for row: Int) -> NSMenu? {
            guard parent.isEnabled, parent.entries.indices.contains(row) else { return nil }
            let actions = parent.actions(parent.entries[row])
            guard !actions.isEmpty else { return nil }
            let menu = NSMenu()
            for action in actions {
                if action.isSeparated { menu.addItem(.separator()) }
                let item = NSMenuItem(title: action.title, action: #selector(runAction), keyEquivalent: "")
                item.target = self
                item.representedObject = action.run
                item.image = NSImage(systemSymbolName: action.symbol, accessibilityDescription: nil)
                menu.addItem(item)
            }
            return menu
        }

        @objc private func runAction(_ item: NSMenuItem) { (item.representedObject as? () -> Void)?() }

        // MARK: Drag and drop

        func tableView(_ tableView: NSTableView, pasteboardWriterForRow row: Int) -> NSPasteboardWriting? {
            parent.isEnabled ? parent.drag([parent.entries[row]]).first : nil
        }

        func tableView(_ tableView: NSTableView, validateDrop info: NSDraggingInfo, proposedRow row: Int, proposedDropOperation operation: NSTableView.DropOperation) -> NSDragOperation {
            guard parent.isEnabled, (info.draggingSource as? NSTableView) !== tableView else { return [] }
            let entry = operation == .on && parent.entries.indices.contains(row) && parent.entries[row].isFolder ? parent.entries[row] : nil
            guard let words = parent.hint(info, entry) else {
                parent.showHint(nil)
                return []
            }
            if entry == nil { tableView.setDropRow(-1, dropOperation: .on) }
            parent.showHint(words)
            return .copy
        }

        func tableView(_ tableView: NSTableView, acceptDrop info: NSDraggingInfo, row: Int, dropOperation: NSTableView.DropOperation) -> Bool {
            parent.showHint(nil)
            let entry = row >= 0 && parent.entries.indices.contains(row) ? parent.entries[row] : nil
            guard parent.hint(info, entry) != nil else { return false }
            parent.drop(info, entry)
            return true
        }

        func tableView(_ tableView: NSTableView, draggingSession session: NSDraggingSession, endedAt point: NSPoint, operation: NSDragOperation) { parent.showHint(nil) }
    }

    private final class SelectionRow: NSTableRowView {
        var color = NSColor.selectedContentBackgroundColor
        override func drawSelection(in dirtyRect: NSRect) {
            color.setFill()
            NSBezierPath(roundedRect: bounds.insetBy(dx: 1, dy: 0), xRadius: 5, yRadius: 5).fill()
        }
        override var interiorBackgroundStyle: NSView.BackgroundStyle { .normal }
    }
}

private final class FileCell: NSTableCellView {
    private let icon = NSImageView(), title = NSTextField(labelWithString: ""), details = NSTextField(labelWithString: "")

    init() {
        super.init(frame: .zero)
        identifier = .init("cell")
        title.font = .systemFont(ofSize: 11.5)
        title.lineBreakMode = .byTruncatingMiddle
        details.font = .monospacedDigitSystemFont(ofSize: 9.5, weight: .regular)
        details.lineBreakMode = .byTruncatingTail
        for view in [icon, title, details] {
            view.translatesAutoresizingMaskIntoConstraints = false
            addSubview(view)
        }
        textField = title
        for view in [title, details] { view.setContentCompressionResistancePriority(.defaultLow, for: .horizontal) }
        NSLayoutConstraint.activate([
            icon.leadingAnchor.constraint(equalTo: leadingAnchor, constant: 4), icon.widthAnchor.constraint(equalToConstant: 18),
            icon.topAnchor.constraint(equalTo: topAnchor, constant: 4), icon.heightAnchor.constraint(equalToConstant: 16),
            title.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 6), title.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -4),
            title.topAnchor.constraint(equalTo: topAnchor, constant: 4),
            details.leadingAnchor.constraint(equalTo: title.leadingAnchor), details.trailingAnchor.constraint(equalTo: title.trailingAnchor),
            details.topAnchor.constraint(equalTo: title.bottomAnchor, constant: 2),
        ])
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    func show(_ name: String, _ text: String, isFolder: Bool, _ palette: Palette, hint: String) {
        icon.image = NSImage(systemSymbolName: isFolder ? "folder.fill" : "doc.fill",
                             accessibilityDescription: isFolder ? T("폴더", "Folder") : T("파일", "File"))
        icon.contentTintColor = palette.rgb(isFolder ? .statusAmber : .accentBlue).nsColor
        title.stringValue = name
        title.textColor = palette.rgb(.textPrimary).nsColor
        details.stringValue = text
        details.textColor = palette.rgb(.textFaint).nsColor
        toolTip = hint
    }
}

/// One line for a file: its name, then its size and its date below the titles of their columns.
private final class FileRowCell: NSTableCellView {
    private let icon = NSImageView(), title = NSTextField(labelWithString: ""), size = NSTextField(labelWithString: ""), date = NSTextField(labelWithString: "")
    private lazy var sizeBesideDate = size.trailingAnchor.constraint(equalTo: date.leadingAnchor, constant: -FileColumns.gap)
    private lazy var sizeAtEdge = size.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -FileColumns.edge)

    init() {
        super.init(frame: .zero)
        identifier = .init("row")
        title.font = .systemFont(ofSize: 11.5)
        title.lineBreakMode = .byTruncatingMiddle
        title.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        for label in [size, date] {
            label.font = .monospacedDigitSystemFont(ofSize: 10.5, weight: .regular)
            label.alignment = .right
            label.lineBreakMode = .byTruncatingTail
        }
        for view in [icon, title, size, date] {
            view.translatesAutoresizingMaskIntoConstraints = false
            addSubview(view)
        }
        textField = title
        NSLayoutConstraint.activate([
            icon.leadingAnchor.constraint(equalTo: leadingAnchor, constant: FileColumns.edge), icon.widthAnchor.constraint(equalToConstant: 18),
            icon.centerYAnchor.constraint(equalTo: centerYAnchor), icon.heightAnchor.constraint(equalToConstant: 16),
            title.leadingAnchor.constraint(equalTo: icon.trailingAnchor, constant: 6),
            title.trailingAnchor.constraint(equalTo: size.leadingAnchor, constant: -FileColumns.gap), title.centerYAnchor.constraint(equalTo: centerYAnchor),
            size.widthAnchor.constraint(equalToConstant: FileColumns.size), size.centerYAnchor.constraint(equalTo: centerYAnchor),
            date.widthAnchor.constraint(equalToConstant: FileColumns.date), date.centerYAnchor.constraint(equalTo: centerYAnchor),
            date.trailingAnchor.constraint(equalTo: trailingAnchor, constant: -FileColumns.edge),
        ])
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("Not used") }

    /// Without a date the size takes its place at the edge.
    func show(_ name: String, size bytes: String, date changed: String?, isFolder: Bool, _ palette: Palette, hint: String) {
        icon.image = NSImage(systemSymbolName: isFolder ? "folder.fill" : "doc.fill",
                             accessibilityDescription: isFolder ? T("폴더", "Folder") : T("파일", "File"))
        icon.contentTintColor = palette.rgb(isFolder ? .statusAmber : .accentBlue).nsColor
        title.stringValue = name
        title.textColor = palette.rgb(.textPrimary).nsColor
        size.stringValue = bytes
        date.stringValue = changed ?? ""
        for label in [size, date] { label.textColor = palette.rgb(.textMuted).nsColor }
        date.isHidden = changed == nil
        NSLayoutConstraint.deactivate([changed == nil ? sizeBesideDate : sizeAtEdge])
        NSLayoutConstraint.activate([changed == nil ? sizeAtEdge : sizeBesideDate])
        toolTip = hint
    }
}

extension NSPasteboard.PasteboardType {
    /// Files of a server. The text names the panel and the connection, so that a drop after a reconnect is refused.
    static let suttyRemoteFiles = NSPasteboard.PasteboardType("com.sutty.remote-files")
}
