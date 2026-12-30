import SwiftUI

/// What the hosts page shows, read again after every change.
@MainActor
final class HostList: ObservableObject {
    enum Item: Identifiable, Equatable {
        case saved(HostProfile)
        /// With the saved host for the same server, if there is one.
        case visit(HistoryEntry, HostProfile?)

        var id: String {
            switch self {
            case .saved(let host): host.id
            case .visit(let entry, _): "#\(entry.id)"
            }
        }

        var host: HostProfile? {
            switch self {
            case .saved(let host): host
            case .visit(_, let host): host
            }
        }

        var alias: String {
            switch self {
            case .saved(let host): host.displayName.isEmpty ? host.address : host.displayName
            case .visit(let entry, _): entry.alias.isEmpty ? entry.host : entry.alias
            }
        }

        /// The server, or the command of a saved command.
        var server: String {
            switch self {
            case .saved(let host): host.isCommand ? host.launchCommand : host.host
            case .visit(let entry, _): entry.host
            }
        }

        @MainActor var label: String {
            if case .saved(let host) = self, host.isCommand { return T("외부 터미널 · \(server)", "External terminal · \(server)") }
            if isTelnet { return "Telnet · \(server)" }
            return server
        }

        private var isTelnet: Bool {
            switch self {
            case .saved(let host): host.isTelnet
            case .visit(let entry, _): entry.isTelnet
            }
        }

        private var username: String {
            switch self {
            case .saved(let host): host.username
            case .visit(let entry, _): entry.username
            }
        }

        private var port: Int {
            switch self {
            case .saved(let host): host.port
            case .visit(let entry, _): entry.port
            }
        }

        /// The account and the port as well, for the list view and the tooltip.
        @MainActor var fullLabel: String {
            if case .saved(let host) = self, host.isCommand { return label }
            if isTelnet { return label }
            return (username.trimmed.isEmpty ? "" : "\(username.trimmed)@") + "\(server):\(port)"
        }

        var tags: [String] {
            switch self {
            case .saved(let host): host.tags
            case .visit(let entry, _): entry.tags
            }
        }

        /// A card shows the tags of a saved host only.
        var shownTags: [String] { if case .saved = self { tags } else { [] } }

        /// The last connection, the group and the environment, for the list view.
        @MainActor func detail(now: Date = .now) -> String {
            let environment = host?.environment ?? .unclassified
            return [HostCard.age(lastConnected, now: now), host?.groupName.trimmed ?? "", environment == .unclassified ? "" : environment.title]
                .filter { !$0.isEmpty }.joined(separator: " · ")
        }

        var lastConnected: Date? {
            switch self {
            case .saved(let host): host.lastConnected
            case .visit(let entry, _): entry.date
            }
        }

        var outcome: HistoryEntry.Outcome? { if case .visit(let entry, _) = self { entry.outcome } else { nil } }

        func matches(_ query: String) -> Bool {
            let fields = [alias, server, username, host?.groupName ?? "", host?.environment.rawValue ?? ""] + tags
            return fields.contains { $0.localizedCaseInsensitiveContains(query) }
        }
    }

    @Published private(set) var favorites: [Item] = []
    @Published private(set) var saved: [Item] = []
    @Published private(set) var recent: [Item] = []
    @Published private(set) var commands: [LauncherStore.Entry] = []
    @Published private(set) var isUnavailable = false
    @Published var query = ""
    /// Counts up to move the keyboard to the search field.
    @Published var searchCount = 0

    private let hosts: HostStore
    private let history: HistoryStore
    private let launcher: LauncherStore

    init(hosts: HostStore = .shared, history: HistoryStore = .shared, launcher: LauncherStore = .shared) {
        (self.hosts, self.history, self.launcher) = (hosts, history, launcher)
        reload()
    }

    func reload() {
        commands = (try? launcher.recent()) ?? []
        do {
            try history.purge(olderThanDays: SettingsStore.shared.current.historyRetentionDays)
            let all = try hosts.all(limit: 1000)
            let servers = Dictionary(grouping: all.filter { !$0.isCommand }, by: \.identity)
            favorites = all.filter(\.isFavorite).map(Item.saved)
            saved = all.filter { !$0.isFavorite }.map(Item.saved)
            recent = try history.recent(150).map { .visit($0, Self.host(of: $0, in: servers)) }
            isUnavailable = false
        } catch { (favorites, saved, recent, isUnavailable) = ([], [], [], true) }
    }

