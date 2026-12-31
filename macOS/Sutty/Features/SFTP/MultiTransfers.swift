import CryptoKit
import SwiftUI

/// The same files to or from several servers. Each server has its own result, and one that fails does not stop the others.
@MainActor
final class MultiTransfers: ObservableObject {
    static let shared = MultiTransfers()
    static let maximumTargets = 16
    private static let parallel = 4

    @Published private(set) var isRunning = false
    @Published private(set) var rows: [TransferRow] = []
    @Published var status: String?
    /// Transfers of an earlier run of the app that did not finish.
    @Published private(set) var restored = 0

    private let queue = TransferQueue.shared
    private var last: String?
    private var active: Set<UUID> = []
    private var task: Task<Void, Never>?

    var canRetry: Bool { !isRunning && rows.contains { $0.state == .failed } }
    func isTarget(_ id: UUID) -> Bool { active.contains(id) }
    func cancel() { task?.cancel() }

    func countRestored() {
        let count = ((try? queue.unfinished()) ?? []).count { $0.mode != .single }
        if restored != count { restored = count }
    }

    // MARK: Starting

    func start(_ direction: TransferDirection, source: String, destination: String, on sessions: [TerminalSession]) async {
        guard begin(direction == .upload ? T("선택한 서버별로 업로드를 준비합니다…", "Preparing the upload for each selected server…")
                        : T("선택한 서버들의 다운로드를 준비합니다…", "Preparing downloads from the selected servers…")) else { return }
        defer { end() }
        rows = []
        let targets = Self.available(sessions)
        guard !targets.isEmpty else {
            return status = T("SFTP를 사용할 수 있는 체크된 SSH 세션이 없습니다.", "No checked SSH session has an available SFTP subsystem.")
        }
        let skipped = sessions.count - targets.count
        if skipped > 0 {
            status = T("SFTP 사용 불가·로컬·중복 대상 \(skipped)개를 제외하고 전송합니다.", "Excluding \(skipped) local, duplicate, or SFTP-unavailable target(s).")
        }
        guard let options = await confirm(targets.map(\.name), direction, source, destination) else {
            return status = direction == .upload ? T("다중 SFTP 업로드를 취소했습니다.", "Multi-server SFTP upload was cancelled.")
                : T("다중 SFTP 다운로드를 취소했습니다.", "Multi-server SFTP download was cancelled.")
        }
        let job = TransferJob(mode: direction == .upload ? .fanOut : .fanIn, direction: direction, source: source, destination: destination, options: options,
                              targets: targets.map { .init(id: $0.identity, name: $0.name, source: source, destination: destination) })
        do { try queue.add([job]) } catch {
            return status = T("다중 SFTP 전송을 시작하지 못했습니다: \(error.localizedDescription)", "Could not start the multi-server SFTP transfer: \(error.localizedDescription)")
        }
        last = job.id
        await run(job, on: targets, retries: false)
    }

    func retryFailed() async {
        guard begin(T("실패한 서버만 다시 전송합니다…", "Retrying failed servers only…")) else { return }
        defer { end() }
        guard let last, let job = try? queue.job(last) else {
            return status = T("재시도할 전송 큐 기록이 없습니다.", "The transfer queue record for this retry is unavailable.")
        }
        let failed = Set(rows.filter { $0.state == .failed }.map { $0.job.targets[0].id })
        await run(job, on: Self.available(AppModel.shared.workspace.ordered).filter { failed.contains($0.identity) }, retries: true)
    }

    func resumeRestored(_ sessions: [TerminalSession]) async {
        guard begin(T("복원된 전송 대상을 확인합니다…", "Matching targets for the restored transfer…")) else { return }
        defer { end() }
        rows = []
        guard let job = ((try? queue.unfinished()) ?? []).first(where: { $0.mode != .single }) else {
            return status = T("복원할 다중 전송이 없습니다.", "There is no multi-server transfer to restore.")
        }
        if job.direction == .upload, !FileManager.default.fileExists(atPath: job.source) {
            return status = T("원본 로컬 파일 또는 폴더가 없어 재개할 수 없습니다.", "The local source no longer exists, so the transfer cannot resume.")
        }
        let open = Set(job.targets.filter { !$0.state.isOver }.map(\.id))
        let targets = Self.available(sessions).filter { open.contains($0.identity) }
        guard !targets.isEmpty else {
            return status = T("원래 대상과 일치하는 SSH 세션을 체크한 뒤 다시 재개하세요.", "Check SSH sessions matching the original targets, then resume again.")
        }
        last = job.id
        await run(job, on: targets, retries: true)
        let missing = open.count - targets.count
        if missing > 0 {
            status = (status ?? "") + T(" · 나머지 \(missing)개 대상은 복원 대기 중입니다.", " · \(missing) target(s) remain pending restore.")
        }
    }

