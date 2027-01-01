import AppKit

extension RemoteItem: FileEntry {
    var isFolder: Bool { opensAsDirectory }
    var bytes: Int64 { Int64(clamping: attributes.size) }
    var changed: Date? { attributes.modified }
    var isLink: Bool { attributes.isLink }
    /// Where a file dropped on it goes, or a terminal opened from it starts.
    var folder: String { isFolder ? path : RemotePath.parent(path) }
}

/// One transfer of this tab, as the short list below the files shows it.
@MainActor
final class TransferRow: ObservableObject, Identifiable {
    enum State { case queued, running, pausing, paused, interrupted, cancelling, completed, cancelled, failed }

    let job: TransferJob
    @Published private(set) var state = State.queued
    @Published private(set) var fraction = 0.0
    @Published private var phase: TransferPhase?
    private var error: Bilingual?
    private var result: TransferResult?
    /// The latest report, and the first one with data. A resumed transfer starts with what it already had.
    private var progress = TransferProgress(phase: .preparing)
    private var first: (bytes: Int64, date: Date)?
    private(set) var isCancelledByUser = false
    /// An edited file has to be looked at again instead.
    let allowsPause: Bool
    var task: Task<Void, Never>?

    /// - Parameter fraction: How much an earlier connection had copied.
    init(_ job: TransferJob, fraction: Double = 0) {
        self.job = job
        allowsPause = !job.needsEditReview
        self.fraction = fraction
    }

    nonisolated var id: ObjectIdentifier { ObjectIdentifier(self) }
    /// Without a task it only waits to be resumed.
    var isActive: Bool { task != nil && [.queued, .running, .pausing, .cancelling].contains(state) }
    fileprivate var canStop: Bool { task != nil && (state == .queued || state == .running) }
    var canCancel: Bool { canStop || [.paused, .interrupted, .failed].contains(state) }
    var canPause: Bool { allowsPause && canStop }
    var canResume: Bool { allowsPause && (state == .paused || state == .interrupted) }

    func start() {
        guard state == .queued else { return }
        state = .running
    }

    func report(_ progress: TransferProgress, at date: Date = .now) {
        guard state == .running else { return }
        if progress.phase == .transferring, first == nil { first = (progress.bytes, date) }
        self.progress = progress
        phase = progress.phase
        fraction = max(fraction, progress.fraction)
    }

    func complete(_ result: TransferResult) { (self.result, fraction, state) = (result, 1, .completed) }
    func stop(_ state: State, error: Bilingual? = nil) { (self.error, self.state) = (error, state) }

    func cancel(byUser: Bool = true) {
        guard canStop else { return }
        isCancelledByUser = isCancelledByUser || byUser
        state = .cancelling
        task?.cancel()
    }

    func pause() {
        guard canPause else { return }
        state = .pausing
        task?.cancel()
    }

    var wasSkipped: Bool { state == .completed && result?.files == 0 && result?.skipped ?? 0 > 0 }

    var percent: String {
        if state == .completed { return wasSkipped ? "—" : "100%" }
        let value = Int((fraction * 100).rounded())
        return T("데이터 \(value)%", "Data \(value)%")
    }

    private var stateText: String {
        switch state {
        case .queued: T("대기", "Queued")
        case .running: TransferPhase.title(phase, fraction: fraction).text
        case .pausing: T("일시 정지 중", "Pausing")
        case .paused: T("일시 정지됨", "Paused")
        case .interrupted: T("복구 필요", "Interrupted")
        case .cancelling: T("취소 중", "Cancelling")
        case .completed: TransferPhase.result(transferred: result?.files ?? 1, skipped: result?.skipped ?? 0, resumed: result?.resumed ?? 0, links: result?.links ?? 0).text
        case .cancelled: T("취소됨", "Cancelled")
        case .failed: T("실패", "Failed")
        }
    }

    var details: String { details(at: .now) }

    func details(at now: Date) -> String {
        let direction = job.direction == .upload ? T("업로드", "Upload") : T("다운로드", "Download")
        if state == .failed, let error { return "\(stateText) · \(error.text)" }
        guard state == .running, progress.phase == .transferring, let first else { return "\(direction) · \(stateText)" }
        let seconds = now.timeIntervalSince(first.date), rate = Double(progress.bytes - first.bytes) / seconds
        // Without a size or any progress there is nothing to estimate from.
        guard seconds > 0.5, rate >= 1, progress.total > progress.bytes else { return "\(direction) · \(stateText)" }
        let left = Int(min(Double(progress.total - progress.bytes) / rate, 359_999))
        let time = left >= 3600 ? String(format: "%d:%02d:%02d", left / 3600, left / 60 % 60, left % 60) : String(format: "%d:%02d", left / 60, left % 60)
        return "\(direction) · \(FileText.size(Int64(rate)))/s · ETA \(time)"
    }
}

/// Asks what comes up while the transfers of one selection run, one question after the other. The answers hold for that
/// selection only, and nothing is kept for the next one.
@MainActor
final class TransferQuestions {
    private var rest: ConflictPolicy?
    /// The servers whose other users may read private files. A yes is for the one server that the question names.
    private var exposed: Set<String> = []
    private var last: Task<Void, Never>?
    /// Asks the user about one name. Nil gives up the transfer.
    private let ask: @MainActor (_ path: String, _ isFolder: Bool, _ server: String?) async -> (policy: ConflictPolicy, appliesToRest: Bool)?

    private let askExposure: @MainActor (_ path: String, _ server: String) async -> Bool

    init(ask: (@MainActor (String, Bool, String?) async -> (policy: ConflictPolicy, appliesToRest: Bool)?)? = nil,
         askExposure: (@MainActor (String, String) async -> Bool)? = nil) {
        (self.ask, self.askExposure) = (ask ?? Self.askUser, askExposure ?? Self.askUserAboutExposure)
    }

