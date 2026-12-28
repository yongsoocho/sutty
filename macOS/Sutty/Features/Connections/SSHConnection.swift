import CLibssh2
import Darwin
import Foundation

/// One thing that uses a connection: a shell, a file transfer, a command. It runs on its own thread
/// and waits by itself, so it can also be stopped by itself.
final class SSHJob: @unchecked Sendable {
    let wake: Wake
    private let lock = NSLock()
    private var cancelled = false

    init(wake: Wake = Wake()) { self.wake = wake }

    var isCancelled: Bool { lock.withLock { cancelled } }

    func cancel() {
        lock.withLock { cancelled = true }
        wake.signal()
    }
}

/// A signed-in SSH connection that several jobs share, so the user signs in once for the terminal,
/// the files, the commands and the tunnels.
///
/// libssh2 allows one call at a time, so every call goes through `call`, which holds a lock. A call
/// that has only sent part of a packet has to be finished before another may start; `call` stays in
/// the lock for that. A call that waits for the server gives the lock back. Whoever reads from the
/// socket may read what another job waits for, so after each read all jobs are woken to look again.
final class SSHConnection: @unchecked Sendable {
    static let connectLimit: TimeInterval = 15
    static let answerLimit: TimeInterval = 20

    let agreement: SSHAgreement
    private let link: SSHLink
    private let keepAlive: Int
    private let upstream: SSHConnection?
    private let helper: ProxyProcess?

    private let usage = NSLock()
    /// libssh2 keeps the progress of opening a channel in the session, so only one may open at a time.
    private let opening = NSLock()
    private let state = NSLock()
    private var jobs: [ObjectIdentifier: SSHJob] = [:]
    private var isClosing = false
    private var loss: ConnectionFailure?
    private var probe: OpaquePointer?
    private let running = DispatchGroup()
    private var onLost: (ConnectionFailure) -> Void = { _ in }

    fileprivate init(_ link: SSHLink, keepAlive: Int, upstream: SSHConnection?, helper: ProxyProcess?) {
        self.link = link
        self.keepAlive = keepAlive
        self.upstream = upstream
        self.helper = helper
        agreement = link.agreement
        // Without asking for an answer: libssh2 would keep each one, and take it for the answer to a later request.
        libssh2_keepalive_config(link.session, 0, UInt32(keepAlive))
    }

    /// Calls the handler once, on the main queue, if the connection breaks without having been closed.
    func watch(_ onLost: @escaping (ConnectionFailure) -> Void) {
        state.withLock { self.onLost = onLost }
        start(SSHJob(), name: "Sutty SSH keeper") { [self] job in keep(job) }
    }

    var isOpen: Bool { state.withLock { !isClosing && loss == nil } }

    // MARK: Jobs

    /// Runs the body on a new thread. The connection stays until the body has returned.
    func start(_ job: SSHJob, name: String, _ body: @escaping (SSHJob) -> Void) {
        let isAccepted = state.withLock {
            guard !isClosing else { return false }
            jobs[ObjectIdentifier(job)] = job
            running.enter()
            return true
        }
        if !isAccepted { job.cancel() }
        let thread = Thread { [self] in
            body(job)
            if isAccepted {
                _ = state.withLock { jobs.removeValue(forKey: ObjectIdentifier(job)) }
                running.leave()
            }
            job.wake.finish()
        }
        thread.name = name
        thread.stackSize = 1024 * 1024
        thread.start()
    }

    private func check(_ job: SSHJob) throws {
        if job.isCancelled { throw ConnectionFailure.cancelled }
        state.lock()
        let (closing, loss) = (isClosing, loss)
        state.unlock()
        if closing { throw ConnectionFailure.cancelled }
        if let loss { throw loss }
    }

    private func lose(_ failure: ConnectionFailure) {
        state.lock()
        let isNews = loss == nil && !isClosing
        if isNews { loss = failure }
        let (handler, waiting) = (onLost, Array(jobs.values))
        state.unlock()
        guard isNews else { return }
        waiting.forEach { $0.wake.signal() }
        DispatchQueue.main.async { handler(failure) }
    }

