import CryptoKit
import Foundation

/// A transfer as it is kept on disk, so that it can go on after a restart.
struct TransferJob: Codable, Identifiable, Equatable, Sendable {
    enum Mode: String, Codable, Sendable { case single = "Single", fanOut = "FanOut", fanIn = "FanIn" }
    enum State: String, Codable, Sendable {
        case pending = "Pending", running = "Running", paused = "Paused", interrupted = "Interrupted"
        case failed = "Failed", completed = "Completed", cancelled = "Cancelled"
        var isOver: Bool { self == .completed || self == .cancelled }
    }

    /// One server of the transfer.
    struct Target: Codable, Equatable, Sendable, Identifiable {
        var id: String
        var name = ""
        var source: String
        var destination: String
        var state = State.pending
        var bytes: Int64 = 0
        var total: Int64 = 0
        var phase: TransferPhase?
        var files = 0
        var skipped = 0
        var resumed: Int64 = 0
        /// The links in a folder, which were not copied.
        var links: Int?
        /// Where a folder went, which can be a new name. The job goes on in it.
        var folder: String?
        /// Old records and server messages have only error. Keep the second translation when available.
        var error: String?
        var errorKorean: String?
        var failure: Bilingual? { error.map { Bilingual(errorKorean ?? $0, $0) } }
        var updated = Date()
        /// The files that were copied before a job stopped which keeps both of two files.
        var finished: [FinishedFiles.File]?
        /// The Sutty that copies it or has it waiting. Another one leaves it alone for as long as that one runs.
        var owner: String?
    }

    var id = UUID().uuidString
    var mode = Mode.single
    var direction: TransferDirection
    var source: String
    var destination: String
    var options: TransferOptions
    var targets: [Target]
    /// An edited file. It goes up again only from the list of edits, after a look at the server's file.
    var needsEditReview = false
    var created = Date()
    var updated = Date()

    var state: State {
        let states = targets.map(\.state)
        if !states.isEmpty, states.allSatisfy({ $0 == .completed }) { return .completed }
        for state in [State.running, .paused, .failed, .interrupted] where states.contains(state) { return state }
        return !states.isEmpty && states.allSatisfy { $0 == .cancelled } ? .cancelled : .pending
    }

    /// Only what is over for every server. Anything else could still go on, so it has to be cancelled first.
    var isRemovable: Bool { targets.allSatisfy { $0.state.isOver || $0.state == .failed } }

    var wasSkipped: Bool { state == .completed && targets.allSatisfy { $0.files == 0 && $0.skipped > 0 } }
    var total: Int64 { targets.reduce(0) { $0 + max(0, $1.total) } }
    var percent: Double {
        if state == .completed { return 100 }
        return total > 0 ? min(max(Double(targets.reduce(0) { $0 + max(0, $1.bytes) }) * 100 / Double(total), 0), 100) : 0
    }

    var name: String {
        let name = (source as NSString).lastPathComponent
        return name.isEmpty || name == "/" ? Bilingual("전송 작업", "Transfer job").plain : name
    }
}

/// The transfers of all tabs, on disk after every change.
final class TransferQueue: @unchecked Sendable {
    static let shared = TransferQueue(AppFolder.file("sftp-transfer-queue.json"))
    static let maximumJobs = 10_000
    static let changed = Notification.Name("SuttyTransfersChanged")

    private struct Document: Codable {
        var version = 1
        var jobs: [TransferJob] = []
    }

    private let file: URL
    private let lock = NSLock()
    private var loaded: [TransferJob]?
    private var setAside: URL?
    /// What the file was like when it was read or written last. Another Sutty may have written it since.
    private var stamp: [Int64] = []
    /// The targets that a worker of this process has.
    private var claims: Set<String> = []
    /// This Sutty among those that share the file. While it runs it holds a lock on a file of this name, which macOS
    /// releases when it ends, also in a crash. So the others can tell without being told again and again.
    private let instance = UUID().uuidString
    private var presence: Int32 = -1

    init(_ file: URL) { self.file = file }