    /// The saved host behind an entry: the one it was opened from, or the only one with the same server, account and kind of route.
    /// With several, none is better than the wrong one.
    private static func host(of entry: HistoryEntry, in servers: [String: [HostProfile]]) -> HostProfile? {
        let same = (servers[HostProfile.identity(entry.host, entry.port, entry.username)] ?? []).filter { $0.isTelnet == entry.isTelnet }
        if let id = entry.hostID, let host = same.first(where: { $0.id == id }) { return host }
        let fitting = same.filter { $0.route.kind == entry.route && ($0.route.disableDirect || !entry.requiresRoute) }
        return fitting.count == 1 ? fitting[0] : nil
    }

    func matching(_ items: [Item]) -> [Item] {
        let query = query.trimmed
        return query.isEmpty ? items : items.filter { $0.matches(query) }
    }

    // MARK: Changes

    private func attempt(_ body: () throws -> Void) async {
        do { try body() } catch let error as InvalidValue {
            await DialogCenter.shared.tell(T("저장하지 않았습니다", "Not saved"), T("입력한 값을 확인하세요.", "Check the values.") + "\n" + error.localizedDescription)
        } catch {
            await DialogCenter.shared.tell(T("호스트 저장소 오류", "Host storage error"),
                T("호스트 또는 접속 기록 변경을 완료하지 못했습니다. 저장소 접근 권한과 디스크 상태를 확인하세요.",
                  "The host or connection history change could not be completed. Check storage permissions and disk health."))
        }
        reload()
    }

    /// The star. Someone who was visited but never saved becomes a saved host.
    func toggleFavorite(_ item: Item) async {
        await attempt {
            if let host = item.host { return try hosts.setFavorite(!host.isFavorite, for: host.id) }
            guard case .visit(let entry, _) = item else { return }
            var host = HostProfile()
            if entry.isTelnet { host.launchKind = HostProfile.telnetKind }
            (host.displayName, host.host, host.port, host.username) = (entry.alias, entry.host, entry.port, entry.username)
            (host.authMethod, host.privateKeyPath, host.tags, host.isFavorite) = (entry.authMethod, entry.privateKeyPath, entry.tags, true)
            // The route has to be chosen again. Until then the host must not be reached without one.
            host.route.disableDirect = entry.route != .direct || entry.requiresRoute
            _ = try hosts.save(host)
        }
    }

    func delete(_ item: Item) async {
        let isVisit = item.outcome != nil
        let answer = await DialogCenter.shared.ask(
            isVisit ? T("접속 기록 삭제", "Delete connection history entry") : T("저장 호스트 삭제", "Delete saved host"),
            isVisit ? T("'\(item.alias)'의 이 접속 기록만 삭제할까요? 저장 호스트와 즐겨찾기, 다른 접속 기록은 유지됩니다.",
                        "Delete only this connection history entry for '\(item.alias)'? Saved hosts, favorites, and other connection history will be kept.")
                : T("'\(item.alias)' 저장 호스트를 삭제할까요? 접속 기록은 유지됩니다.",
                    "Delete the saved host '\(item.alias)'? Connection history will be kept."),
            primary: T("삭제", "Delete"))
        guard answer == .primary else { return }
        var isSecretLeft = false
        await attempt {
            switch item {
            case .visit(let entry, _): try history.delete(entry.id)
            case .saved(let host):
                // Another window may have saved a new password since the list was read.
                let credential = try hosts.host(host.id)?.credentialID
                _ = try hosts.delete(host.id)
                do { try hosts.discardCredential(credential) } catch { isSecretLeft = true }
            }
        }
        if isSecretLeft {
            await DialogCenter.shared.tell(T("저장된 비밀번호가 남았습니다", "The saved password is still there"),
                T("호스트는 삭제했지만 키체인에 저장된 비밀번호는 지우지 못했습니다. 이전 버전의 Sutty가 저장한 항목일 수 있습니다. 키체인 접근 앱에서 'Sutty' 항목을 삭제하세요.",
                  "The host was deleted, but its password in the Keychain was not. An earlier version of Sutty may have stored it. Delete the 'Sutty' item in Keychain Access."))
        }
    }