    // MARK: Calls

    /// One libssh2 call. The result can be LIBSSH2_ERROR_EAGAIN: then the server has to do something first.
    func call<Number: BinaryInteger>(_ job: SSHJob, _ step: (OpaquePointer) -> Number) throws -> Number {
        try check(job)
        return try usage.withLock { try locked(job, step) }
    }

    private func locked<Number: BinaryInteger>(_ job: SSHJob, _ step: (OpaquePointer) -> Number) throws -> Number {
        let before = link.received
        var result = step(link.session)
        let deadline = Date(timeIntervalSinceNow: 60)
        while result == Number(LIBSSH2_ERROR_EAGAIN), libssh2_session_block_directions(link.session) & LIBSSH2_SESSION_BLOCK_OUTBOUND != 0 {
            guard deadline > Date(), isOpen else {
                lose(.lost)
                throw ConnectionFailure.lost
            }
            var waiting = [pollfd(fd: link.socket, events: Int16(POLLOUT), revents: 0)]
            poll(&waiting, 1, 500)
            result = step(link.session)
        }
        if link.received != before {
            state.withLock { jobs.values.filter { $0 !== job } }.forEach { $0.wake.signal() }
        }
        if [LIBSSH2_ERROR_SOCKET_DISCONNECT, LIBSSH2_ERROR_SOCKET_RECV, LIBSSH2_ERROR_SOCKET_SEND, LIBSSH2_ERROR_SOCKET_TIMEOUT]
            .contains(where: { Number($0) == result }), link.hasEnded || result != Number(LIBSSH2_ERROR_SOCKET_RECV) {
            lose(.lost)
            throw ConnectionFailure.lost
        }
        return result
    }

    /// Repeats a call until it no longer has to wait.
    @discardableResult
    func finish<Number: BinaryInteger>(_ job: SSHJob, by deadline: Date, _ step: (OpaquePointer) -> Number) throws -> Number {
        while true {
            let result = try call(job, step)
            guard result == Number(LIBSSH2_ERROR_EAGAIN) else { return result }
            guard deadline > Date() else { throw ConnectionFailure.timedOut }
            pause(job, until: deadline)
        }
    }

    /// Sends a request that the server answers with a message of its own: opening a channel, or
    /// starting something on one.
    ///
    /// Only one of these may be under way. libssh2 reports an error when the answer it reads is for
    /// another channel, and it cannot give up a request halfway: the next one would get its answer.
    /// So a new one waits for its turn, and one that has begun is finished even if its job is cancelled.
    func request(_ job: SSHJob, by deadline: Date, _ step: (OpaquePointer) -> Int32) throws -> Int32 {
        guard opening.lock(before: deadline) else { throw ConnectionFailure.timedOut }
        defer { opening.unlock() }
        try check(job)
        let waiting = SSHJob()
        // Reads that other jobs make can bring the answer, so they have to reach this wait too.
        state.withLock { jobs[ObjectIdentifier(waiting)] = waiting }
        defer { _ = state.withLock { jobs.removeValue(forKey: ObjectIdentifier(waiting)) } }
        do { return try finish(waiting, by: Date(timeIntervalSinceNow: 150), step) } catch ConnectionFailure.timedOut {
            lose(.timedOut)
            throw ConnectionFailure.timedOut
        }
    }