    deinit {
        guard presence >= 0 else { return }
        unlink(owners.appendingPathComponent(instance).path)
        close(presence)
    }

    func all() throws -> [TransferJob] {
        do { return try lock.withLock { try load() } } catch let error where Self.isDamage(error) {
            // Set aside with the file locked, so that no other Sutty saves meanwhile.
            try change { _ in }
            return try lock.withLock { try load() }
        }
    }

    /// Where the file is kept that could not be read, if there was one since the start. New transfers go on without it.
    var damaged: URL? { lock.withLock { setAside } }
    func job(_ id: String) throws -> TransferJob? { try all().first { $0.id == id } }

    /// The unfinished ones that can go on here. What was running when its Sutty ended is marked as interrupted.
    /// What another Sutty that still runs has is its own, and is left out.
    func unfinished() throws -> [TransferJob] {
        try change { jobs in
            for job in jobs.indices {
                for target in jobs[job].targets.indices where jobs[job].targets[target].state == .running
                    && !claims.contains(Self.key(jobs[job].id, jobs[job].targets[target].id)) && !isElsewhere(jobs[job].targets[target]) {
                    jobs[job].targets[target].state = .interrupted
                    jobs[job].targets[target].owner = nil
                    jobs[job].targets[target].updated = .now
                    jobs[job].updated = .now
                }
            }
        }
        return try all().filter { !$0.state.isOver && !$0.targets.contains(where: isElsewhere) }.sorted { $0.created < $1.created }
    }

    /// Adds all of them or none.
    func add(_ new: [TransferJob]) throws {
        try change { jobs in
            let weekAgo = Date(timeIntervalSinceNow: -7 * 86_400)
            jobs.removeAll { $0.state.isOver && $0.updated < weekAgo }
            guard jobs.count + new.count <= Self.maximumJobs else {
                throw InvalidValue("The selection needs \(new.count) queue slots; \(Self.maximumJobs - jobs.count) are available.")
            }
            appear()
            jobs += new.map { job in
                var job = job
                for target in job.targets.indices { job.targets[target].owner = instance }
                return job
            }
        }
    }

    func update(_ id: String, _ target: String, _ state: TransferJob.State, bytes: Int64 = 0, total: Int64 = 0, phase: TransferPhase? = nil,
                error: Bilingual? = nil, result: TransferResult? = nil, finished: [FinishedFiles.File]? = nil) {
        _ = try? change { jobs in
            guard let job = jobs.firstIndex(where: { $0.id == id }), let index = jobs[job].targets.firstIndex(where: { $0.id == target }) else { return }
            var item = jobs[job].targets[index]
            // Progress that arrives late must not revive a transfer that has ended.
            if phase != nil, state == .running, item.state != .running, item.state != .pending { return }
            item.state = state
            // Only what is copied or waits to be has an owner. Anything else is free to go on in whichever Sutty the user chooses.
            item.owner = state == .running || state == .pending ? instance : nil
            if item.owner != nil { appear() }
            item.bytes = max(item.bytes, bytes)
            item.total = max(item.total, total)
            item.phase = state == .completed ? .completed : state == .running ? phase ?? .preparing : item.phase
            item.error = error.map { String($0.english.prefix(2_048)) }
            item.errorKorean = error.flatMap { $0.korean == $0.english ? nil : String($0.korean.prefix(2_048)) }
            item.finished = state.isOver ? nil : finished ?? item.finished
            if let result { (item.files, item.skipped, item.resumed, item.links) = (result.files, result.skipped, result.resumed, result.links > 0 ? result.links : nil) }
            item.updated = .now
            jobs[job].targets[index] = item
            jobs[job].updated = .now
        }
    }

    /// Keeps where a folder went, before anything is copied into it.
    func place(_ id: String, _ target: String, in folder: String) {
        _ = try? change { jobs in
            guard let job = jobs.firstIndex(where: { $0.id == id }), let index = jobs[job].targets.firstIndex(where: { $0.id == target }) else { return }
            jobs[job].targets[index].folder = folder
        }
    }

