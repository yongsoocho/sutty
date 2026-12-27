import SwiftUI
import UniformTypeIdentifiers

struct TroubleshootingSettings: View {
    @ObservedObject var model: AppModel
    @State private var showsBundle = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Title(T("문제 해결", "Troubleshooting"), size: 15)
            Expander(T("고급 · 원시 진단 로그", "Advanced · Raw diagnostic logs"), isOpen: $model.showsLogs) { ConnectionLogView().frame(height: 560) }
            Expander(T("고급 · 지원 번들 내보내기", "Advanced · Export support bundle"), isOpen: $showsBundle) { SupportBundleView(model: model).padding(.top, 10) }
        }
    }
}

// MARK: - Log

/// Everything the connections of this run have reported, newest first.
struct ConnectionLogView: View {
    enum Level { case all, problems, verbose }
    static let limit = 2000

    var log = ConnectionLog.shared
    @State private var query = ""
    @State private var level = Level.all
    @State private var shown: [ConnectionLog.Entry] = []
    @State private var total = 0
    @State private var selected: Int?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "waveform.path.ecg").font(.system(size: 18)).foregroundStyle(palette[.accentTeal]).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 0) {
                    Title(T("연결 로그", "Connection logs"), size: 15)
                    Note(T("현재 실행 중 수집 · 인증 비밀값 마스킹", "Current run · authentication secrets redacted"), .textFaint, size: 10.5)
                }
            }
            HStack(alignment: .top, spacing: 8) {
                Image(systemName: "exclamationmark.triangle").font(.system(size: 16)).foregroundStyle(palette[.statusAmber]).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 2) {
                    Title(T("원시 로그 개인정보 안내", "Raw log privacy notice"), size: 10.5)
                    Note(T("상세 원시 로그에는 호스트 이름, 사용자 이름, 파일 경로, 호스트 키 지문 등 인프라 식별 정보가 포함될 수 있습니다. 외부 공유 전에 내용을 확인하세요.",
                           "Detailed raw logs may contain hostnames, usernames, file paths, host-key fingerprints, and other infrastructure identifiers. Review them before sharing externally."), size: 10.5)
                }
            }
            .padding(10).frame(maxWidth: .infinity, alignment: .leading).background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 7))
            .overlay(RoundedRectangle(cornerRadius: 7).strokeBorder(palette[.statusAmber]))
            Button(T("표시된 원시 로그 복사", "Copy visible raw log")) {
                if !shown.isEmpty { Clipboard.copy(shown.reversed().map(Self.text).joined(separator: "\n\n")) }
            }
            .buttonStyle(.sutty(.standard, height: 28))
            Field(T("호스트, 오류, 단계 검색...", "Search host, error, or stage..."), text: $query)
            HStack(spacing: 8) {
                Choice(selection: $level, options: [(.all, T("모든 단계", "All levels")), (.problems, T("경고 및 오류", "Warnings & errors")), (.verbose, T("상세 로그", "Verbose only"))],
                       label: T("단계", "Level")).frame(width: 150)
                Spacer()
                Text(verbatim: shown.count == total ? total.formatted() : "\(shown.count.formatted()) / \(total.formatted())")
                    .font(.system(size: 10.5)).foregroundStyle(palette[.textFaint])
            }
            if shown.isEmpty {
                VStack(spacing: 7) {
                    Image(systemName: "waveform.path.ecg").font(.system(size: 26)).foregroundStyle(palette[.textFaint]).accessibilityHidden(true)
                    Note(T("표시할 연결 로그가 없습니다", "No connection logs to display"))
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView { LazyVStack(spacing: 7) { ForEach(shown) { row($0) } } }
            }
            ScrollView {
                let entry = shown.first { $0.id == selected }
                Text(verbatim: entry.map(Self.text) ?? T("항목을 선택하면 전체 예외 체인이 표시됩니다.", "Select an entry to inspect its complete exception chain."))
                    .font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[entry == nil ? .textPlaceholder : .textPrimary]).textSelection(.enabled)
                    .frame(maxWidth: .infinity, alignment: .leading).padding(8)
            }
            .frame(height: 110).background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 6))
            .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(palette[.inputBorder]))
        }
        .padding(14)
        .onAppear(perform: reload).onChange(of: query) { reload() }.onChange(of: level) { reload() }
        .onReceive(NotificationCenter.default.publisher(for: ConnectionLog.changed)) { _ in reload() }
    }

    private func row(_ entry: ConnectionLog.Entry) -> some View {
        Button { selected = entry.id } label: {
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Text(verbatim: Self.title(entry.severity)).font(.system(size: 9.5, weight: .semibold)).foregroundStyle(palette[Self.role(entry.severity)])
                        .padding(.horizontal, 6).padding(.vertical, 1).background(palette[.pillBg], in: Capsule())
                    Spacer()
                    Text(verbatim: LogTime.milliseconds.string(from: entry.date)).font(.system(size: 9.5)).foregroundStyle(palette[.textFaint])
                }
                Text(verbatim: Self.session(entry)).font(.system(size: 10.5)).foregroundStyle(palette[.textMuted]).lineLimit(1)
                Text(verbatim: entry.category).font(.system(size: 9.5)).foregroundStyle(palette[.accentViolet]).lineLimit(1)
                Text(verbatim: entry.message.text).font(.system(size: 11)).foregroundStyle(palette[.textPrimary]).lineLimit(3).multilineTextAlignment(.leading)
            }
            .card(entry.id == selected ? .selectionBg : .cardBg, padding: 9, radius: 7)
        }
        .buttonStyle(.plain).accessibilityAddTraits(entry.id == selected ? .isSelected : [])
    }

    private func reload() {
        let all = log.entries
        total = all.count
        shown = Self.filter(all, level, query)
        if !shown.contains(where: { $0.id == selected }) { selected = nil }
    }

    static func filter(_ entries: [ConnectionLog.Entry], _ level: Level, _ query: String) -> [ConnectionLog.Entry] {
        let query = query.trimmed
        return Array(entries.reversed().lazy.filter { entry in
            switch level {
            case .all: break
            case .problems: guard entry.severity >= .warning else { return false }
            case .verbose: guard entry.severity == .verbose else { return false }
            }
            return query.isEmpty || [LogTime.milliseconds.string(from: entry.date), title(entry.severity), session(entry), entry.category,
                                     entry.message.korean, entry.message.english, entry.detail ?? ""].contains { $0.localizedCaseInsensitiveContains(query) }
        }.prefix(limit))
    }

    private static func title(_ severity: ConnectionLog.Severity) -> String {
        switch severity {
        case .verbose: T("상세", "VERBOSE")
        case .debug: T("디버그", "DEBUG")
        case .information: T("정보", "INFO")
        case .warning: T("경고", "WARN")
        case .error: T("오류", "ERROR")
        case .critical: T("위험", "CRITICAL")
        }
    }

    private static func role(_ severity: ConnectionLog.Severity) -> Palette.Role {
        switch severity {
        case .verbose: .textFaint
        case .debug: .accentViolet
        case .information: .statusGreen
        case .warning: .statusAmber
        case .error, .critical: .statusRed
        }
    }

    private static func session(_ entry: ConnectionLog.Entry) -> String { entry.title.isEmpty ? entry.endpoint : "\(entry.title) · \(entry.endpoint)" }

    private static func text(_ entry: ConnectionLog.Entry) -> String {
        "[\(LogTime.milliseconds.string(from: entry.date))] [\(title(entry.severity))] \(session(entry))\n\(entry.category): \(entry.message.text)"
            + (entry.detail.map { "\n\n\($0)" } ?? "")
    }
}