    /// Opens a channel, SFTP or a listener. Nil from the step comes with the reason.
    /// - Parameter undo: Gives back what was opened for a job that is cancelled by then.
    func open(
        _ job: SSHJob, by deadline: Date, undo: (SSHConnection, OpaquePointer) -> Void = { $0.free(SSHJob(), $1) },
        _ step: (OpaquePointer) -> OpaquePointer?
    ) throws -> OpaquePointer {
        var opened: OpaquePointer?
        var message = ""
        let result = try request(job, by: deadline) { session in
            opened = step(session)
            if opened != nil { return 0 }
            let code = libssh2_session_last_errno(session)
            if code != LIBSSH2_ERROR_EAGAIN, case .ssh(let text) = link.failure() { message = text }
            return code == 0 ? LIBSSH2_ERROR_CHANNEL_FAILURE : code
        }
        guard result == 0, let opened else { throw ConnectionFailure.ssh(message.isEmpty ? "\(result)" : message) }
        if job.isCancelled {
            undo(self, opened)
            throw ConnectionFailure.cancelled
        }
        return opened
    }

    /// Waits until the server sent something, the job was woken, or one of the other descriptors is ready.
    /// - Parameter watchesServer: False when the job cannot take more from the server now.
    @discardableResult
    func pause(_ job: SSHJob, until deadline: Date, watchesServer: Bool = true, also others: [pollfd] = []) -> [pollfd] {
        var waiting = [pollfd(fd: job.wake.reader, events: Int16(POLLIN), revents: 0),
                       pollfd(fd: watchesServer ? link.socket : -1, events: Int16(POLLIN), revents: 0)] + others
        poll(&waiting, nfds_t(waiting.count), NetworkSocket.milliseconds(until: job.wake.patience(deadline)))
        if waiting[0].revents != 0 { job.wake.drain() }
        return Array(waiting.dropFirst(2))
    }

    /// A channel whose error stream nobody uses. Reading it takes in what the server sends while no job reads.
    func setProbe(_ channel: OpaquePointer?) { usage.withLock { probe = channel } }

    func free(_ job: SSHJob, _ channel: OpaquePointer) {
        // A job that was cancelled still has to give its channel back, so this does not check for that.
        let deadline = Date(timeIntervalSinceNow: 2)
        while true {
            let result: Int32 = usage.withLock {
                if probe == channel { probe = nil }
                return (try? locked(job) { _ in libssh2_channel_free(channel) }) ?? 0
            }
            guard result == LIBSSH2_ERROR_EAGAIN, deadline > Date(), isOpen else { return }
            pause(job, until: Date(timeIntervalSinceNow: 0.05))
        }
    }

    /// Sends the keep-alives, and answers the server's own while no other job is reading.
    private func keep(_ job: SSHJob) {
        var last = link.received
        while (try? check(job)) != nil {
            pause(job, until: Date(timeIntervalSinceNow: 1), watchesServer: false)
            do {
                if keepAlive > 0 {
                    var seconds: Int32 = 0
                    let result = try call(job) { session -> Int32 in
                        // libssh2 cannot go on with a keep-alive that was sent only in part, and nothing could be sent after it.
                        // The system calls a socket ready only with room for at least 2 KB (SO_SNDLOWAT), far more than one takes.
                        var ready = [pollfd(fd: link.socket, events: Int16(POLLOUT), revents: 0)]
                        return poll(&ready, 1, 0) > 0 ? libssh2_keepalive_send(session, &seconds) : 0
                    }
                    if result != 0, result != LIBSSH2_ERROR_EAGAIN { return lose(.lost) }
                }
                var waiting = [pollfd(fd: link.socket, events: Int16(POLLIN), revents: 0)]
                let received = usage.withLock { link.received }
                guard received == last, poll(&waiting, 1, 0) > 0 else {
                    last = received
                    continue
                }
                var byte: UInt8 = 0
                if recv(link.socket, &byte, 1, MSG_PEEK | MSG_DONTWAIT) == 0 { return lose(.lost) }
                try usage.withLock {
                    guard let probe else { return }
                    _ = try locked(job) { _ in libssh2_channel_read_ex(probe, SSH_EXTENDED_DATA_STDERR, &byte, 1) }
                }
            } catch { return }
        }
    }

    // MARK: Closing