    func removeCompleted() throws -> Int {
        var removed = 0
        try change { jobs in
            let before = jobs.count
            jobs.removeAll { $0.state == .completed }
            removed = before - jobs.count
        }
        return removed
    }

    /// Forgets a transfer that is over or failed. One that failed may never work, and its server may be gone.
    func remove(_ id: String) throws -> Bool {
        // Another Sutty may have taken it up again since the file was read.
        lock.withLock { loaded = nil }
        var isRemoved = false
        try change { jobs in
            guard let index = jobs.firstIndex(where: { $0.id == id }), jobs[index].isRemovable,
                  !jobs[index].targets.contains(where: { claims.contains(Self.key(id, $0.id)) }) else { return }
            jobs.remove(at: index)
            isRemoved = true
        }
        return isRemoved
    }

    /// Makes sure that only one worker has a target, in this Sutty and in every other one that shares the file.
    func claim(_ id: String, _ target: String, pendingOnly: Bool = false) -> Bool {
        let key = Self.key(id, target)
        var isMine = false
        // With the file locked, so that two cannot take it at the same moment.
        _ = try? change { jobs in
            guard !claims.contains(key), let job = jobs.firstIndex(where: { $0.id == id }),
                  let index = jobs[job].targets.firstIndex(where: { $0.id == target }) else { return }
            let item = jobs[job].targets[index]
            guard item.state != .completed, !pendingOnly || item.state == .pending, !isElsewhere(item) else { return }
            appear()
            jobs[job].targets[index].owner = instance
            claims.insert(key)
            isMine = true
        }
        return isMine
    }

    func isClaimed(_ id: String, _ target: String) -> Bool { lock.withLock { claims.contains(Self.key(id, target)) } }

    /// Cancels a transfer that no worker has. False if one has it, or if it is over.
    func cancelUnclaimed(_ id: String, _ target: String) -> Bool {
        guard claim(id, target) else { return false }
        defer { release(id, target) }
        update(id, target, .cancelled)
        return (try? job(id))?.targets.first { $0.id == target }?.state == .cancelled
    }

    func release(_ id: String, _ target: String) { lock.withLock { _ = claims.remove(Self.key(id, target)) } }

    private static func key(_ id: String, _ target: String) -> String { "\(id)\n\(target)" }

    // MARK: Other Suttys

    /// One file for each Sutty that runs, beside the queue.
    private var owners: URL { URL(fileURLWithPath: file.path + ".owners", isDirectory: true) }