    func organize(_ host: HostProfile) async {
        let name = Box(host.displayName), group = Box(host.groupName), tags = Box(host.tags.joined(separator: "\n")), environment = Box(host.environment)
        let answer = await DialogCenter.shared.ask(T("이름·그룹·태그 편집", "Edit name, group and tags"), primary: T("저장", "Save"), standard: .primary) {
            VStack(alignment: .leading, spacing: 12) {
                BoxField(box: name, label: T("이름", "Name"))
                BoxField(box: group, label: T("그룹", "Group"), focuses: false)
                LinesField(box: tags, label: T("태그 (줄마다 하나, 최대 16개)", "Tags (one per line, up to 16)"))
                BoxChoice(box: environment, options: HostEnvironment.allCases.map { ($0, $0.title) }, label: T("환경", "Environment"))
            }
        }
        guard answer == .primary else { return }
        await attempt {
            let labels = tags.value.split(whereSeparator: \.isNewline).map { String($0).trimmed }.filter { !$0.isEmpty }
            guard try hosts.organize(host, name: name.value, group: group.value, tags: labels, environment: environment.value) else {
                throw InvalidValue("The host changed in the meantime.")
            }
        }
        AppModel.shared.organized(host.id)
    }

    func duplicate(_ host: HostProfile, alias: String) async {
        let name = Box("\(alias.prefix(120)) (copy)")
        let answer = await DialogCenter.shared.ask(T("호스트 복제", "Duplicate host"), primary: T("복제", "Duplicate"), standard: .primary) {
            VStack(alignment: .leading, spacing: 12) {
                BoxField(box: name, label: T("새 호스트 이름", "New host name"))
                Note(T("연결 설정과 로컬 키 경로를 복제합니다. 저장된 비밀번호 연결은 복제하지 않습니다.",
                       "Copies connection settings and local key paths. Saved password bindings are not copied."), size: 12)
            }
        }
        if answer == .primary { await attempt { _ = try hosts.duplicate(host.id, name: name.value) } }
    }

    func setAlias(_ host: HostProfile) async {
        let alias = Box(host.authenticationAlias ?? "")
        let answer = await DialogCenter.shared.ask(T("호스트 인증 별칭", "Host authentication alias"), primary: T("저장", "Save"), standard: .primary) {
            VStack(alignment: .leading, spacing: 12) {
                BoxField(box: alias, label: T("인증 별칭 (예: team-dev)", "Authentication alias (e.g. team-dev)"))
                Note(T("공유할 논리적 이름입니다. 팀원은 가져온 호스트를 열어 이 이름에 맞는 자신의 키·계정을 설정합니다. 별칭은 비밀번호나 다른 PC의 자격증명 ID가 아닙니다.",
                       "A logical name to share. Team members open the imported host and configure their own key/account for this name. The alias is not a password or another PC's credential ID."), size: 12)
            }
        }
        if answer == .primary { await attempt { try hosts.setAlias(alias.value, for: host.id) } }
    }
}

/// Several lines of text in a question.
struct LinesField: View {
    @ObservedObject var box: Box<String>
    let label: String
    var height: CGFloat = 96
    @Environment(\.palette) private var palette

    var body: some View {
        Labeled(label) {
            TextEditor(text: $box.value).font(.system(size: 12.5)).foregroundStyle(palette[.textPrimary]).scrollContentBackground(.hidden)
                .padding(6).frame(height: height).background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 7))
                .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.inputBorder])).accessibilityLabel(label)
        }
    }
}

struct HostListView: View {
    @ObservedObject var list: HostList
    @ObservedObject private var settings = SettingsStore.shared
    @FocusState private var isSearching: Bool
    @State private var cardColumns = 1

    /// Keep the S04 column count stable with either overlay or permanent scrollbars.
    nonisolated static func columns(panelWidth: CGFloat) -> Int {
        let available = panelWidth - 2 * 12 - 16
        return max(1, Int((available + 6) / (136 + 6)))
    }
    @Environment(\.palette) private var palette