    /// Stops every job, then frees everything. Returns when that is done, within a few seconds.
    func close() async {
        let waiting: [SSHJob]? = state.withLock {
            guard !isClosing else { return nil }
            isClosing = true
            return Array(jobs.values)
        }
        guard let waiting else { return }
        waiting.forEach { $0.cancel() }
        await withCheckedContinuation { done in
            let answer = Once { done.resume() }
            running.notify(queue: .global()) { [self] in
                link.close(polite: true)
                helper?.stop()
                Task {
                    await upstream?.close()
                    answer()
                }
            }
            DispatchQueue.global().asyncAfter(deadline: .now() + 4) { answer() }
        }
    }
}

/// Runs its action the first time it is called.
final class Once: @unchecked Sendable {
    private let lock = NSLock()
    private var action: (() -> Void)?
    init(_ action: @escaping () -> Void) { self.action = action }
    func callAsFunction() {
        lock.withLock {
            defer { action = nil }
            return action
        }?()
    }
}

/// Builds a connection step by step on the caller's thread. Cancel the job to stop it.
struct SSHConnector {
    let target: SSHTarget
    let job: SSHJob
    var knownHosts = KnownHosts.shared
    let questions: SSHQuestions
    let log: SessionLog
    var report: @Sendable (ConnectionStage, StageStatus) -> Void = { _, _ in }

    /// The key was not known. The user has decided, and a fresh connection uses the decision, because
    /// a server does not wait long for a sign-in.
    private struct Again: Error { var once: HostKey?; let endpoint: Endpoint }

    func connect() throws -> SSHConnection {
        if target.requiresRoute, target.route == .direct { throw ConnectionFailure.directBlocked }
        log(.information, "SSH", "SSH 연결 시도를 시작했습니다.", "Starting SSH connection attempt.")
        let login = target.login
        log(.verbose, "Configuration",
            "대상=\(login.endpoint); 사용자=\(login.user); 인증=\(login.method.kind.rawValue); 경로=\(target.route.summary); 제한시간=15초; keepalive=\(target.keepAliveSeconds)초",
            "target=\(login.endpoint); user=\(login.user); auth=\(login.method.kind.rawValue); route=\(target.route.summary); timeout=15s; keepalive=\(target.keepAliveSeconds)s")
        report(.input, .succeeded)
        if target.route == .direct { report(.route, .skipped) }
        var once: [Endpoint: HostKey] = [:]
        for _ in 0..<6 {
            do { return try attempt(once) } catch let again as Again {
                if let key = again.once { once[again.endpoint] = key }
            } catch let failure as ConnectionFailure {
                report(failure.stage, failure.isCancelled ? .cancelled : .failed(failure.code))
                throw failure
            }
        }
        throw ConnectionFailure.hostKeyRefused
    }

    private func attempt(_ once: [Endpoint: HostKey]) throws -> SSHConnection {
        let endpoint = target.login.endpoint
        var upstream: SSHConnection?
        var helper: ProxyProcess?
        do {
            let socket: Int32
            let first: ConnectionStage = target.route == .direct ? .network : .route
            report(first, .running)
            do {
                switch target.route {
                case .direct:
                    socket = try tcp(endpoint.host, endpoint.port)
                case .http(let proxy), .socks4(let proxy), .socks5(let proxy):
                    socket = try tcp(proxy.host, proxy.port)
                    do {
                        try ProxyHandshake(socket: socket, job: job, deadline: soon()).open(target.route, to: endpoint)
                    } catch {
                        Darwin.close(socket)
                        throw error
                    }
                case .jump(let login):
                    let first = try secure(login, socket: tcp(login.endpoint.host, login.endpoint.port), once: once, required: nil, upstream: nil, helper: nil)
                    upstream = first
                    socket = try first.tunnel(to: endpoint, job: job)
                    log(.information, "SSH jump", "점프 호스트 \(login.endpoint)를 통해 대상 연결 경로를 열었습니다.",
                        "Opened the target route through jump host \(login.endpoint).")
                case .command(let command):
                    let process = try ProxyProcess(command, endpoint: endpoint, user: target.login.user)
                    helper = process
                    socket = process.takeSocket()
                    log(.information, "ProxyCommand", "ProxyCommand를 시작했습니다.", "Started the ProxyCommand.")
                }
            } catch let failure as ConnectionFailure { throw failure.inside(target.route) }
            report(first, .succeeded)
            if first == .route { report(.network, .succeeded) }
            do {
                return try secure(target.login, socket: socket, once: once, required: target.requiredHostKey, upstream: upstream, helper: helper)
            } catch ConnectionFailure.lost where helper != nil {
                // The command ended. What it printed says more than the lost connection.
                throw ConnectionFailure.route(.command, .proxy(helper?.output ?? ""))
            }
        } catch {
            helper?.stop()
            if let upstream { Task { await upstream.close() } }
            throw error
        }
    }