    /// Shows the others that this Sutty runs. Call it with the lock held.
    private func appear() {
        guard presence < 0 else { return }
        try? FileManager.default.createDirectory(at: owners, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        // One that ended without cleaning up left its file.
        for name in (try? FileManager.default.contentsOfDirectory(atPath: owners.path)) ?? [] { _ = isRunning(name, removes: true) }
        presence = open(owners.appendingPathComponent(instance).path, O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        if presence >= 0 { _ = flock(presence, LOCK_EX | LOCK_NB) }
    }

    /// Whether the Sutty of this name still runs. The name comes from a file, so only one that this code can have written counts.
    /// - Parameter removes: Removes the file of one that has ended. Only with the queue locked: a Sutty that just starts has
    ///   made its file by then, but may not hold it yet.
    private func isRunning(_ name: String, removes: Bool = false) -> Bool {
        guard UUID(uuidString: name) != nil else { return false }
        let path = owners.appendingPathComponent(name).path, descriptor = open(path, O_RDWR | O_CLOEXEC)
        guard descriptor >= 0 else { return false }
        defer { close(descriptor) }
        guard flock(descriptor, LOCK_EX | LOCK_NB) == 0 else { return true }
        if removes { unlink(path) }
        return false
    }

    /// Whether another Sutty that still runs copies this or has it waiting.
    private func isElsewhere(_ target: TransferJob.Target) -> Bool {
        guard let owner = target.owner, owner != instance else { return false }
        return isRunning(owner)
    }

    // MARK: The file

    /// The file's number, time and size. Saving replaces the file, so a new one has another number.
    private static func mark(_ file: URL) -> [Int64] {
        var info = stat()
        guard stat(file.path, &info) == 0 else { return [] }
        return [Int64(truncatingIfNeeded: info.st_ino), Int64(info.st_mtimespec.tv_sec), Int64(info.st_mtimespec.tv_nsec), Int64(info.st_size)]
    }

    private func load() throws -> [TransferJob] {
        // Another Sutty may have saved since. Its jobs and what became of them count.
        let now = Self.mark(file)
        if let loaded, now == stamp { return loaded }
        guard !now.isEmpty else { return [] }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .millisecondsSince1970
        let jobs = try decoder.decode(Document.self, from: Data(contentsOf: file)).jobs
        (loaded, stamp) = (jobs, now)
        return jobs
    }

    /// Whether the content of the file is what is wrong. One that cannot be reached for now may be sound.
    private static func isDamage(_ error: Error) -> Bool { error is DecodingError }

    /// Moves a file that makes no sense beside the queue, under a name of its own. It is never deleted or written over. What it held
    /// cannot be trusted, so nothing in it goes on. What this Sutty knew of it before stays.
    private func loadOrSetAside() throws -> [TransferJob] {
        do { return try load() } catch let error where Self.isDamage(error) {
            let copy = URL(fileURLWithPath: "\(file.path).damaged-\(Int(Date.now.timeIntervalSince1970))-\(UUID().uuidString.prefix(4))")
            try FileManager.default.moveItem(at: file, to: copy)
            (setAside, stamp) = (copy, [])
            return []
        }
    }

    private func change(_ body: (inout [TransferJob]) throws -> Void) throws {
        try lock.withLock {
            // No other Sutty reads and saves meanwhile, so neither writes over what the other has just saved.
            let descriptor = try AppFolder.lock(file)
            defer { AppFolder.unlock(descriptor) }
            let known = loaded ?? [], before = setAside, old = try loadOrSetAside()
            var jobs = before == setAside ? old : known
            try body(&jobs)
            guard jobs != old else { return }
            let encoder = JSONEncoder()
            encoder.dateEncodingStrategy = .millisecondsSince1970
            try AppFolder.write(encoder.encode(Document(jobs: jobs)), to: file)
            (loaded, stamp) = (jobs, Self.mark(file))
        }
        NotificationCenter.default.post(name: Self.changed, object: self)
    }

    /// The account of one server, however the tab was opened. The key is part of it, so that a
    /// queue never goes on with another machine that took over the address.
    static func identity(_ login: SSHLogin, fingerprint: String) -> String {
        let text = [login.endpoint.host.lowercased(), String(login.endpoint.port), login.user, fingerprint].joined(separator: "\n")
        return "sftp:" + SHA256.hash(data: Data(text.utf8)).map { String(format: "%02X", $0) }.joined()
    }
}

/// Lets at most the chosen number of transfers run, in their order, and never two that touch the
/// same files.
@MainActor
final class TransferGate {
    static let shared = TransferGate()

    struct Pass: Equatable {
        fileprivate let id = UUID()
        private let job: String
        let local: String
        let remote: String
        let downloads: Bool
        let isAlone: Bool

        init(_ job: TransferJob) {
            self.job = job.id
            downloads = job.direction == .download
            local = (downloads ? job.destination : job.source).lowercased()
            remote = RemotePath.normalized(downloads ? job.source : job.destination).lowercased()
            // A new name is chosen while it runs, so any other transfer could take the same one.
            isAlone = job.options.policy == .rename || local.contains(".sutty-") || remote.contains(".sutty-")
        }

        func conflicts(with other: Pass) -> Bool {
            // The targets of one job are different servers, or different folders of this Mac.
            job != other.job && (isAlone || other.isAlone || (downloads || other.downloads) && Self.overlap(local, other.local)
                || (!downloads || !other.downloads) && Self.overlap(remote, other.remote))
        }

        private static func overlap(_ a: String, _ b: String) -> Bool { RemotePath.contains(a, b) || RemotePath.contains(b, a) }
    }

    private var active: [Pass] = []
    private var waiting: [(pass: Pass, continue: CheckedContinuation<Bool, Never>)] = []

    func enter(_ job: TransferJob) async throws -> Pass {
        let pass = Pass(job)
        let isIn = await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
                guard !Task.isCancelled else { return continuation.resume(returning: false) }
                waiting.append((pass, continuation))
                admit()
            }
        } onCancel: { Task { @MainActor in self.giveUp(pass) } }
        guard isIn else { throw CancellationError() }
        return pass
    }