    var body: some View {
        let favorites = list.matching(list.favorites), saved = list.matching(list.saved), recent = list.matching(list.recent)
        let asRows = settings.current.hostListAsRows
        // The switch sits on the first title that shows, so it stays in reach without favorites.
        let first = !favorites.isEmpty ? 0 : !saved.isEmpty ? 1 : 2
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Title(T("호스트", "Hosts"), size: 15)
                Field(T("호스트 검색...", "Search hosts..."), text: $list.query).focused($isSearching).accessibilityIdentifier("hosts.search")
                section(T("즐겨찾기", "FAVORITES"), favorites, asRows: asRows, hasSwitch: first == 0)
                section(T("저장 호스트", "SAVED HOSTS"), saved, asRows: asRows, hasSwitch: first == 1)
                section(T("최근 접속", "RECENT"), recent, asRows: asRows, hasSwitch: first == 2)
                if list.isUnavailable {
                    message(T("호스트 저장소를 열 수 없습니다", "Host storage is unavailable"), .statusRed)
                } else if favorites.isEmpty, saved.isEmpty, recent.isEmpty {
                    message(list.query.trimmed.isEmpty ? T("저장된 호스트와 접속 기록이 없습니다", "No saved hosts or connection history")
                                : T("검색 결과가 없습니다", "No matching hosts"), .textMuted)
                }
            }
            .padding(.horizontal, 12).padding(.top, 4).padding(.bottom, 12)
        }
        .onGeometryChange(for: Int.self) { Self.columns(panelWidth: $0.size.width) } action: { cardColumns = $0 }
        .onChange(of: list.searchCount) { isSearching = true }
        .onAppear { if list.searchCount > 0 { DispatchQueue.main.async { isSearching = true } } }
    }

    private func message(_ text: String, _ role: Palette.Role) -> some View {
        Text(verbatim: text).font(.system(size: 12)).foregroundStyle(palette[role]).frame(maxWidth: .infinity).padding(.top, 32)
    }

    @ViewBuilder
    private func section(_ title: String, _ items: [HostList.Item], asRows: Bool, hasSwitch: Bool) -> some View {
        if !items.isEmpty {
            HStack(spacing: 4) {
                FormLabel(title)
                Spacer(minLength: 0)
                if hasSwitch {
                    viewButton("square.grid.2x2", T("블록형 보기", "Card view"), isOn: !asRows, id: "hosts.viewCards") { show(rows: false) }
                    viewButton("list.bullet", T("목록형 보기 (한 줄에 하나씩 자세히)", "List view (one detailed row per host)"), isOn: asRows, id: "hosts.viewRows") {
                        show(rows: true)
                    }
                }
            }
            if asRows {
                LazyVStack(spacing: 6) { ForEach(items) { HostCard(item: $0, list: list, isRow: true) } }
            } else {
                // The cards of one section have one height: if one of them has tags, all keep the line for them.
                let keepsTagLine = items.contains { !$0.shownTags.isEmpty }
                LazyVGrid(columns: Array(repeating: GridItem(.flexible(minimum: 136), spacing: 6), count: cardColumns), spacing: 6) {
                    ForEach(items) { HostCard(item: $0, list: list, keepsTagLine: keepsTagLine) }
                }
            }
        }
    }

    /// One half of the switch between cards and lines: 28 × 26.
    private func viewButton(_ symbol: String, _ name: String, isOn: Bool, id: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.textPrimary]).frame(width: 28, height: 26)
        }
        .buttonStyle(.sutty(isOn ? .iconSelected : .icon, height: nil))
        .named(name).accessibilityAddTraits(isOn ? .isSelected : []).accessibilityIdentifier(id)
    }

    /// The choice is for all three sections and is kept in the settings.
    private func show(rows: Bool) {
        guard settings.current.hostListAsRows != rows else { return }
        settings.change { $0.hostListAsRows = rows }
    }
}

/// One host: a small card, or a line of the full width that also shows the account, the port, the group and the environment.
struct HostCard: View {
    let item: HostList.Item
    let list: HostList
    var isRow = false
    /// Another card of the section has tags, so this one keeps the room for one line of them.
    var keepsTagLine = false
    @State private var isHovered = false
    @Environment(\.palette) private var palette

