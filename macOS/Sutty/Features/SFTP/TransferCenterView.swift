import SwiftUI

/// The saved transfers of all tabs.
struct TransferCenterView: View {
    private enum Filter: CaseIterable { case all, active, recoverable, failed, completed, cancelled, skipped }

    /// Without a heading, and with the filters behind a button.
    var isCompact = false
    @ObservedObject private var center = TransferCenter.shared
    @State private var filter = Filter.all
    @State private var direction: TransferDirection?
    @State private var target = ""
    @State private var showsFilters = false
    @State private var status: String?
    @Environment(\.palette) private var palette

    var body: some View {
        let jobs = shown
        VStack(alignment: .leading, spacing: 12) {
            if !isCompact {
                VStack(alignment: .leading, spacing: 3) {
                    Title(T("전송", "Transfers"), size: 20)
                    Note(T("저장된 큐를 실시간으로 확인하고 제어합니다. 일치하는 Files 세션이 연결되어 있을 때만 단일 전송 제어가 활성화됩니다.",
                           "Monitor and control the durable queue live. Single-transfer controls are enabled only while a matching Files session is connected."))
                }
            }
            FlowLayout(spacing: 8) {
                Button(T("완료 기록 정리", "Clear completed"), action: removeAll).disabled(!center.jobs.contains { $0.state == .completed })
                    .accessibilityLabel(T("완료된 전송 모두 제거", "Remove all completed transfers"))
                Button(T("새로 고침", "Refresh")) {
                    center.refresh()
                    status = T("전송 큐를 새로 고쳤습니다.", "Transfer queue refreshed.")
                }
                .help(T("저장된 전송 큐를 다시 읽습니다.", "Read the durable transfer queue again.")).accessibilityLabel(T("전송 목록 새로 고침", "Refresh transfer list"))
                if isCompact {
                    Button(T("필터", "Filters")) { showsFilters.toggle() }.accessibilityLabel(T("전송 큐 필터 표시 또는 숨기기", "Show or hide transfer queue filters"))
                }
            }
            .buttonStyle(.sutty)
            if !isCompact || showsFilters { filters }
            FlowLayout(spacing: 10, rowSpacing: 3) {
                text(T("업데이트 ", "Updated ") + center.updated.formatted(date: .numeric, time: .shortened), .textFaint)
                text(outcome(jobs), .textMuted)
                text(jobs.count == center.jobs.count ? jobs.count.formatted() : "\(jobs.count.formatted()) / \(center.jobs.count.formatted())", .textFaint)
            }
            if let error = center.error { text(T("전송 큐를 읽을 수 없습니다: ", "Could not read the transfer queue: ") + error, .statusRed) }
            if let damaged = center.damaged { text(Self.describe(damaged), .statusRed).textSelection(.enabled).fixedSize(horizontal: false, vertical: true) }
            if let status { text(status, .textMuted) }
            if jobs.isEmpty { empty } else {
                ScrollView {
                    LazyVStack(spacing: 8) { ForEach(jobs) { JobCard(job: $0, center: center) { status = $0 } } }
                }
                .accessibilityLabel(T("저장된 전송 작업", "Saved transfer jobs"))
            }
        }
        .padding(12)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    static func describe(_ damaged: URL) -> String {
        T("이전 전송 기록이 손상되어 읽을 수 없습니다. 원본은 아래에 보관했으며 새 전송은 계속할 수 있습니다. 중단된 전송은 이어받지 않으니 다시 시작하세요.\n\(damaged.path)",
          "The earlier transfer records are damaged and cannot be read. The file is kept below, and new transfers go on. Interrupted ones are not resumed. Start them again.\n\(damaged.path)")
    }

    private var shown: [TransferJob] {
        let target = target.trimmed
        return center.jobs.filter { job in
            let isShown = switch filter {
            case .all: true
            case .active: job.state == .pending || job.state == .running
            case .recoverable: job.state == .paused || job.state == .interrupted
            case .failed: job.state == .failed
            case .completed: job.state == .completed && !job.wasSkipped
            case .cancelled: job.state == .cancelled
            case .skipped: job.wasSkipped
            }
            return isShown && (direction == nil || job.direction == direction)
                && (target.isEmpty || job.targets.contains { $0.name.localizedCaseInsensitiveContains(target) || $0.id.localizedCaseInsensitiveContains(target) })
        }
    }

    private var filters: some View {
        FlowLayout(spacing: 8) {
            Choice(selection: $filter, options: [
                (.all, T("모든 상태", "All states")), (.active, T("대기 및 진행 중", "Pending and active")), (.recoverable, T("일시 정지 및 복구 필요", "Paused and recoverable")),
                (.failed, T("실패", "Failed")), (.completed, T("완료", "Completed")), (.cancelled, T("취소됨", "Cancelled")), (.skipped, T("건너뜀", "Skipped")),
            ], label: T("전송 상태 필터", "Transfer state filter")).frame(width: 210)
            Choice(selection: $direction, options: [
                (nil, T("모든 방향", "All directions")), (.upload, T("업로드", "Uploads")), (.download, T("다운로드", "Downloads")),
            ], label: T("전송 방향 필터", "Transfer direction filter")).frame(width: 150)
            Field(T("호스트 또는 대상 검색", "Filter host or target"), text: $target).frame(width: 240)
        }
    }

    private var empty: some View {
        VStack(spacing: 8) {
            Image(systemName: "arrow.down.to.line").font(.system(size: 28)).foregroundStyle(palette[.textFaint])
            Text(verbatim: center.jobs.isEmpty ? T("저장된 전송 작업이 없습니다.", "There are no saved transfer jobs.")
                : T("선택한 상태에 해당하는 전송 작업이 없습니다.", "No transfer jobs match the selected state."))
                .font(.system(size: 11.5)).foregroundStyle(palette[.textMuted])
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity).frame(minHeight: 90)
    }

    private func text(_ text: String, _ role: Palette.Role) -> some View { Text(verbatim: text).font(.system(size: 10.5)).foregroundStyle(palette[role]) }

    private func outcome(_ jobs: [TransferJob]) -> String {
        let skipped = jobs.filter(\.wasSkipped).count, completed = jobs.filter { $0.state == .completed }.count - skipped
        let failed = jobs.filter { $0.state == .failed }.count
        return T("표시된 작업 중 완료 \(completed.formatted()) · 전부 건너뜀 \(skipped.formatted()) · 실패 \(failed.formatted())",
                 "Visible jobs: completed \(completed.formatted()) · entirely skipped \(skipped.formatted()) · failed \(failed.formatted())")
    }

    private func removeAll() {
        do {
            let removed = try center.removeCompleted()
            status = removed > 0 ? T("완료된 전송 기록 \(removed.formatted())개를 제거했습니다.", "Removed \(removed.formatted()) completed transfer(s).")
                : T("제거할 완료 기록이 없습니다.", "There are no completed transfers to remove.")
        } catch {
            status = T("완료 기록을 정리하지 못했습니다: \(error.localizedDescription)", "Could not clear completed transfers: \(error.localizedDescription)")
        }
    }
}

private struct JobCard: View {
    let job: TransferJob
    @ObservedObject var center: TransferCenter
    let say: (String) -> Void
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 9) {
                Image(systemName: job.direction == .upload ? "arrow.up.to.line" : "arrow.down.to.line").font(.system(size: 15)).foregroundStyle(palette[.accentTeal])
                VStack(alignment: .leading, spacing: 1) {
                    Text(verbatim: job.name).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1).truncationMode(.middle)
                    Text(verbatim: targets).font(.system(size: 10.5)).foregroundStyle(palette[.textMuted]).lineLimit(1).help(targets)
                }
                Spacer(minLength: 6)
                if center.busy.contains(job.id) { ProgressView().controlSize(.mini) }
                Text(verbatim: state).font(.system(size: 10, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1)
                    .padding(.horizontal, 8).padding(.vertical, 2).background(palette[.pillBg], in: Capsule())
            }
            Text(verbatim: "\(job.source)  →  \(job.destination)").font(.system(size: 10.5)).foregroundStyle(palette[.textMuted]).lineLimit(1).truncationMode(.middle)
                .help("\(job.source)  →  \(job.destination)")
            if job.state != .cancelled || job.total > 0 {
                HStack(spacing: 8) {
                    ProgressLine(fraction: job.state == .running && job.total == 0 ? nil : job.percent / 100)
                    Text(verbatim: percent).font(.system(size: 10)).foregroundStyle(palette[.textFaint]).frame(minWidth: 54, alignment: .trailing)
                }
            }
            if !hint.isEmpty { Note(hint, size: 10.5) }
            if !error.isEmpty { Text(verbatim: error).font(.system(size: 10.5)).foregroundStyle(palette[.statusRed]).lineLimit(2).help(error) }
            Text(verbatim: job.updated.formatted(date: .numeric, time: .shortened)).font(.system(size: 10)).foregroundStyle(palette[.textFaint])
            FlowLayout {
                Button(T("로컬 폴더 열기", "Open local folder"), action: openFolder)
                action(.pause, T("일시 정지", "Pause"), T("\(job.name) 전송 일시 정지", "Pause transfer \(job.name)"),
                       T("\(job.name) 일시 정지를 요청하는 중…", "Requesting pause for \(job.name)…"))
                action(.resume, T("재개", "Resume"), T("\(job.name) 전송 재개", "Resume transfer \(job.name)"),
                       T("\(job.name) 재개를 요청하는 중…", "Requesting resume for \(job.name)…"))
                action(.retry, T("실패만 재시도", "Retry failed"), T("\(job.name) 실패 대상 재시도", "Retry failed targets for \(job.name)"),
                       T("\(job.name) 실패 대상 재시도를 요청하는 중…", "Requesting failed-target retry for \(job.name)…"))
                action(.cancel, T("취소", "Cancel"), T("\(job.name) 전송 취소", "Cancel transfer \(job.name)"),
                       T("\(job.name) 취소를 요청하는 중…", "Requesting cancellation for \(job.name)…"))
                if job.isRemovable {
                    Button(T("기록 제거", "Remove"), action: remove).accessibilityLabel(T("\(job.name) 전송 기록 제거", "Remove the record of transfer \(job.name)"))
                }
            }
            .buttonStyle(.sutty(.standard, height: 28))
        }
        .card(padding: 13, radius: 8)
    }

    @ViewBuilder
    private func action(_ action: TransferCenter.Action, _ title: String, _ name: String, _ started: String) -> some View {
        if has(action) {
            Button(title) {
                say(started)
                Task { say(await center.run(action, job.id)) }
            }
            .disabled(!center.can(action, job)).help(center.reason(action, job)).accessibilityLabel(name)
        }
    }

    /// Whether the state asks for the button. It can still be disabled.
    private func has(_ action: TransferCenter.Action) -> Bool {
        let states = job.targets.map(\.state)
        return switch action {
        case .pause: states.contains { $0 == .pending || $0 == .running }
        case .resume: states.contains { $0 == .paused || $0 == .interrupted }
        case .retry: states.contains(.failed)
        case .cancel: states.contains { [.pending, .running, .paused, .interrupted].contains($0) }
        }
    }

    private var targets: String {
        var names: [String] = []
        for name in job.targets.map(\.name.trimmed) where !name.isEmpty && !names.contains(name) { names.append(name) }
        let more = names.count > 3 ? T(" 외 \(names.count - 3)개", " +\(names.count - 3) more") : ""
        let mode = switch job.mode {
        case .single: T("단일 전송", "single transfer")
        case .fanOut: T("여러 대상", "multiple targets")
        case .fanIn: T("여러 원본", "multiple sources")
        }
        return "\(job.direction == .upload ? T("업로드", "Upload") : T("다운로드", "Download")) · \(mode) · "
            + (names.isEmpty ? T("대상 정보 없음", "Target not recorded") : names.prefix(3).joined(separator: ", ") + more)
    }

    private var state: String {
        switch job.state {
        case .pending: return T("대기", "Pending")
        case .running:
            let latest = job.targets.filter { $0.state == .running }.max { $0.updated < $1.updated }
            return TransferPhase.title(latest?.phase, fraction: job.percent / 100).text
        case .paused: return T("일시 정지됨", "Paused")
        case .interrupted: return T("복구 필요", "Interrupted")
        case .failed: return T("실패", "Failed")
        case .completed:
            return TransferPhase.result(transferred: job.targets.reduce(0) { $0 + $1.files }, skipped: job.targets.reduce(0) { $0 + $1.skipped },
                                        resumed: job.targets.reduce(0) { $0 + $1.resumed }, links: job.targets.reduce(0) { $0 + ($1.links ?? 0) }).text
        case .cancelled: return T("취소됨", "Cancelled")
        }
    }

    private var percent: String {
        if job.wasSkipped || job.state != .completed && job.total == 0 { return "—" }
        return job.state == .completed ? "100%" : T("데이터 \(Int(job.percent.rounded()))%", "Data \(Int(job.percent.rounded()))%")
    }

    private var hint: String {
        for action in [TransferCenter.Action.resume, .retry] where has(action) { return center.can(action, job) ? "" : center.reason(action, job) }
        return ""
    }

    private var error: String {
        if job.needsEditReview, [.failed, .interrupted, .paused].contains(job.state) {
            return T("파일 > 편집본에서 원격 변경을 확인한 뒤 다시 반영하세요. 로컬 편집본은 보관됩니다.",
                     "Review remote changes in Files > Edits before uploading again. The local working copy is retained.")
        }
        return job.targets.lazy.compactMap { $0.failure?.text }.first { !$0.trimmed.isEmpty } ?? ""
    }

    private func openFolder() {
        let path = job.direction == .upload ? job.source : job.destination
        let folder = LocalFiles.isFolder(path) ? path : (path as NSString).deletingLastPathComponent
        if !path.hasPrefix("/") || !LocalFiles.isFolder(folder) || !NSWorkspace.shared.open(URL(fileURLWithPath: folder)) {
            say(T("로컬 폴더를 열 수 없습니다. 폴더가 아직 존재하는지 확인하세요.", "Cannot open the local folder. Check that it still exists."))
        }
    }

    private func remove() {
        do {
            say(try center.remove(job.id) ? T("전송 기록을 제거했습니다.", "Transfer record removed.")
                : T("전송 상태가 변경되어 제거하지 않았습니다.", "The transfer changed state and was not removed."))
        } catch {
            say(T("전송 기록을 제거하지 못했습니다: \(error.localizedDescription)", "Could not remove the transfer record: \(error.localizedDescription)"))
        }
    }
}