    private func inTurn<Answer: Sendable>(_ body: @escaping @MainActor () async -> Answer) async -> Answer {
        let previous = last
        let task = Task { () -> Answer in
            await previous?.value
            return await body()
        }
        last = Task { _ = await task.value }
        return await withTaskCancellationHandler { await task.value } onCancel: { task.cancel() }
    }

    /// - Parameter server: The server, if the selection goes to several.
    func conflict(_ path: String, isFolder: Bool, on server: String? = nil) async -> ConflictPolicy? {
        await inTurn { [self] in
            if let rest { return rest }
            guard let answer = await ask(path, isFolder, server) else { return nil }
            if answer.appliesToRest { rest = answer.policy }
            return answer.policy
        }
    }

    private static func askUser(_ path: String, _ isFolder: Bool, _ server: String?) async -> (policy: ConflictPolicy, appliesToRest: Bool)? {
        let choice = Box(ConflictPolicy.skip), appliesToRest = Box(false)
        let taken = isFolder ? T("같은 이름의 폴더나 파일이 이미 있습니다.", "A folder or file with this name already exists.")
            : T("같은 이름의 파일이 이미 있습니다.", "A file with this name already exists.")
        let answer = await DialogCenter.shared.ask(T("같은 이름이 있습니다", "The name is already taken"), primary: T("계속", "Continue"),
                                                   close: T("전송 취소", "Cancel transfer")) {
            ConflictChoice(choice: choice, appliesToRest: appliesToRest, message: (server.map { $0 + "\n" } ?? "") + taken + "\n" + path, isFolder: isFolder)
        }
        return answer == .primary ? (choice.value, appliesToRest.value) : nil
    }

    /// - Parameter id: Tells the servers apart, also two with the same name.
    func exposure(_ path: String, on server: String, id: String) async -> Bool {
        await inTurn { [self] in
            if exposed.contains(id) { return true }
            guard await askExposure(path, server) else { return false }
            exposed.insert(id)
            return true
        }
    }

    private static func askUserAboutExposure(_ path: String, _ server: String) async -> Bool {
        await DialogCenter.shared.ask(T("비공개 파일 업로드 확인", "Confirm uploading a private file"),
                "\(server)\n\(path)\n\n" + T("이 파일은 이 Mac에서 비공개지만, 서버에서 같은 권한을 적용하거나 확인할 수 없습니다. 서버의 다른 사용자가 내용을 읽을 수 있습니다. 아직 내용을 보내지 않았습니다.\n\n계속하면 이 전송에서 이 서버로 보내는 다른 비공개 파일도 서버의 기본 권한으로 업로드합니다. 다른 서버는 따로 확인합니다.",
                                                  "This file is private on this Mac, but the server does not take or tell the same permissions. Other users of the server may be able to read it. Nothing of it has been sent yet.\n\nIf you continue, the other private files that this transfer sends to this server are uploaded with the server's own permissions too. Other servers are asked about separately."),
                primary: T("계속 업로드", "Upload anyway")) == .primary
    }

    func restart(_ reason: Bilingual) async -> Bool {
        await inTurn {
            await DialogCenter.shared.ask(T("이어받을 수 없습니다", "Cannot resume"), reason.text, primary: T("처음부터 다시 전송", "Transfer from the beginning")) == .primary
        }
    }

    /// - Parameter resolvesConflicts: Not for an edited file, whose place on the server has been looked at already.
    /// - Parameter id: What tells this server from the others, if its name may not.
    nonisolated func decisions(for server: String, id: String? = nil, isOneOfSeveral: Bool = false, resolvesConflicts: Bool = true) -> TransferDecisions {
        var decisions = TransferDecisions(exposure: { path in await self.exposure(path, on: server, id: id ?? server) }, restart: { reason in await self.restart(reason) })
        if resolvesConflicts { decisions.conflict = { path, isFolder in await self.conflict(path, isFolder: isFolder, on: isOneOfSeveral ? server : nil) } }
        return decisions
    }
}

/// Passes progress on, but not more often than the screen and the disk need it.
final class Meter: @unchecked Sendable {
    private let lock = NSLock()
    private var phase: TransferPhase?
    private var shown = Date.distantPast, saved = Date.distantPast
    private var last = TransferProgress(phase: .preparing)
    var progress: TransferProgress { lock.withLock { last } }

    func accept(_ progress: TransferProgress) -> (shows: Bool, saves: Bool) {
        lock.withLock {
            let isNew = progress.phase != phase, now = Date()
            last = TransferProgress(phase: progress.phase, bytes: max(last.bytes, progress.bytes), total: max(last.total, progress.total))
            phase = progress.phase
            let shows = isNew || now.timeIntervalSince(shown) > 0.1, saves = isNew || now.timeIntervalSince(saved) > 1
            if shows { shown = now }
            if saves { saved = now }
            return (shows, saves)
        }
    }
}

/// The files of one SSH tab: this Mac on one side, the server on the other, and the transfers between them.
@MainActor
final class FileBrowser: ObservableObject, TransferWorker {
    let ssh: SSHSession
    let local = LocalFiles()
    let localTree: FolderTree
    private(set) var remoteTree = FolderTree(root: "/") { _ in [] }
    let queue = TransferQueue.shared
    private let title: () -> String

    @Published private(set) var path = "/"
    @Published private(set) var items: [RemoteItem] = []
    /// False until the first folder has been read.
    @Published private(set) var isReady = false
    @Published private(set) var isLoading = false
    @Published var sort = FileSort.name { didSet { order() } }
    @Published var isDescending = false { didSet { order() } }
    @Published var selection: Set<String> = []