    var body: some View {
        let isFavorite = item.host?.isFavorite == true
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 6) {
                Text(verbatim: item.alias).font(.system(size: isRow ? 13.5 : 12.5, weight: .semibold)).foregroundStyle(palette[.textPrimary])
                    .lineLimit(1).truncationMode(.tail).help(item.alias)
                Spacer(minLength: 0)
                HStack(spacing: 3) {
                    let target = ": \(item.alias) (\(item.server))"
                    IconButton(isFavorite ? "star.fill" : "star", (isFavorite ? T("즐겨찾기에서 제거", "Remove from favorites") : T("즐겨찾기에 추가", "Add to favorites")) + target,
                               size: 26, fontSize: 12, isPlain: true, role: isFavorite ? .accentTeal : .textFaint) { Task { await list.toggleFavorite(item) } }
                    IconButton("xmark", deleteTitle + target, size: 26, fontSize: 9, isPlain: true, role: .textFaint) { Task { await list.delete(item) } }
                }
            }
            Text(verbatim: isRow ? item.fullLabel : item.label).font(.system(size: isRow ? 12 : 11, design: .monospaced)).foregroundStyle(palette[.textMuted])
                .lineLimit(1).truncationMode(.tail).help(item.fullLabel)
            tagArea
            HStack(spacing: 5) {
                if let outcome = item.outcome, outcome != .unknown {
                    Circle().fill(palette[outcome == .success ? .statusGreen : outcome == .failed ? .statusRed : .statusAmber]).frame(width: 6, height: 6)
                        .help(outcome == .success ? T("연결 성공", "Connection succeeded") : outcome == .failed ? T("연결 실패", "Connection failed") : T("연결 취소", "Connection cancelled"))
                }
                Text(verbatim: isRow ? item.detail() : Self.age(item.lastConnected)).font(.system(size: isRow ? 11 : 10)).foregroundStyle(palette[.textFaint])
                    .lineLimit(1).truncationMode(.tail).help(item.detail())
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 9).frame(maxWidth: .infinity, alignment: .leading)
        .background(palette[isHovered ? .cardBgHover : .cardBg], in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
        .contentShape(Rectangle())
        .onHover { isHovered = $0 }
        .onTapGesture { open() }
        .contextMenu { menu }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("\(item.alias), \(item.label)")
        .accessibilityAction { open() }
        .accessibilityIdentifier("host.\(item.alias)")
    }

    /// A line shows every tag. A card shows one line of them and the rest in the tooltip, so that the last connection keeps its place.
    @ViewBuilder
    private var tagArea: some View {
        let tags = item.shownTags
        if isRow {
            if !tags.isEmpty { FlowLayout(spacing: 5, rowSpacing: 2) { ForEach(tags, id: \.self) { Pill($0, .selection, size: 9.5) } } }
        } else if !tags.isEmpty || keepsTagLine {
            // An invisible tag gives the line its height. Tags that do not fit start a second line, which is cut off.
            let line = Pill("Ag", .selection, size: 9.5).hidden().accessibilityHidden(true).frame(maxWidth: .infinity, alignment: .leading)
            if tags.isEmpty { line } else {
                line.overlay(alignment: .topLeading) {
                    FlowLayout(spacing: 5, rowSpacing: 2) { ForEach(tags, id: \.self) { Pill($0, .selection, size: 9.5) } }
                }
                .clipped().help(tags.joined(separator: ", "))
            }
        }
    }

    private var deleteTitle: String {
        item.outcome != nil ? T("이 접속 기록 삭제", "Delete this connection history entry") : T("저장 호스트 삭제", "Delete saved host")
    }

    private func open() { Task { await AppModel.shared.open(item) } }

    @ViewBuilder
    private var menu: some View {
        if case .saved(let host) = item {
            if !host.isCommand {
                Button(T("연결 정보 편집…", "Edit connection…"), systemImage: "slider.horizontal.3") { Task { await AppModel.shared.editHost(host.id) } }
                if host.isSSH { Button(T("내 접속 경로…", "My connection route…")) { Task { await AppModel.shared.chooseRoute(host.id) } } }
                Button(T("이름·그룹·태그 편집…", "Edit name, group and tags…"), systemImage: "pencil") { Task { await list.organize(host) } }
                Button(T("저장 호스트 복제", "Duplicate saved host"), systemImage: "doc.on.doc") { Task { await list.duplicate(host, alias: item.alias) } }
                if host.isSSH { Button(T("인증 별칭 설정", "Set authentication alias")) { Task { await list.setAlias(host) } } }
            }
        }
        Button(deleteTitle, systemImage: "trash", role: .destructive) { Task { await list.delete(item) } }
    }

    static func age(_ date: Date?, now: Date = .now) -> String {
        guard let date else { return T("접속 기록 없음", "Never connected") }
        let minutes = Int(now.timeIntervalSince(date) / 60)
        switch minutes {
        case ..<1: return T("방금", "Just now")
        case ..<60: return T("\(minutes)분 전", "\(minutes) min ago")
        case ..<1440: return T("\(minutes / 60)시간 전", "\(minutes / 60)h ago")
        case ..<43200: return T("\(minutes / 1440)일 전", "\(minutes / 1440)d ago")
        default: return LogTime.day.string(from: date)
        }
    }
}