/// Whether the queue of all tabs is open on the page of transfers. A new transfer or news opens it, and only then,
/// so that a queue the user has closed stays closed.
@MainActor
final class QueueFold: ObservableObject {
    static let shared = QueueFold()

    @Published var isOpen = false
    private var known: Set<TransferJob.ID>?
    private var active = Set<TransferJob.ID>()
    private var hadNews = false

    func follow(_ center: TransferCenter) {
        // A quick job can already be over by the first refresh. Ignore history on first appearance.
        let ids = Set(center.jobs.map(\.id))
        let added = known.map { !ids.isSubset(of: $0) } ?? false
        known = ids
        // Resuming a known job can also start a transfer.
        let now = Set(center.jobs.lazy.filter { $0.state == .pending || $0.state == .running }.map(\.id))
        let hasNews = center.error != nil || center.damaged != nil
        if added || !now.isSubset(of: active) || hasNews && !hadNews { isOpen = true }
        (active, hadNews) = (now, hasNews)
    }
}

/// The queue of all tabs at the foot of the page of transfers: one line that tells how much goes on, and the jobs while it is open.
struct QueueSection: View {
    @ObservedObject var fold: QueueFold
    /// The height of the jobs while the queue is open.
    let height: CGFloat
    /// Takes what is dropped on the queue.
    let browser: FileBrowser?
    /// The user has opened the queue. The page then scrolls to it. One that a transfer opens leaves the files where they are.
    let opened: () -> Void
    @State private var wasPressed = false
    @ObservedObject private var center = TransferCenter.shared
    @Environment(\.palette) private var palette