    func leave(_ pass: Pass) {
        active.removeAll { $0 == pass }
        admit()
    }

    private func giveUp(_ pass: Pass) {
        guard let index = waiting.firstIndex(where: { $0.pass == pass }) else { return }
        waiting.remove(at: index).continue.resume(returning: false)
        admit()
    }

    private func admit() {
        let limit = min(max(SettingsStore.shared.current.sftpTransferWorkers, 1), 4)
        while let next = waiting.first, active.count < limit, !active.contains(where: next.pass.conflicts) {
            waiting.removeFirst()
            active.append(next.pass)
            next.continue.resume(returning: true)
        }
    }
}

/// Runs the buttons of the transfer list through whichever tab is connected to the right server.
@MainActor
protocol TransferWorker: AnyObject {
    func can(_ action: TransferCenter.Action, _ job: TransferJob, _ target: TransferJob.Target) -> Bool
    /// Nil when it was done, or the reason why not.
    func run(_ action: TransferCenter.Action, _ job: TransferJob, _ target: TransferJob.Target) async -> String?
}

@MainActor
final class TransferCenter: ObservableObject {
    enum Action { case pause, resume, retry, cancel }

    static let shared = TransferCenter(.shared)

    @Published private(set) var jobs: [TransferJob] = []
    @Published private(set) var updated = Date()
    @Published private(set) var error: String?
    /// The queue of before could not be read and is kept in this file.
    @Published private(set) var damaged: URL?
    @Published private(set) var busy: Set<String> = []
    private let queue: TransferQueue
    private var workers: [(target: String, worker: () -> TransferWorker?)] = []
    private var refreshing: Task<Void, Never>?
    private var observer: Any?

    init(_ queue: TransferQueue) {
        self.queue = queue
        observer = NotificationCenter.default.addObserver(forName: TransferQueue.changed, object: queue, queue: nil) { [weak self] _ in
            Task { @MainActor in self?.refreshSoon() }
        }
        refresh()
    }

    func register(_ worker: TransferWorker, for targets: [String]) {
        remove(worker)
        for target in targets { workers.append((target, { [weak worker] in worker })) }
        refreshSoon()
    }

    func remove(_ worker: TransferWorker) {
        workers.removeAll { $0.worker() == nil || $0.worker() === worker }
        refreshSoon()
    }

    private func refreshSoon() {
        guard refreshing == nil else { return }
        refreshing = Task {
            try? await Task.sleep(for: .milliseconds(60))
            refreshing = nil
            refresh()
        }
    }

    func refresh() {
        do {
            jobs = try queue.all().sorted { ($0.updated, $0.created) > ($1.updated, $1.created) }
            error = nil
        } catch { self.error = error.localizedDescription }
        if damaged != queue.damaged { damaged = queue.damaged }
        updated = .now
    }

    func targets(_ job: TransferJob, for action: Action) -> [TransferJob.Target] {
        guard !job.needsEditReview || action == .cancel else { return [] }
        return job.targets.filter { target in
            switch action {
            case .pause: target.state == .pending || target.state == .running
            case .resume: target.state == .paused || target.state == .interrupted
            case .retry: target.state == .failed
            case .cancel: [.pending, .running, .paused, .interrupted].contains(target.state)
            }
        }
    }

    private func worker(_ action: Action, _ job: TransferJob, _ target: TransferJob.Target) -> TransferWorker? {
        workers.lazy.filter { $0.target == target.id }.compactMap { $0.worker() }.first { $0.can(action, job, target) }
    }