    private func soon() -> Date { Date(timeIntervalSinceNow: SSHConnection.answerLimit) }

    private func tcp(_ host: String, _ port: Int) throws -> Int32 {
        guard let endpoint = Endpoint(host: host, port: port) else { throw ConnectionFailure.invalidInput(host) }
        return try NetworkSocket.connect(to: endpoint, until: Date(timeIntervalSinceNow: SSHConnection.connectLimit), wake: job.wake) { job.isCancelled }
    }

    private func secure(
        _ login: SSHLogin, socket: Int32, once: [Endpoint: HostKey], required: String?, upstream: SSHConnection?, helper: ProxyProcess?
    ) throws -> SSHConnection {
        let started = Date()
        let isTarget = login.endpoint == target.login.endpoint && login.user == target.login.user
        let report = isTarget ? self.report : { _, _ in }
        report(.handshake, .running)
        let link = try SSHLink(login: login, socket: socket, wake: job.wake, cancelled: { [job] in job.isCancelled }, wait: { [job] link, deadline in
            if job.isCancelled { throw ConnectionFailure.cancelled }
            if deadline <= Date() { throw ConnectionFailure.timedOut }
            var waiting = [pollfd(fd: job.wake.reader, events: Int16(POLLIN), revents: 0), pollfd(fd: link.socket, events: link.events, revents: 0)]
            poll(&waiting, 2, NetworkSocket.milliseconds(until: deadline))
            if waiting[0].revents != 0 { job.wake.drain() }
            if job.isCancelled { throw ConnectionFailure.cancelled }
        }, ask: { [questions, job] title, prompts in
            Self.askUser(job) { await questions.answer(title, prompts) } ?? nil
        })
        do {
            let saved: HostKey?
            do { saved = try knownHosts.key(for: login.endpoint) } catch { throw ConnectionFailure.knownHosts(error.localizedDescription) }
            let trust = SSHLink.Trust(saved: saved, once: once[login.endpoint], required: required) { key in
                report(.handshake, .succeeded)
                report(.hostKey, .running)
                try decide(key, saved: saved, endpoint: login.endpoint)
            }
            try link.open(by: soon(), trust: trust)
            report(.handshake, .succeeded)
            report(.hostKey, .succeeded)
            if saved != nil {
                do { try knownHosts.markUsed(login.endpoint) } catch {
                    log(.warning, "Host key metadata", "\(login.endpoint)의 마지막 사용 시각을 저장하지 못했습니다.",
                        "Could not persist the last-used time for \(login.endpoint).")
                }
            }
            report(.signIn, .running)
            try link.signIn(login, by: soon)
            report(.signIn, .succeeded)
            let connection = SSHConnection(link, keepAlive: target.keepAliveSeconds, upstream: upstream, helper: helper)
            let milliseconds = Int(Date().timeIntervalSince(started) * 1000)
            log(.information, "SSH", "SSH 연결이 완료되었습니다 (\(milliseconds) ms).", "SSH connection established (\(milliseconds) ms).")
            let agreed = connection.agreement
            log(.verbose, "Negotiated", "서버=\(agreed.serverVersion); kex=\(agreed.keyExchange); 호스트 키=\(agreed.hostKeyAlgorithm); 암호=\(agreed.cipherOut)",
                "server=\(agreed.serverVersion); kex=\(agreed.keyExchange); host key=\(agreed.hostKeyAlgorithm); cipher=\(agreed.cipherOut)")
            return connection
        } catch {
            link.close(polite: false)
            throw error
        }
    }