    var body: some View {
        let words = Self.summary(center.jobs)
        VStack(spacing: 0) {
            Line(role: .divider)
            HStack(spacing: 0) {
                Button {
                    wasPressed = true
                    fold.isOpen.toggle()
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: fold.isOpen ? "chevron.down" : "chevron.up").font(.system(size: 9, weight: .semibold)).foregroundStyle(palette[.textPrimary])
                        Text(verbatim: T("전송 큐", "Transfer queue")).font(.system(size: 12, weight: .semibold)).foregroundStyle(palette[.textPrimary]).fixedSize()
                        Text(verbatim: words).font(.system(size: 11)).foregroundStyle(palette[.textMuted]).lineLimit(1)
                        Spacer(minLength: 0)
                    }
                    .padding(.horizontal, 12).frame(height: 30).contentShape(Rectangle())
                }
                .buttonStyle(.plain).help(T("모든 탭의 전송을 표시합니다.", "Shows the transfers of all tabs."))
                .accessibilityLabel("\(T("전송 큐", "Transfer queue")), \(words), " + (fold.isOpen ? T("접기", "collapse") : T("펼치기", "expand")))
                .accessibilityIdentifier("transferQueue")
                // Its other place is above the transfers of the tab, which an open queue hides.
                if fold.isOpen, let browser { ResumeRestored(browser: browser).padding(.trailing, 12) }
            }
            if fold.isOpen { TransferCenterView(isCompact: true).frame(height: height) }
        }
        .fileDrop(hint: { browser?.queueHint($0) }, drop: { browser?.dropOnQueue($0) })
        .onAppear { fold.follow(center) }
        .onChange(of: center.updated) { fold.follow(center) }
        .onChange(of: fold.isOpen) {
            if fold.isOpen, wasPressed { opened() }
            wasPressed = false
        }
    }

    /// The jobs that run or wait, that can be resumed and that failed, whatever the filter shows.
    static func count(_ jobs: [TransferJob]) -> (active: Int, waiting: Int, failed: Int) {
        (jobs.filter { $0.state == .pending || $0.state == .running }.count, jobs.filter { $0.state == .paused || $0.state == .interrupted }.count,
         jobs.filter { $0.state == .failed }.count)
    }

    static func summary(_ jobs: [TransferJob]) -> String {
        let found = count(jobs)
        var parts: [String] = []
        if found.active > 0 { parts.append(T("진행 중 \(found.active.formatted())", "\(found.active.formatted()) active")) }
        if found.waiting > 0 { parts.append(T("이어받기 대기 \(found.waiting.formatted())", "\(found.waiting.formatted()) to resume")) }
        if found.failed > 0 { parts.append(T("실패 \(found.failed.formatted())", "\(found.failed.formatted()) failed")) }
        return parts.isEmpty ? T("진행 중인 전송 없음", "No active transfers") : parts.joined(separator: " · ")
    }
}