    /// Refreshing after an upload must keep the title, detail and language choices together.
    private struct Message {
        let title: Bilingual
        var detail: Bilingual?
        var isNotice = false
    }
    @Published private var message: Message?
    var status: String? {
        get { message?.title.text }
        set { message = newValue.map { Message(title: Bilingual($0)) } }
    }
    var statusDetail: String { message?.detail?.text ?? "" }
    var isNotice: Bool { message?.isNotice == true }

    @Published private(set) var rows: [TransferRow] = []
    @Published private(set) var canResumeRestored = false
    @Published var edits: [RemoteEdit] = []
    @Published var selectedEdit: UUID?
    @Published var showsEdits = false
    private(set) var history = FileHistory()

    /// Browsing, on its own SFTP channel.
    private(set) var sftp: SFTPSession?
    /// Changes with every connection, so that what belongs to an old one does nothing.
    private(set) var version = 0
    private var navigation = 0
    private var searching: Task<[TransferEngine.Entry], Error>?
    private var live: Set<String> = []
    private var isClosed = false
    var editTimer: Task<Void, Never>?
    /// While the user is asked whether to close, no saved file may go to the server by itself.
    var suspendsEdits = false

    init(_ ssh: SSHSession, title: @escaping () -> String) {
        (self.ssh, self.title) = (ssh, title)
        path = ssh.request.initialPath
        localTree = FolderTree(root: "/") { path in
            try await LocalFiles.waiting { Result {
                try FileManager.default.contentsOfDirectory(at: URL(fileURLWithPath: path), includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey])
                    .filter {
                        let values = try? $0.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey])
                        return values?.isDirectory == true && values?.isSymbolicLink != true
                    }
                    .map(\.lastPathComponent)
            } }.get()
        }
    }

    var login: SSHLogin { ssh.request.target.login }
    var server: String { "\(login.user)@\(login.endpoint.host)" }
    /// The account with its host key. Nil before there is a connection.
    var identity: String? { ssh.agreement.map { TransferQueue.identity(login, fingerprint: $0.hostKeyFingerprint) } }

    // MARK: Life

    func open(on connection: SSHConnection) async throws {
        let opened = try await SFTPSession.open(on: connection)
        guard !isClosed, ssh.isConnected else { return opened.close() }
        version += 1
        sftp = opened
        remoteTree = FolderTree(root: "/") { [weak self] path in
            guard let sftp = await self?.sftp else { throw ConnectionFailure.lost }
            return try await sftp.perform { try $0.list(path).filter { $0.attributes.isDirectory && !$0.attributes.isLink }.map(\.name) }
        }
        if let identity { TransferCenter.shared.register(self, for: [identity]) }
        await open(path)
        restore()
        // macOS may ask the user to allow the folder. The connection does not wait for that.
        Task { [weak self] in
            guard let self, !isClosed, local.path.isEmpty, !local.isLoading else { return }
            await local.refresh()
        }
    }

    func disconnected() {
        version += 1
        navigation += 1
        for row in rows { row.cancel(byUser: false) }
        TransferCenter.shared.remove(self)
        sftp?.close()
        sftp = nil
        (isReady, isLoading, items, selection) = (false, false, [], [])
    }

    func close() {
        guard !isClosed else { return }
        isClosed = true
        editTimer?.cancel()
        disconnected()
    }

    var hasActiveTransfers: Bool { rows.contains(where: \.isActive) }

    private func report(_ action: Bilingual, _ error: Error) {
        guard !(error is CancellationError), (error as? ConnectionFailure)?.isCancelled != true else { return }
        let reason = Bilingual(transferError: error)
        message = Message(title: Bilingual("\(action.korean): \(reason.korean)", "\(action.english): \(reason.english)"))
    }

    /// A filter of the queue can hide the transfer, so this names it. The reason is on its row and in the tooltip.
    private func fail(_ job: TransferJob, _ error: Error, reason: Bilingual) {
        guard !(error is CancellationError), (error as? ConnectionFailure)?.isCancelled != true else { return }
        let text = job.direction == .download
            ? Bilingual("받기 실패 · \(job.name)", "Download failed · \(job.name)")
            : Bilingual("올리기 실패 · \(job.name)", "Upload failed · \(job.name)")
        message = Message(title: text, detail: reason)
    }

    private func problem(_ text: Bilingual) { message = Message(title: text) }
    private func notice(_ text: Bilingual) { message = Message(title: text, isNotice: true) }

    // MARK: Folders of the server

    func open(_ target: String, step: Int = 0) async {
        guard var sftp else { return }
        navigation += 1
        let mine = navigation
        let folder = RemotePath.normalized(target, in: path)
        isLoading = true
        status = nil
        searching?.cancel()
        do {
            // An answer that never came ends this channel, but not the connection.
            if !sftp.isOpen, let connection = ssh.connection {
                let opened = try await SFTPSession.open(on: connection)
                guard mine == navigation else { return opened.close() }
                (sftp, self.sftp) = (opened, opened)
            }
            let found = try await sftp.perform { try $0.list(folder) }
            guard mine == navigation else { return }
            if folder != path { selection = [] }
            (path, items, isReady) = (folder, found, true)
            history.record(folder, step: step)
            order()
        } catch {
            guard mine == navigation else { return }
            report(Bilingual("폴더를 열 수 없습니다", "Could not open folder"), error)
        }
        isLoading = false
    }

    func refresh() async { await open(path) }
    func back() async { if let path = history.back { await open(path, step: -1) } }
    func forward() async { if let path = history.forward { await open(path, step: 1) } }

    private func order() {
        items = items.ordered(by: sort, descending: isDescending)
        selection.formIntersection(items.map(\.path))
    }

    /// Runs a change on the server and then shows the folder again.
    private func change(_ failure: Bilingual, _ body: @escaping @Sendable (SFTPSession) throws -> Void) async {
        guard let sftp else { return }
        let mine = version
        do {
            try await sftp.perform(body)
            if mine == version { await refresh() }
        } catch { if mine == version { report(failure, error) } }
    }

    // MARK: Uploads and downloads

    /// How to treat a name that is taken. "Ask" does so when a transfer really meets one.
    private var policy: ConflictPolicy { ConflictPolicy(rawValue: SettingsStore.shared.current.sftpConflictPolicy) ?? .ask }

    func upload(_ paths: [String], to folder: String? = nil) async {
        guard let sftp, isReady, !paths.isEmpty else { return }
        let mine = version, folder = folder ?? path
        status = nil
        let names: [String]
        do { names = try await sftp.perform { try $0.list(folder).map(\.name) } } catch {
            if mine == version { report(Bilingual("대상 폴더를 열 수 없습니다", "Could not open target folder"), error) }
            return
        }
        var jobs: [TransferJob] = []
        var seen: Set<String> = []
        for path in paths where seen.insert(path).inserted {
            guard mine == version else { return }
            let name = RemoteNames.name((path as NSString).lastPathComponent, among: names)
            guard let item = try? LocalItem(URL(fileURLWithPath: path)), FileManager.default.fileExists(atPath: path) else {
                problem(Bilingual("'\(name)'을(를) 찾을 수 없습니다.", "'\(name)' no longer exists."))
                continue
            }
            if item.isLink, !item.isFolder {
                problem(Bilingual("'\(name)'은(는) 심볼릭 링크이므로 업로드하지 않습니다.", "'\(name)' is a symbolic link and was not uploaded."))
                continue
            }
            if item.isLink {
                problem(Bilingual("'\(name)'은(는) 연결된 폴더이므로 직접 업로드하지 않습니다.", "'\(name)' is a linked folder and was not uploaded directly."))
                continue
            }
            let destination = RemotePath.join(folder, name)
            jobs.append(job(.upload, path, destination, item.isFolder ? 0 : item.bytes, policy))
        }
        await enqueue(jobs, mine)
    }

    func download(_ chosen: [RemoteItem], to folder: String? = nil) async {
        let folder = folder ?? local.path
        guard sftp != nil, !chosen.isEmpty, !folder.isEmpty else { return }
        let mine = version
        status = nil
        var jobs: [TransferJob] = []
        for item in chosen {
            guard TransferEngine.isSafe(item.name) else {
                problem(Bilingual("'\(item.name)'은(는) Mac 파일명으로 안전하게 저장할 수 없습니다.", "'\(item.name)' cannot be stored safely as a Mac filename."))
                continue
            }
            let destination = (folder as NSString).appendingPathComponent(item.name)
            jobs.append(job(.download, item.path, destination, item.attributes.isDirectory ? 0 : item.bytes, policy))
        }
        await enqueue(jobs, mine)
    }

    /// Asks for the place first.
    func downloadAs(_ item: RemoteItem) async {
        guard sftp != nil else { return }
        let mine = version
        let destination: String
        if item.isFolder {
            let panel = NSOpenPanel()
            (panel.canChooseDirectories, panel.canChooseFiles, panel.canCreateDirectories) = (true, false, true)
            guard await panel.begin() == .OK, let url = panel.url else { return }
            destination = url.appendingPathComponent(item.name).path
        } else {
            let panel = NSSavePanel()
            panel.nameFieldStringValue = item.name
            panel.canCreateDirectories = true
            guard await panel.begin() == .OK, let url = panel.url else { return }
            destination = url.path
        }
        // The panel for a file has asked whether to replace it.
        guard mine == version else { return }
        await enqueue([job(.download, item.path, destination, item.attributes.isDirectory ? 0 : item.bytes, item.isFolder ? policy : .overwrite)], mine)
    }

    func job(_ direction: TransferDirection, _ source: String, _ destination: String, _ size: Int64, _ policy: ConflictPolicy) -> TransferJob {
        TransferJob(direction: direction, source: source, destination: destination, options: TransferOptions(SettingsStore.shared.current, policy: policy), targets: [
            .init(id: identity ?? "", name: "\(title()) · \(ssh.request.identity)", source: source, destination: destination, total: size),
        ])
    }

    private func enqueue(_ jobs: [TransferJob], _ mine: Int) async {
        guard !jobs.isEmpty, mine == version else { return }
        do { try queue.add(jobs) } catch {
            return report(Bilingual("선택한 전송을 큐에 저장하지 못했습니다", "Could not queue this selection"), error)
        }
        let questions = TransferQuestions()
        let started = jobs.compactMap { start($0, questions, pendingOnly: true) }
        // What was left out of the selection stays on show.
        if status == nil || isNotice { notice(Bilingual("\(jobs.count.formatted())개 전송을 큐에 저장했습니다.", "Queued \(jobs.count.formatted()) transfers.")) }
        for row in started { await row.task?.value }
        guard mine == version else { return }
        // A folder that the user opens meanwhile, or a search, goes on.
        if jobs[0].direction == .upload {
            guard !isLoading else { return }
            // Reading the folder again must not take the reason of a failure away.
            let problem = isNotice ? nil : message
            await refresh()
            if let problem, message == nil { message = problem }
        } else if !local.path.isEmpty { await local.refresh() }
    }

    @discardableResult
    private func start(_ job: TransferJob, _ questions: TransferQuestions, pendingOnly: Bool = false) -> TransferRow? {
        guard let target = job.targets.first, queue.claim(job.id, target.id, pendingOnly: pendingOnly) else { return nil }
        rows.removeAll { $0.job.id == job.id }
        let row = TransferRow(job)
        rows.append(row)
        live.insert(job.id)
        row.task = Task {
            _ = try? await work(row, questions, continues: !pendingOnly)
            queue.release(job.id, target.id)
            live.remove(job.id)
            restore()
        }
        return row
    }

    /// Copies what the job says and keeps its row and the queue up to date.
    /// - Parameter continues: The user goes on with what an earlier run has left.
    private func work(_ row: TransferRow, _ questions: TransferQuestions, continues: Bool = false, before: () async throws -> Void = {}) async throws -> TransferResult {
        let job = row.job, target = job.targets[0].id, left = job.targets[0]
        let meter = Meter(), queue = queue
        let finished = job.options.policy == .rename || job.options.policy == .ask ? FinishedFiles(left.finished ?? []) : nil
        do {
            let pass = try await TransferGate.shared.enter(job)
            defer { TransferGate.shared.leave(pass) }
            guard let connection = ssh.connection, sftp != nil, let identity else { throw CancellationError() }
            try await before()
            try Task.checkCancellation()
            row.start()
            queue.update(job.id, target, .running)
            var engine = TransferEngine(connection: connection, scope: identity, finished: finished)
            engine.decisions = questions.decisions(for: server, id: identity, resolvesConflicts: !job.needsEditReview)
            (engine.continues, engine.folder) = (continues, left.folder)
            engine.expectsPartial = continues && left.bytes > 0 && left.state != .completed
            engine.onFolder = { queue.place(job.id, target, in: $0) }
            let report: TransferEngine.Report = { progress in
                let (shows, saves) = meter.accept(progress)
                if shows { Task { @MainActor in row.report(progress) } }
                if saves { queue.update(job.id, target, .running, bytes: progress.bytes, total: progress.total, phase: progress.phase) }
            }
            let result = job.direction == .upload
                ? try await engine.upload(job.source, to: job.destination, options: job.options, report: report)
                : try await engine.download(job.source, to: job.destination, options: job.options, report: report)
            row.complete(result)
            queue.update(job.id, target, .completed, bytes: meter.progress.total, total: meter.progress.total, result: result)
            return result
        } catch {
            if row.state == .pausing {
                row.stop(.paused)
                queue.update(job.id, target, .paused, finished: finished?.files)
            } else if row.isCancelledByUser || (error as? TransferError)?.kind == .declined {
                row.stop(.cancelled)
                queue.update(job.id, target, .cancelled)
            } else if Task.isCancelled || sftp == nil || ssh.connection?.isOpen != true {
                // Not the fault of the file: it can go on over the next connection.
                row.stop(.interrupted)
                queue.update(job.id, target, .interrupted, finished: finished?.files)
            } else {
                let reason = Bilingual(transferError: error)
                row.stop(.failed, error: reason)
                queue.update(job.id, target, .failed, error: reason, finished: finished?.files)
                fail(job, error, reason: reason)
            }
            throw error
        }
    }

    /// Copies an edited file. It is never continued by itself: the server's file may have changed.
    func runEdit(_ job: TransferJob, onRow: (TransferRow) -> Void, before: @escaping () async throws -> Void) async throws -> TransferResult {
        try queue.add([job])
        guard queue.claim(job.id, job.targets[0].id) else { throw ConnectionFailure.cancelled }
        let row = TransferRow(job)
        rows.append(row)
        live.insert(job.id)
        onRow(row)
        let task = Task { try await work(row, TransferQuestions(), before: before) }
        row.task = Task { await withTaskCancellationHandler { _ = await task.result } onCancel: { task.cancel() } }
        defer {
            queue.release(job.id, job.targets[0].id)
            live.remove(job.id)
        }
        let result = try await withTaskCancellationHandler { try await task.value } onCancel: { task.cancel() }
        guard result.files == 1, result.skipped == 0 else {
            throw TransferError(.other, "편집한 파일을 전송하지 못했습니다.", "The edited file was not transferred.")
        }
        return result
    }

    // MARK: Transfers from before

    private func unfinished() -> [TransferJob] {
        guard let identity else { return [] }
        // What another tab of the same account is copying belongs to that tab.
        do { return try queue.unfinished().filter { $0.mode == .single && $0.targets.first?.id == identity && (live.contains($0.id) || !queue.isClaimed($0.id, identity)) } } catch {
            report(Bilingual("전송 큐를 복원할 수 없습니다", "Could not restore the transfer queue"), error)
            return []
        }
    }

    /// Shows what an earlier connection to this server left unfinished.
    private func restore() {
        guard sftp != nil else { return canResumeRestored = false }
        let jobs = unfinished()
        for job in jobs where !rows.contains(where: { $0.job.id == job.id }) {
            let row = TransferRow(job, fraction: job.percent / 100), target = job.targets[0]
            switch target.state {
            case .paused: row.stop(.paused)
            case .failed: row.stop(.failed, error: target.failure)
            default: row.stop(.interrupted)
            }
            if job.needsEditReview {
                row.stop(.failed, error: Bilingual("편집본과 현재 원격 파일을 확인하고 다시 반영하세요. 보관 폴더에서 편집본을 복구할 수 있습니다.",
                                                   "Review the working copy and current remote file before uploading again. Copies are available in the recovery folder."))
            }
            rows.append(row)
        }
        let known = Set(jobs.map(\.id))
        rows.removeAll { [.queued, .interrupted].contains($0.state) && !live.contains($0.job.id) && !known.contains($0.job.id) }
        canResumeRestored = jobs.contains { !$0.needsEditReview && !live.contains($0.id) }
        if let damaged = queue.damaged, damaged != toldOf {
            toldOf = damaged
            status = TransferCenterView.describe(damaged)
        }
    }

    /// The damaged queue that this tab has told about.
    private var toldOf: URL?

    func resumeRestored() {
        var isBusy = false
        let questions = TransferQuestions()
        for job in unfinished() where !job.needsEditReview && !live.contains(job.id) {
            if start(job, questions) == nil { isBusy = true }
        }
        if isBusy { problem(Bilingual("일부 전송은 이미 실행 중이거나 완료되었습니다.", "Some transfers are already running or finished.")) }
        canResumeRestored = false
    }

    /// What nobody copies now is only on disk, so it is cancelled there.
    func cancel(_ row: TransferRow) {
        guard row.canCancel else { return }
        guard !row.canStop else { return row.cancel() }
        // Its record may have been removed in the list of all transfers.
        guard (try? queue.job(row.job.id)) != nil else { return rows.removeAll { $0 === row } }
        guard queue.cancelUnclaimed(row.job.id, row.job.targets[0].id) else {
            return problem(Bilingual("이 전송은 이미 실행 중이거나 완료되었습니다.", "This transfer is already running or finished."))
        }
        row.stop(.cancelled)
        restore()
    }

    func resume(_ row: TransferRow) {
        guard row.canResume, sftp != nil, let job = try? queue.job(row.job.id) else {
            return problem(Bilingual("재개할 전송 정보를 찾을 수 없습니다.", "The paused transfer could not be found."))
        }
        if start(job, TransferQuestions()) == nil {
            problem(Bilingual("이 전송은 이미 실행 중이거나 완료되었습니다.", "This transfer is already running or finished."))
        }
    }

    // MARK: From the transfer list

    func can(_ action: TransferCenter.Action, _ job: TransferJob, _ target: TransferJob.Target) -> Bool {
        guard sftp != nil, ssh.isConnected, job.mode == .single else { return false }
        let row = rows.first { $0.job.id == job.id }
        // Only the tab that has the transfer can stop it. One that nobody has is free for all.
        let isFree = !live.contains(job.id) && !queue.isClaimed(job.id, target.id)
        return switch action {
        case .pause: live.contains(job.id) && row?.canPause == true
        case .cancel: live.contains(job.id) ? row?.canCancel == true : isFree
        case .resume, .retry: isFree
        }
    }

    func run(_ action: TransferCenter.Action, _ job: TransferJob, _ target: TransferJob.Target) async -> String? {
        guard can(action, job, target) else {
            return T("전송 상태가 변경되어 이 작업을 실행하지 않았습니다.", "The transfer changed state, so the action was not executed.")
        }
        let row = rows.first { $0.job.id == job.id }
        switch action {
        case .pause: row?.pause()
        case .cancel where live.contains(job.id): row?.cancel()
        case .cancel:
            guard queue.cancelUnclaimed(job.id, target.id) else {
                return T("전송 상태가 변경되어 이 작업을 실행하지 않았습니다.", "The transfer changed state, so the action was not executed.")
            }
            rows.removeAll { $0.job.id == job.id }
            restore()
        case .resume, .retry:
            if start(job, TransferQuestions()) == nil { return T("이 전송은 다른 실행자가 처리 중입니다.", "Another worker is already handling this transfer.") }
        }
        return nil
    }

    // MARK: Changes on the server

    private func askName(_ title: String, _ initial: String, _ button: String) async -> String? {
        let name = Box(initial)
        let answer = await DialogCenter.shared.ask(title, primary: button, standard: .primary, isPrimaryEnabled: { Self.isGoodName(name.value) }) {
            BoxField(box: name, label: title)
        }
        return answer == .primary ? name.value.trimmed : nil
    }

    static func isGoodName(_ name: String) -> Bool { RemotePath.isValid(name: name.trimmed) && !name.contains("\\") }

    static func isGoodPath(_ path: String) -> Bool {
        let path = path.trimmed
        return path.hasPrefix("/") && path.count <= 4_096 && !path.hasControlCharacters && RemotePath.normalized(path) != "/"
    }

    func makeFolder(in folder: String? = nil) async {
        guard isReady else { return }
        let mine = version, folder = folder ?? path
        guard let name = await askName(T("새 폴더", "New folder"), "", T("만들기", "Create")), mine == version else { return }
        await change(Bilingual("폴더 만들기 실패", "Could not create folder")) { try $0.makeDirectory(RemotePath.join(folder, name)) }
    }

    func rename(_ item: RemoteItem) async {
        let mine = version
        guard let name = await askName(T("이름 바꾸기", "Rename"), item.name, T("변경", "Rename")), name != item.name, mine == version else { return }
        await change(Bilingual("이름 변경 실패", "Rename failed")) { try $0.rename(item.path, to: RemotePath.join(RemotePath.parent(item.path), name)) }
    }

    func move(_ item: RemoteItem) async {
        let mine = version, target = Box(item.path)
        let answer = await DialogCenter.shared.ask(T("다른 원격 폴더로 이동", "Move to another remote folder"), primary: T("이동", "Move"), standard: .primary,
                                                   isPrimaryEnabled: { Self.isGoodPath(target.value) }) {
            BoxField(box: target, label: T("이동할 전체 원격 경로", "Full remote destination path"), placeholder: "/var/archive/name", isMonospaced: true)
            Note(T("대상 상위 폴더가 서버에 이미 있어야 하며 기존 항목을 덮어쓰지 않습니다.",
                   "The destination parent must already exist; existing entries are never overwritten."), size: 10.5)
        }
        let destination = RemotePath.normalized(target.value)
        guard answer == .primary, destination != item.path, mine == version else { return }
        await change(Bilingual("원격 이동 실패", "Remote move failed")) { try $0.rename(item.path, to: destination) }
    }

    func changePermissions(_ item: RemoteItem) async {
        let mine = version
        let mode = Box(Self.currentMode(item)), isRecursive = Box(false)
        let answer = await DialogCenter.shared.ask(T("원격 권한 변경", "Change remote permissions"), primary: T("적용", "Apply"), standard: .primary,
                                                   isPrimaryEnabled: { Self.mode(mode.value) != nil }) {
            DialogText(T("\(item.path)의 권한을 변경합니다. 서버 권한 정책에 따라 실패할 수 있습니다.",
                         "Change permissions for \(item.path). Server permissions can reject this operation."))
            BoxField(box: mode, label: T("Unix 권한 (8진수)", "Unix permissions (octal)"), placeholder: "0755", isMonospaced: true)
            if item.isFolder {
                BoxCheck(box: isRecursive, label: T("하위 항목에도 적용 (심볼릭 링크 제외)", "Apply to descendants (symbolic links excluded)"))
            }
        }
        guard answer == .primary, let bits = Self.mode(mode.value), mine == version else { return }
        let all = isRecursive.value
        await change(Bilingual("권한 변경 실패", "Permission change failed")) { sftp in
            let below = all && item.attributes.isDirectory ? try TransferEngine.tree(item.path, sftp) : []
            try sftp.setPermissions(bits, of: item.path)
            for entry in below where !entry.item.attributes.isLink {
                try sftp.checkCancelled()
                try sftp.setPermissions(bits, of: entry.item.path)
            }
        }
    }

    /// The mode the item has, so that accepting it changes nothing. A link has a mode of its own that says nothing
    /// about its target, and some servers send none: then it is the usual one, as on Windows.
    static func currentMode(_ item: RemoteItem) -> String {
        guard !item.isLink, let mode = item.attributes.mode else { return item.isFolder ? "0755" : "0644" }
        return String(format: "%04o", mode)
    }

    static func mode(_ text: String) -> UInt32? {
        let text = text.trimmed
        return (3...4).contains(text.count) && text.allSatisfy { ("0"..."7").contains($0) } ? UInt32(text, radix: 8) : nil
    }

    func delete(_ item: RemoteItem) async {
        guard let sftp else { return }
        let mine = version
        guard item.attributes.isDirectory else {
            let answer = await DialogCenter.shared.ask(T("원격 파일 삭제", "Delete remote file"),
                                                       T("파일 '\(item.name)'을(를) 삭제할까요? 이 작업은 되돌릴 수 없습니다.", "Delete '\(item.name)'? This cannot be undone."),
                                                       primary: T("삭제", "Delete"))
            guard answer == .primary, mine == version else { return }
            return await change(Bilingual("삭제 실패", "Delete failed")) { try $0.removeFile(item.path) }
        }
        let tree: [TransferEngine.Entry]
        do { tree = try await sftp.perform { try TransferEngine.tree(item.path, $0) } } catch {
            if mine == version { report(Bilingual("삭제 실패", "Delete failed"), error) }
            return
        }
        guard mine == version else { return }
        let files = tree.filter { !$0.item.attributes.isDirectory }
        let size = FileText.size(files.reduce(0) { $0 + $1.item.bytes })
        let folders = (tree.count - files.count + 1).formatted()
        let understood = Box(false)
        let answer = await DialogCenter.shared.ask(T("원격 폴더 영구 삭제", "Permanently delete remote folder"), primary: T("영구 삭제", "Delete permanently"),
                                                   isPrimaryEnabled: { understood.value }) {
            DialogText(T("'\(item.path)'에서 파일 \(files.count.formatted())개, 폴더 \(folders)개를 삭제합니다. 총 \(size)입니다.",
                         "Delete \(files.count.formatted()) file(s) and \(folders) folder(s) from '\(item.path)' (\(size) total).")).fontWeight(.semibold)
            Note(T("미리보기 (최대 20개)", "Preview (up to 20 paths)"))
            PathPreview(paths: tree.isEmpty ? T("(비어 있음)", "(empty)") : tree.prefix(20).map { "• \($0.path)" }.joined(separator: "\n"))
            BoxCheck(box: understood, label: T("이 폴더와 모든 하위 항목을 영구 삭제함을 이해했습니다.",
                                              "I understand this permanently deletes the folder and all descendants."))
        }
        guard answer == .primary, mine == version else { return }
        do {
            guard try await sftp.perform({ try TransferEngine.delete(item.path, approved: tree, $0) }) else {
                guard mine == version else { return }
                await DialogCenter.shared.tell(T("삭제하지 않았습니다", "Nothing was deleted"),
                    T("확인하는 동안 폴더 내용이 바뀌었습니다. 새 목록을 확인하세요.", "The folder changed while you reviewed it. Review the new list."))
                return await delete(item)
            }
            if mine == version { await refresh() }
        } catch {
            guard mine == version else { return }
            await refresh()
            report(Bilingual("삭제 실패", "Delete failed"), error)
        }
    }

    // MARK: Search and comparison

    func search() async {
        guard let sftp, isReady else { return }
        let mine = version, folder = path, query = Box("")
        func isGood(_ text: String) -> Bool { (1...128).contains(text.trimmed.count) && !text.trimmed.hasControlCharacters }
        let answer = await DialogCenter.shared.ask(T("원격 파일명 검색", "Search remote filenames"), primary: T("검색", "Search"), standard: .primary,
                                                   isPrimaryEnabled: { isGood(query.value) }) {
            BoxField(box: query, label: T("파일 또는 폴더 이름", "File or folder name"), placeholder: T("예: nginx, .log, config", "For example: nginx, .log, config"))
        }
        guard answer == .primary, isGood(query.value), mine == version else { return }
        let text = query.value.trimmed
        navigation += 1
        let turn = navigation
        isLoading = true
        notice(Bilingual("'\(text)' 파일명을 검색하는 중…", "Searching filenames for '\(text)'…"))
        let found: [TransferEngine.Entry]
        let task = Task {
            try await sftp.perform { Array(try TransferEngine.tree(folder, $0, skipsDenied: true).filter { $0.item.name.localizedCaseInsensitiveContains(text) }.prefix(500)) }
        }
        searching = task
        do { found = try await task.value } catch {
            guard turn == navigation else { return }
            isLoading = false
            return report(Bilingual("원격 검색 실패", "Remote search failed"), error)
        }
        guard turn == navigation else { return }
        isLoading = false
        guard !found.isEmpty else {
            return notice(Bilingual("'\(text)'과(와) 일치하는 파일명이 없습니다.", "No filenames match '\(text)'."))
        }
        status = nil
        let choice = Box<String?>(nil)
        let opened = await DialogCenter.shared.ask(T("검색 결과", "Search results"), primary: T("위치 열기", "Open location"), close: T("닫기", "Close"), standard: .primary,
                                                   width: 520, isPrimaryEnabled: { choice.value != nil }) {
            Note(T("\(folder) 아래에서 \(found.count.formatted())개를 찾았습니다. 열 항목을 선택하세요.",
                   "Found \(found.count.formatted()) item(s) below \(folder). Select one to open."), size: 12)
            ChoiceList(rows: found.map { ($0.item.path, "[\($0.item.isFolder ? T("폴더", "DIR") : T("파일", "FILE"))]  \($0.path)") }, choice: choice, height: 380) {
                DialogCenter.shared.reply(.primary)
            }
            if found.count == 500 {
                Note(T("처음 500개 결과만 표시합니다. 검색어를 더 구체적으로 입력하세요.",
                       "Only the first 500 results are shown. Use a more specific query."), .statusAmber, size: 10.5)
            }
        }
        guard opened == .primary, mine == version, let item = found.first(where: { $0.item.path == choice.value })?.item else { return }
        await open(item.folder)
    }

    func compare() async {
        guard isReady, !local.path.isEmpty, !isLoading, !local.isLoading else { return }
        let (here, there) = (local.path, path)
        let rows = FolderComparison.compare(local.items, items)
        let choice = Box<String?>(nil)
        let answer = await DialogCenter.shared.ask(T("현재 폴더 비교", "Compare current folders"), primary: T("패널에서 선택", "Select in panes"), close: T("닫기", "Close"),
                                                   width: 520, isPrimaryEnabled: { choice.value != nil }) {
            ComparisonList(paths: here + "\n" + there, rows: rows, choice: choice)
        }
        guard answer == .primary, path == there, local.path == here, let name = choice.value else { return }
        local.selection = Set(local.items.filter { $0.name == name }.map(\.path))
        selection = Set(items.filter { $0.name == name }.map(\.path))
    }
}