// MARK: - Support bundle

extension AppModel {
    /// The open connections, the active one first, and the last attempt that failed.
    func supportTargets() -> [SupportTarget] {
        var open = workspace.ordered.compactMap(\.ssh)
        let active = workspace.activeSession?.ssh.flatMap { ssh in open.firstIndex { $0 === ssh } } ?? open.indices.last
        if let active { open.insert(open.remove(at: active), at: 0) }
        var targets = open.map { ssh in
            let events = ConnectionEvents.shared.events(ssh.correlation), failure = SupportTarget.failure(in: events)
            let endpoint = ssh.request.target.login.endpoint.description, title = ssh.request.title
            let state = switch ssh.state {
            case .disconnected: ssh.connected == nil ? T("대기 중", "Idle") : T("연결 종료됨", "Disconnected")
            case .connecting: T("연결 중", "Connecting")
            case .connected: T("연결됨", "Connected")
            case .disconnecting: T("연결 종료 중", "Disconnecting")
            case .failed: T("실패", "Failed")
            }
            return SupportTarget(id: ssh.correlation, label: "\(title) — \(endpoint)", title: title, endpoint: endpoint, status: failure.map(Self.text) ?? state,
                                 code: Self.code(failure) ?? ssh.failure?.code ?? "NONE", route: ssh.request.target.route.kind.rawValue,
                                 method: ssh.request.target.login.method.kind.rawValue, events: events)
        }
        if let last = lastFailure, !targets.contains(where: { $0.id == last.correlation }) {
            let events = ConnectionEvents.shared.events(last.correlation), failure = SupportTarget.failure(in: events)
            let title = T("마지막 실패 연결 시도", "Last failed connection attempt")
            targets.append(SupportTarget(id: last.correlation, label: title, title: title,
                                         endpoint: T("보존하지 않음 (탭 닫힘 또는 연결 전 실패)", "Not retained (closed tab or preflight failure)"),
                                         status: failure.map(Self.text) ?? T("실패 진단 보존됨", "Failure diagnostics retained"), code: Self.code(failure) ?? last.failure.code,
                                         route: last.route.rawValue, method: last.method.rawValue, events: events))
        }
        return targets
    }