/// The files of this Mac alone, for a tab without a server. Follows the folder of the tab's shell.
struct LocalBrowserView: View {
    @ObservedObject var files: LocalFiles
    /// The folder of the shell, if it told it.
    let shellFolder: String?
    @State private var path = ""
    @State private var follows = true
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            PathField(name: T("로컬 폴더 경로", "Local folder path"), text: $path) { open(path) }
            HStack(spacing: 4) {
                IconButton("arrow.left", T("뒤로", "Back")) { go { await files.back() } }.disabled(files.history.back == nil)
                IconButton("arrow.right", T("앞으로", "Forward")) { go { await files.forward() } }.disabled(files.history.forward == nil)
                IconButton("arrow.up", T("상위 폴더", "Parent folder")) { go { await files.openParent() } }.disabled(!files.canGoUp)
                IconButton("arrow.clockwise", T("새로 고침", "Refresh")) { Task { await files.refresh() } }
                IconButton("macwindow", T("Finder에서 열기", "Open in Finder")) { files.showInFinder() }.disabled(files.path.isEmpty)
                IconButton("terminal", T("현재 셸 폴더", "Current shell folder")) {
                    follows = true
                    Task { await files.open(shellFolder ?? "") }
                }
                .disabled(shellFolder == nil)
            }
            FileTable(
                entries: files.items, selection: $files.selection, label: T("이 Mac의 로컬 파일과 폴더", "Local files and folders on this Mac"),
                isEnabled: !files.isLoading, showsKind: true,
                open: { item in
                    if item.isFolder { open(item.path) } else if !NSWorkspace.shared.open(URL(fileURLWithPath: item.path)) {
                        files.error = T("파일을 열 수 없습니다.", "Could not open the file.")
                    }
                },
                drag: { $0.map { NSURL(fileURLWithPath: $0.path) } }
            )
            .overlay {
                if files.isLoading { ProgressView().controlSize(.small) } else if files.items.isEmpty, files.error == nil {
                    Text(verbatim: T("이 폴더가 비어 있습니다.", "This folder is empty.")).foregroundStyle(palette[.textMuted]).allowsHitTesting(false)
                }
            }
            if let error = files.error { Text(verbatim: error).font(.system(size: 11)).foregroundStyle(palette[.statusRed]).fixedSize(horizontal: false, vertical: true) }
        }
        .padding(12)
        .task(id: shellFolder) {
            if follows, let shellFolder { await files.open(shellFolder) } else if files.path.isEmpty { await files.refresh() }
        }
        .onAppear { path = files.path }
        .onChange(of: files.path) { path = files.path }
    }

    /// Going somewhere else ends following the shell until its button is pressed.
    private func go(_ body: @escaping () async -> Void) {
        follows = false
        Task { await body() }
    }

    private func open(_ path: String) { go { await files.open(path) } }
}