    /// Asks the user about a key that is new or has changed. Always throws: to stop, or to connect again.
    private func decide(_ key: HostKey, saved: HostKey?, endpoint: Endpoint) throws {
        if let saved {
            log(.critical, "Host key", "서버 호스트 키가 변경되었습니다: \(endpoint)", "The server host key has changed: \(endpoint)",
                "trusted=\(saved.type) \(saved.fingerprint)\npresented=\(key.type) \(key.fingerprint)")
            guard let reason = Self.askUser(job, { [questions] in await questions.replace(saved, key, endpoint) }) ?? nil else {
                log(.warning, "Host key", "호스트 키 변경을 승인하지 않아 연결을 취소했습니다.",
                    "The connection was cancelled because host-key rotation was not approved.")
                throw ConnectionFailure.hostKeyChanged(endpoint: endpoint.description, saved: saved.fingerprint, presented: key.fingerprint)
            }
            do { try knownHosts.rotate(endpoint, from: saved, to: key, reason: reason) } catch { throw ConnectionFailure.knownHosts(error.localizedDescription) }
            log(.warning, "Host key", "사용자가 기존 키와 새 키를 확인해 저장된 호스트 키를 교체했습니다. 새 연결로 다시 시도합니다.",
                "The user verified the old and new keys and rotated the saved host key. Retrying with a fresh connection.")
            throw Again(endpoint: endpoint)
        }
        log(.warning, "Host key", "처음 보는 서버 호스트 키입니다: \(endpoint)", "The server presented an unknown host key: \(endpoint)",
            "algorithm=\(key.type); fingerprint=\(key.fingerprint)")
        switch Self.askUser(job, { [questions] in await questions.trust(key, endpoint) }) ?? .cancel {
        case .cancel:
            log(.warning, "Host key", "사용자가 서버 호스트 키를 신뢰하지 않아 연결을 취소했습니다.",
                "The connection was cancelled because the server host key was not trusted.")
            throw job.isCancelled ? ConnectionFailure.cancelled : .hostKeyRefused
        case .once:
            log(.information, "Host key", "서버 호스트 키를 이번 연결에서만 신뢰합니다. 새 연결로 다시 시도합니다.",
                "The server host key is trusted for this connection only. Retrying with a fresh connection.")
            throw Again(once: key, endpoint: endpoint)
        case .save:
            do { try knownHosts.trust(key, for: endpoint) } catch { throw ConnectionFailure.knownHosts(error.localizedDescription) }
            log(.information, "Host key", "서버 호스트 키를 확인하고 저장했습니다. 새 연결로 다시 시도합니다.",
                "The server host key was verified and saved. Retrying with a fresh connection.")
            throw Again(endpoint: endpoint)
        }
    }

    /// Waits for an answer on this thread. Cancelling the job ends the wait with nil.
    private static func askUser<Answer: Sendable>(_ job: SSHJob, _ question: @escaping @Sendable () async -> Answer) -> Answer? {
        let box = AnswerBox<Answer>()
        let task = Task { box.set(await question()) }
        while true {
            if let answer = box.wait(seconds: 0.1) { return answer }
            if job.isCancelled {
                task.cancel()
                return nil
            }
        }
    }
}

private final class AnswerBox<Answer>: @unchecked Sendable {
    private let ready = DispatchSemaphore(value: 0)
    private let lock = NSLock()
    private var answer: Answer?

    func set(_ answer: Answer) {
        lock.withLock { self.answer = answer }
        ready.signal()
    }

    func wait(seconds: Double) -> Answer? {
        guard ready.wait(timeout: .now() + seconds) == .success else { return nil }
        return lock.withLock { answer }
    }
}