    private func begin(_ text: String) -> Bool {
        guard !isRunning else {
            status = T("이미 다중 SFTP 전송이 실행 중입니다.", "A multi-server SFTP transfer is already running.")
            return false
        }
        (isRunning, status) = (true, text)
        return true
    }

    private func end() {
        (isRunning, active, task) = (false, [], nil)
        countRestored()
    }

    // MARK: Servers

    struct Server {
        let session: UUID
        let name: String
        /// The account with its host key, as the queue knows it.
        let identity: String
        /// The same for every run, so that a server always gets the same folder.
        let folder: String
        let connection: SSHConnection
    }

    private static func available(_ sessions: [TerminalSession]) -> [Server] {
        var known: Set<String> = []
        return sessions.compactMap { session in
            guard let ssh = session.ssh, ssh.isConnected, ssh.files == .ready, let connection = ssh.connection, let identity = session.files?.identity,
                  known.insert(identity).inserted else { return nil }
            let request = ssh.request, login = request.target.login
            let stable = request.hostID.map { "profile:\($0)" } ?? "endpoint:\(login.user.trimmed.lowercased())@\(login.endpoint.host.lowercased()):\(login.endpoint.port)"
            let name = "\(session.name) · \(request.identity)"
            return Server(session: session.id, name: name, identity: identity, folder: folder(name, stable), connection: connection)
        }.prefix(maximumTargets).map { $0 }
    }

    static func folder(_ name: String, _ identity: String) -> String {
        let digest = SHA256.hash(data: Data(identity.utf8)).prefix(5).map { String(format: "%02x", $0) }.joined()
        return "\(safe(name))-\(digest)"
    }

    /// A name that a Mac, and a disk of a Windows computer, can store.
    static func safe(_ name: String) -> String {
        var safe = String(name.trimmed.map { "/\\:*?\"<>|".contains($0) || $0.unicodeScalars.contains { CharacterSet.controlCharacters.contains($0) } ? "_" : $0 })
        while let last = safe.last, last == " " || last == "." { safe.removeLast() }
        return safe.isEmpty ? "server" : String(safe.prefix(96))
    }

    // MARK: Copying

    private func run(_ job: TransferJob, on servers: [Server], retries: Bool) async {
        let servers = servers.filter { queue.claim(job.id, $0.identity) }
        defer { servers.forEach { queue.release(job.id, $0.identity) } }
        guard !servers.isEmpty else {
            return status = retries ? T("실패 대상이 이미 실행 중이거나 더 이상 재시도할 수 없습니다.", "The failed targets are already running or are no longer retryable.")
                : T("선택한 서버의 전송 실행권을 얻지 못했습니다. 전송 센터에서 상태를 확인하세요.", "Could not claim the selected targets. Check their status in Transfer Center.")
        }
        active = Set(servers.map(\.session))
        var work: [(Server, TransferRow)] = []
        let questions = TransferQuestions(), isOneOfSeveral = job.targets.count > 1
        for server in servers {
            var one = job
            one.targets = job.targets.filter { $0.id == server.identity }
            one.targets[0].name = server.name
            let row = TransferRow(one)
            if let index = rows.firstIndex(where: { $0.job.targets[0].id == server.identity }) { rows[index] = row } else { rows.append(row) }
            work.append((server, row))
        }
        let task = Task {
            await withTaskGroup(of: Void.self) { group in
                for (index, item) in work.enumerated() {
                    if index >= Self.parallel { await group.next() }
                    group.addTask { await self.copy(job, item.0, item.1, questions.decisions(for: item.0.name, id: item.0.identity, isOneOfSeveral: isOneOfSeveral), continues: retries) }
                }
            }
        }
        self.task = task
        await task.value
        let completed = rows.filter { $0.state == .completed }.count, skipped = rows.filter(\.wasSkipped).count, failed = rows.filter { $0.state == .failed }.count
        let stopped = rows.filter { $0.state == .cancelled }.count
        status = (stopped > 0 ? T("서버별 전송 중단 · 중단 \(stopped) · ", "Per-server transfer stopped · \(stopped) stopped · ") : T("서버별 전송 완료 · ", "Per-server transfer complete · "))
            + T("성공 \(completed - skipped) · 건너뜀 \(skipped) · 실패 \(failed)", "\(completed - skipped) succeeded · \(skipped) skipped · \(failed) failed")
    }