    private static func text(_ event: ConnectionEvents.Event) -> String { "\(event.stage.title) · \(event.status.title)" }

    private static func code(_ event: ConnectionEvents.Event?) -> String? {
        switch event?.status {
        case .failed(let code): code
        case .cancelled: ConnectionFailure.cancelled.code
        default: nil
        }
    }
}

struct SupportBundleView: View {
    @ObservedObject var model: AppModel
    @State private var targets: [SupportTarget] = []
    @State private var chosen = ""
    @State private var isBusy = false
    @State private var status: (text: String, role: Palette.Role)?
    @Environment(\.palette) private var palette

    private var target: SupportTarget? { targets.first { $0.id == chosen } }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                Title(T("지원 번들", "Support bundle"), size: 15)
                Note(T("선택했거나 가장 최근인 SSH 연결 시도의 비식별 진단 정보만 ZIP으로 저장합니다.",
                       "Save only de-identified diagnostics for the selected or most recent SSH connection attempt as a ZIP."), size: 10.5)
            }
            Labeled(T("대상 연결", "Target connection")) {
                Choice(selection: $chosen, options: targets.map { ($0.id, $0.label) }, label: T("지원 번들 대상 SSH 연결", "SSH connection for the support bundle")).disabled(isBusy || targets.isEmpty)
            }
            if let target { preview(target) }
            card(T("포함", "INCLUDED"), .accentTeal,
                 T("앱 버전·빌드, macOS 버전, Process Architecture, Route·인증 형식, 안정적 Error Code, Correlation ID, 설정 Schema Version, 최근 구조화 단계 이벤트",
                   "App version and build, macOS version, process architecture, route and authentication types, stable error code, correlation ID, settings schema version, and recent structured stage events"), .textPrimary)
            card(T("제외", "EXCLUDED"), .statusAmber,
                 T("Password·OTP·Private Key, Hostname·IP, Username, Host Key Fingerprint, 파일 경로·내용, Terminal Transcript, Command·Output, 원시 로그",
                   "Passwords, OTPs, private keys, hostnames, IP addresses, usernames, host-key fingerprints, file paths or contents, terminal transcripts, commands or output, and raw logs"), .textMuted)
            Button(T("지원 번들 저장…", "Save support bundle…")) { Task { await save() } }.buttonStyle(.sutty(.accent, height: 38, fills: true)).disabled(isBusy || target == nil)
                .accessibilityLabel(T("비식별 지원 번들 저장", "Save de-identified support bundle"))
            if let status { Note(status.text, status.role, size: 10.5).frame(maxWidth: .infinity) }
        }
        .onAppear { refresh() }
    }

    private func card(_ title: String, _ color: Palette.Role, _ text: String, _ role: Palette.Role) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(verbatim: title).font(.system(size: 10.5, weight: .semibold)).kerning(0.6).foregroundStyle(palette[color])
            Note(text, role, size: 10.5)
        }
        .card(radius: 8)
    }

    private func preview(_ target: SupportTarget) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(verbatim: T("내보내기 미리보기", "EXPORT PREVIEW")).font(.system(size: 10.5, weight: .semibold)).kerning(0.6).foregroundStyle(palette[.accentTeal])
            Grid(alignment: .topLeading, horizontalSpacing: 12, verticalSpacing: 5) {
                ForEach([(T("세션", "Session"), target.title), ("Endpoint", target.endpoint), (T("상태", "Status"), target.status), (T("오류 코드", "Error code"), target.code),
                         ("Correlation ID", target.correlation), (T("진단 이벤트", "Diagnostic events"), SupportBundle.selected(target.events).count.formatted())], id: \.0) { name, value in
                    GridRow {
                        Text(verbatim: name).foregroundStyle(palette[.textMuted])
                        Text(verbatim: value).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
                    }
                }
            }
            .font(.system(size: 13))
            Note(T("세션 이름과 Endpoint는 이 화면에서만 확인하며 ZIP에는 포함하지 않습니다.", "The session name and endpoint are shown only in this preview and are not included in the ZIP."), .statusAmber, size: 10.5)
        }
        .card(radius: 8)
    }

    private func refresh() {
        targets = model.supportTargets()
        if target == nil { chosen = targets.first?.id ?? "" }
    }

    private func show(_ korean: String, _ english: String, _ role: Palette.Role) { status = (T(korean, english), role) }

    /// The user agreed to what the preview shows, so a connection that has changed since needs another look.
    private func save() async {
        guard !isBusy, let agreed = target else { return }
        isBusy = true
        defer { isBusy = false }
        func isSame() -> Bool {
            refresh()
            guard target?.id == agreed.id else {
                show("선택한 연결을 더 이상 사용할 수 없습니다. 대상을 다시 확인하세요.", "The selected connection is no longer available. Review the target again.", .statusAmber)
                return false
            }
            guard target == agreed else {
                show("대상 연결의 상태가 변경되었습니다. 새 미리보기를 확인한 뒤 다시 저장하세요.", "The selected connection changed. Review the new preview and save again.", .statusAmber)
                return false
            }
            return true
        }
        guard isSame() else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.zip]
        panel.directoryURL = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first
        panel.nameFieldStringValue = "Sutty-support-\(LogTime.file.string(from: .now)).zip"
        guard await panel.begin() == .OK, let file = panel.url, isSame() else { return }
        show("지원 번들을 만드는 중…", "Creating support bundle…", .textMuted)
        do {
            let data = try SupportBundle.data(agreed)
            try data.write(to: file, options: .atomic)
            let hash = SupportBundle.hash(data).prefix(12)
            show("\(file.lastPathComponent) 저장 완료 · SHA-256 \(hash)…", "Saved \(file.lastPathComponent) · SHA-256 \(hash)…", .statusGreen)
        } catch {
            show("지원 번들을 저장하지 못했습니다. 저장 위치와 권한을 확인하세요.", "The support bundle could not be saved. Check the destination and permissions.", .statusRed)
        }
    }
}