struct FolderComparison: Identifiable, Equatable {
    enum Match {
        case onlyLocal, onlyRemote, different, same, folder, unverified
        @MainActor var title: String {
            switch self {
            case .onlyLocal: T("로컬에만 있음", "Only local")
            case .onlyRemote: T("원격에만 있음", "Only remote")
            case .different: T("다름", "Different")
            case .same: T("크기·시각 일치", "Same size and time")
            case .folder: T("양쪽 폴더", "Folder on both sides")
            case .unverified: T("미확인", "Unverified")
            }
        }
    }

    let name: String
    let match: Match
    var id: String { name }
    var isDifferent: Bool { match != .same && match != .folder }

    static func compare(_ local: [LocalItem], _ remote: [RemoteItem]) -> [FolderComparison] {
        var rest = Dictionary(remote.map { ($0.name, $0) }) { first, _ in first }
        let rows = local.map { item in FolderComparison(name: item.name, match: rest.removeValue(forKey: item.name).map { match(item, $0) } ?? .onlyLocal) }
        return (rows + rest.keys.map { FolderComparison(name: $0, match: .onlyRemote) }).sorted { $0.name < $1.name }
    }

    private static func match(_ local: LocalItem, _ remote: RemoteItem) -> Match {
        if local.isLink || remote.isLink || !(remote.attributes.isFile || remote.attributes.isDirectory) { return .unverified }
        if local.isFolder != remote.isFolder { return .different }
        if local.isFolder { return .folder }
        if local.bytes != remote.bytes { return .different }
        guard let a = local.changed, let b = remote.changed else { return .unverified }
        return a.timeIntervalSince1970.rounded(.down) == b.timeIntervalSince1970.rounded(.down) ? .same : .different
    }
}