    /// Where the file or folder ends up. `folder` is the server's own one below the chosen folder of this Mac.
    static func destination(_ job: TransferJob, folder: String) -> String {
        guard job.direction == .download else { return RemotePath.join(job.destination, (job.source as NSString).lastPathComponent.composed) }
        let name = RemotePath.name(job.source)
        return URL(fileURLWithPath: job.destination).appendingPathComponent(folder)
            .appendingPathComponent(name.isEmpty || name == "/" ? "root" : safe(name)).path
    }

    private func copy(_ job: TransferJob, _ server: Server, _ row: TransferRow, _ decisions: TransferDecisions, continues: Bool) async {
        let queue = queue, meter = Meter(), target = server.identity, left = row.job.targets[0]
        let finished = job.options.policy == .rename || job.options.policy == .ask ? FinishedFiles(left.finished ?? []) : nil
        do {
            // The same gate as in Files, with the real destination, so that no other transfer uses the same partial file.
            var one = job
            one.destination = Self.destination(job, folder: server.folder)
            let pass = try await TransferGate.shared.enter(one)
            defer { TransferGate.shared.leave(pass) }
            try Task.checkCancellation()
            row.start()
            queue.update(job.id, target, .running)
            var engine = TransferEngine(connection: server.connection, scope: target, finished: finished)
            (engine.decisions, engine.continues, engine.folder) = (decisions, continues, left.folder)
            engine.expectsPartial = continues && left.bytes > 0 && left.state != .completed
            engine.onFolder = { queue.place(job.id, target, in: $0) }
            let report: TransferEngine.Report = { progress in
                let (shows, saves) = meter.accept(progress)
                if shows { Task { @MainActor in row.report(progress) } }
                if saves { queue.update(job.id, target, .running, bytes: progress.bytes, total: progress.total, phase: progress.phase) }
            }
            let result: TransferResult
            if job.direction == .upload {
                result = try await engine.upload(job.source, to: one.destination, options: job.options, report: report)
            } else {
                try FileManager.default.createDirectory(atPath: (one.destination as NSString).deletingLastPathComponent, withIntermediateDirectories: true)
                result = try await engine.download(job.source, to: one.destination, options: job.options, report: report)
            }
            row.complete(result)
            queue.update(job.id, target, .completed, bytes: meter.progress.total, total: meter.progress.total, result: result)
        } catch {
            if (error as? TransferError)?.kind == .declined {
                row.stop(.cancelled)
                queue.update(job.id, target, .cancelled)
            } else if Task.isCancelled {
                row.stop(.cancelled)
                queue.update(job.id, target, .interrupted, finished: finished?.files)
            } else {
                let reason = Bilingual(transferError: error)
                row.stop(.failed, error: reason)
                queue.update(job.id, target, .failed, error: reason, finished: finished?.files)
            }
        }
    }

    // MARK: Confirmation

    private static func title(_ policy: ConflictPolicy) -> String {
        switch policy {
        case .skip: T("기존 파일 건너뛰기", "Skip existing files")
        case .overwrite: T("안전하게 덮어쓰기", "Safely overwrite")
        case .rename: T("새 이름으로 저장", "Keep both with a new name")
        case .newerOnly: T("새 파일일 때만 교체", "Replace only when source is newer")
        case .ask: T("같은 이름이 있을 때마다 확인", "Ask when a name is taken")
        }
    }

    private func confirm(_ names: [String], _ direction: TransferDirection, _ source: String, _ destination: String) async -> TransferOptions? {
        let configured = ConflictPolicy(rawValue: SettingsStore.shared.current.sftpConflictPolicy) ?? .ask
        let answer = await DialogCenter.shared.ask(T("다중 SFTP 전송 확인", "Confirm multi-server SFTP transfer"),
                                                   primary: T("\(names.count)개 서버에서 시작", "Start on \(names.count) servers"), width: 520) {
            VStack(alignment: .leading, spacing: 9) {
                Title(direction == .upload ? T("\(names.count)개 서버에 업로드합니다. 대상과 충돌 처리 정책을 확인하세요.", "Upload to \(names.count) server(s). Review the targets and conflict policy.")
                          : T("\(names.count)개 서버에서 다운로드합니다. 대상과 충돌 처리 정책을 확인하세요.", "Download from \(names.count) server(s). Review the targets and conflict policy."), size: 13)
                MonoText(T("원본: \(source)\n대상: \(destination)", "Source: \(source)\nDestination: \(destination)"))
                Note(T("선택된 서버 (최대 16개)", "Selected servers (up to 16)"))
                MonoText(names.map { "• \($0)" }.joined(separator: "\n"), .textPrimary)
                Note(T("충돌 정책: \(Self.title(configured))", "Conflict policy: \(Self.title(configured))"))
            }
        }
        return answer == .primary ? TransferOptions(SettingsStore.shared.current, policy: configured) : nil
    }
}