    /// What waits and nobody works on can be cancelled without its server, which may be gone for good.
    private func isWaiting(_ job: TransferJob, _ target: TransferJob.Target) -> Bool { target.state != .running && !queue.isClaimed(job.id, target.id) }

    func can(_ action: Action, _ job: TransferJob) -> Bool {
        !busy.contains(job.id) && targets(job, for: action).contains { worker(action, job, $0) != nil || action == .cancel && isWaiting(job, $0) }
    }

    func reason(_ action: Action, _ job: TransferJob) -> String {
        if busy.contains(job.id) { return T("요청 처리 중입니다. 잠시 기다려 주세요.", "A request is being handled. Please wait.") }
        if job.needsEditReview, action != .cancel {
            return T("원래 호스트에 연결한 뒤 Files > Edits에서 원격 변경과 보존한 편집본을 검토하세요.",
                     "Connect to the original host, then review remote changes and the retained copy in Files > Edits.")
        }
        if targets(job, for: action).isEmpty { return T("대상 상태가 변경되었습니다. 목록을 새로 고치세요.", "The target state changed. Refresh the list.") }
        if can(action, job) { return "" }
        return job.mode == .single
            ? T("이 작업의 원래 호스트에 다시 연결하고 Files를 여세요. 원본이 변경되었다면 파일을 확인한 뒤 새 전송을 시작하세요.",
                "Reconnect to this job's original host and open Files. If the source changed, review it and start a new transfer.")
            : T("원래 호스트들을 연결하고 Multi > SFTP에서 '실패한 서버만 재시도' 또는 '복원된 전송 재개'를 선택하세요.",
                "Connect the original hosts, then use 'Retry failed servers only' or 'Resume restored transfer' in Multi > SFTP.")
    }

    /// What to tell the user about it.
    func run(_ action: Action, _ id: String) async -> String {
        guard !busy.contains(id) else {
            return T("해당 전송의 다른 제어 요청이 진행 중입니다.", "Another control request is already in progress for this transfer.")
        }
        busy.insert(id)
        defer {
            busy.remove(id)
            refresh()
        }
        guard let job = try? queue.job(id) else { return T("해당 전송 기록이 더 이상 없습니다.", "That transfer record no longer exists.") }
        let targets = targets(job, for: action)
        guard !targets.isEmpty else {
            return T("전송 상태가 이미 변경되어 요청할 대상이 없습니다.", "The transfer state already changed; there are no eligible targets.")
        }
        var attempted = 0, accepted = 0
        var reason: String?
        for target in targets {
            guard let worker = worker(action, job, target) else {
                guard action == .cancel, isWaiting(job, target) else { continue }
                attempted += 1
                if queue.cancelUnclaimed(job.id, target.id) { accepted += 1 }
                continue
            }
            attempted += 1
            if let refused = await worker.run(action, job, target) { reason = reason ?? refused } else { accepted += 1 }
        }
        if attempted == 0 { return T("일치하는 연결된 Files 세션이 없습니다.", "No matching connected Files session is available.") }
        if accepted == 0 { return reason ?? T("연결된 세션이 요청을 수락하지 않았습니다.", "The connected session did not accept the request.") }
        if accepted < targets.count {
            return T("대상 \(targets.count)개 중 \(accepted)개가 요청을 수락했습니다.", "\(accepted) of \(targets.count) target(s) accepted the request.")
        }
        return switch action {
        case .pause: T("\(job.name) 일시 정지 요청을 전달했습니다.", "Pause requested for \(job.name).")
        case .resume: T("\(job.name) 재개를 시작했습니다.", "Resume started for \(job.name).")
        case .retry: T("\(job.name)의 실패 대상 \(accepted)개를 재시도합니다.", "Retrying \(accepted) failed target(s) for \(job.name).")
        case .cancel: T("\(job.name) 취소 요청을 전달했습니다.", "Cancellation requested for \(job.name).")
        }
    }

    func removeCompleted() throws -> Int {
        defer { refresh() }
        return try queue.removeCompleted()
    }

    func remove(_ id: String) throws -> Bool {
        defer { refresh() }
        return try queue.remove(id)
    }
}