/// Favorite folders of this Mac and of each server.
@MainActor
final class FolderFavorites: ObservableObject {
    static let shared = FolderFavorites(AppFolder.file("remote-path-favorites.json"))

    private struct Document: Codable {
        var schemaVersion = 1
        var hosts: [String: [String]] = [:]
        var localFolders: [String] = []
    }

    private let file: URL
    init(_ file: URL) { self.file = file }

    /// - Parameter host: The server, or nil for this Mac.
    func paths(_ host: String?) throws -> [String] {
        let document = try read()
        return host.map { document.hosts[$0] ?? [] } ?? document.localFolders
    }

    func set(_ path: String, _ isFavorite: Bool, for host: String?) throws {
        guard path.hasPrefix("/"), path.count <= 4_096, !path.hasControlCharacters else { throw InvalidValue("Invalid favorite folder.") }
        var document = try read()
        var paths = Set(host.map { document.hosts[$0] ?? [] } ?? document.localFolders)
        if isFavorite { paths.insert(path) } else { paths.remove(path) }
        guard paths.count <= 100 else {
            throw InvalidValue(T("즐겨찾는 폴더는 100개까지 저장할 수 있습니다.", "Up to 100 favorite folders can be saved."))
        }
        if let host { document.hosts[host] = paths.isEmpty ? nil : paths.sorted() } else { document.localFolders = paths.sorted() }
        guard document.hosts.count <= 2_000 else { throw InvalidValue("The favorite host limit has been reached.") }
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try AppFolder.write(encoder.encode(document), to: file)
        objectWillChange.send()
    }

    private func read() throws -> Document {
        guard FileManager.default.fileExists(atPath: file.path) else { return Document() }
        let document = try JSONDecoder().decode(Document.self, from: Data(contentsOf: file))
        guard document.schemaVersion == 1 else { throw InvalidValue("The favorites file has an unsupported format.") }
        return document
    }
}
