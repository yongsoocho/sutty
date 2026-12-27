import CLibssh2
import Darwin
import Foundation

/// A shell on an SSH server, directly or through a jump host.
///
/// One thread owns every connection of the session, so nothing in libssh2 needs a lock. It
/// waits in a single poll for the sockets, for input to send and for a request to stop.
final class SSHShell: TerminalBackend, @unchecked Sendable {
    enum Event: Sendable {
        case opened
        case ended(TerminalEnd)
        case failed(ConnectionFailure)
    }

    static let connectLimit: TimeInterval = 15
    static let answerLimit: TimeInterval = 20
    private static let keepaliveSeconds: UInt32 = 30
    private static let chunksInFlight = 8

    private let knownHosts: KnownHosts
    private let questions: SSHQuestions
    private let onOutput: (ArraySlice<UInt8>) -> Void
    private let onEvent: (Event) -> Void
    private let wake = Wake()
    private let slots = DispatchSemaphore(value: SSHShell.chunksInFlight)
    private let finished = DispatchGroup()

    private let lock = NSLock()
    private var isClosing = false
    private var input: [UInt8] = []
    private var size: TerminalSize
    private var hasNewSize = false

    // Only the connection thread uses these.
    private var pending: SSHTarget?
    private var target: SSHLink?
    private var bridge: JumpBridge?

    init(
        _ target: SSHTarget, size: TerminalSize, knownHosts: KnownHosts = .shared, questions: SSHQuestions,
        onOutput: @escaping (ArraySlice<UInt8>) -> Void, onEvent: @escaping (Event) -> Void
    ) {
        pending = target
        self.size = size
        self.knownHosts = knownHosts
        self.questions = questions
        self.onOutput = onOutput
        self.onEvent = onEvent
        finished.enter()
        let thread = Thread { [self] in
            run()
            wake.finish()
            finished.leave()
        }
        thread.name = "Sutty SSH"
        thread.stackSize = 1024 * 1024
        thread.start()
    }

    func write(_ data: [UInt8]) {
        lock.withLock { input += data }
        wake.signal()
    }

    func resize(to size: TerminalSize) {
        lock.withLock {
            self.size = size
            hasNewSize = true
        }
        wake.signal()
    }

    func close() async {
        lock.withLock { isClosing = true }
        wake.signal()
        // Looking up a name cannot be interrupted. The thread then ends by itself a little later.
        await withCheckedContinuation { done in
            DispatchQueue.global().async { [finished] in
                _ = finished.wait(timeout: .now() + 3)
                done.resume()
            }
        }
    }

    private var isCancelled: Bool { lock.withLock { isClosing } }

    private func send(_ event: Event) {
        DispatchQueue.main.async { [self] in
            if !isCancelled { onEvent(event) }
        }
    }

    // MARK: - The connection thread

    // Keep credentials out of the long-running thread closure and serve loop.
    private func authenticate() throws {
        guard let request = pending else { throw ConnectionFailure.cancelled }
        pending = nil
        if let jump = request.jump {
            let first: SSHLink
            do { first = try connect(jump, socket: tcp(jump.endpoint)) } catch let failure as ConnectionFailure
                where failure != .cancelled { throw ConnectionFailure.jumpHost(failure.localizedDescription) }
            bridge = try JumpBridge(through: first, to: request.login.endpoint, by: soon())
            target = try connect(request.login, socket: bridge!.takeSocket())
        } else {
            target = try connect(request.login, socket: tcp(request.login.endpoint))
        }
    }

    private func run() {
        var isOpen = false
        do {
            try authenticate()
            let channel = try openShell(target!)
            isOpen = true
            send(.opened)
            send(.ended(try serve(target!, channel)))
        } catch {
            let failure = error as? ConnectionFailure ?? .ssh(error.localizedDescription)
            if isOpen { send(.ended(.lost(failure.localizedDescription))) } else { send(.failed(failure)) }
        }
        target?.close(polite: true)
        bridge?.close()
        target = nil
        bridge = nil
    }

    private func soon() -> Date { Date(timeIntervalSinceNow: Self.answerLimit) }

    private func tcp(_ endpoint: Endpoint) throws -> Int32 {
        try NetworkSocket.connect(to: endpoint, until: Date(timeIntervalSinceNow: Self.connectLimit), wake: wake) { isCancelled }
    }

    private func connect(_ login: SSHLogin, socket: Int32) throws -> SSHLink {
        let link = try SSHLink(login: login, socket: socket, wake: wake, cancelled: { [unowned self] in isCancelled },
                               wait: { [unowned self] in try wait(for: $0, until: $1) },
                               ask: { [unowned self] title, prompts in
                                   askUser { [questions] in await questions.answer(title, prompts) } ?? nil
                               })
        do {
            try link.open(by: soon(), knownHosts: knownHosts) { key, endpoint in
                askUser { [questions] in await questions.trust(key, endpoint) } ?? .cancel
            }
            try link.signIn(login.method, by: soon)
            libssh2_keepalive_config(link.session, 1, Self.keepaliveSeconds)
            return link
        } catch {
            link.close(polite: false)
            throw error
        }
    }

    /// Waits for an answer on this thread. Closing the session ends the wait with nil.
    private func askUser<Answer: Sendable>(_ question: @escaping @Sendable () async -> Answer) -> Answer? {
        let box = AnswerBox<Answer>()
        let task = Task { box.set(await question()) }
        while true {
            if let answer = box.wait(seconds: 0.1) { return answer }
            if isCancelled {
                task.cancel()
                return nil
            }
        }
    }

    /// Waits until something can go on, and moves what a jump host carries in the meantime.
    private func wait(for link: SSHLink?, until deadline: Date) throws {
        if isCancelled { throw ConnectionFailure.cancelled }
        if deadline <= Date() { throw ConnectionFailure.timedOut }
        if try bridge?.pump() == true { return }

        var waiting = [pollfd(fd: wake.reader, events: Int16(POLLIN), revents: 0)]
        if let link { waiting.append(pollfd(fd: link.socket, events: link.events, revents: 0)) }
        if let bridge { waiting += bridge.descriptors }
        poll(&waiting, nfds_t(waiting.count), NetworkSocket.milliseconds(until: deadline))
        if waiting[0].revents != 0 { wake.drain() }
        if isCancelled { throw ConnectionFailure.cancelled }
        _ = try bridge?.pump()
    }

    private func openShell(_ link: SSHLink) throws -> OpaquePointer {
        let deadline = soon()
        let channel = try link.openChannel(deadline) {
            libssh2_channel_open_ex(link.session, "session", 7, 2 * 1024 * 1024, 32768, nil, 0)
        }
        let size = lock.withLock {
            hasNewSize = false
            return self.size
        }
        let name = "xterm-256color"
        let terminal = try link.finish(by: deadline) {
            libssh2_channel_request_pty_ex(channel, name, UInt32(name.utf8.count), nil, 0, Int32(size.columns), Int32(size.rows), 0, 0)
        }
        let shell = terminal == 0 ? try link.finish(by: deadline) { libssh2_channel_process_startup(channel, "shell", 5, nil, 0) } : terminal
        guard shell == 0 else { throw ConnectionFailure.shell }
        return channel
    }

    private func serve(_ link: SSHLink, _ channel: OpaquePointer) throws -> TerminalEnd {
        var buffer = [CChar](repeating: 0, count: 32 * 1024)
        var unsent: ArraySlice<UInt8> = []
        while true {
            var isBusy = false

            let count = libssh2_channel_read_ex(channel, 0, &buffer, buffer.count)
            if count > 0 {
                deliver(buffer[..<count].map { UInt8(bitPattern: $0) })
                isBusy = true
            } else if count < 0, count != Int(LIBSSH2_ERROR_EAGAIN) {
                throw link.failure()
            } else if libssh2_channel_eof(channel) != 0 {
                return .exited(exitStatus(link, channel))
            }

            if unsent.isEmpty {
                unsent = lock.withLock {
                    defer { input = [] }
                    return input[...]
                }
            }
            if !unsent.isEmpty {
                let written = unsent.withUnsafeBytes {
                    libssh2_channel_write_ex(channel, 0, $0.baseAddress!.assumingMemoryBound(to: CChar.self), $0.count)
                }
                if written > 0 {
                    unsent = unsent.dropFirst(written)
                    isBusy = true
                } else if written < 0, written != Int(LIBSSH2_ERROR_EAGAIN) {
                    throw link.failure()
                }
            }

            let changed: TerminalSize? = lock.withLock {
                defer { hasNewSize = false }
                return hasNewSize ? size : nil
            }
            if let changed {
                try link.finish(by: soon()) {
                    libssh2_channel_request_pty_size_ex(channel, Int32(changed.columns), Int32(changed.rows), 0, 0)
                }
            }

            if isBusy {
                if isCancelled { throw ConnectionFailure.cancelled }
                _ = try bridge?.pump()
                continue
            }
            var seconds: Int32 = 0
            guard libssh2_keepalive_send(link.session, &seconds) == 0 || libssh2_session_last_errno(link.session) == LIBSSH2_ERROR_EAGAIN
            else { throw link.failure() }
            // The next keepalive is the only thing with a time here, so it is no error when it passes.
            do { try wait(for: link, until: Date(timeIntervalSinceNow: Double(max(seconds, 1)))) } catch ConnectionFailure.timedOut {}
        }
    }

    private func exitStatus(_ link: SSHLink, _ channel: OpaquePointer) -> Int32? {
        // The status can arrive just after the end of the output.
        let closed = try? link.finish(by: Date(timeIntervalSinceNow: 1)) { libssh2_channel_close(channel) }
        guard closed == 0, (try? link.finish(by: Date(timeIntervalSinceNow: 1)) { libssh2_channel_wait_closed(channel) }) != nil
        else { return nil }
        return libssh2_channel_get_exit_status(channel)
    }

    private func deliver(_ chunk: [UInt8]) {
        slots.wait()
        DispatchQueue.main.async { [self] in
            if !isCancelled { onOutput(chunk[...]) }
            slots.signal()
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

/// Carries a second SSH connection inside a channel of the first one. The second connection
/// uses one end of a local socket pair; this copies between the other end and the channel.
private final class JumpBridge {
    private let link: SSHLink
    private let channel: OpaquePointer
    private let near: Int32
    private var far: Int32
    private var toServer: ArraySlice<UInt8> = []
    private var fromServer: ArraySlice<UInt8> = []
    private var isOver = false

    init(through link: SSHLink, to endpoint: Endpoint, by deadline: Date) throws {
        self.link = link
        var ends: [Int32] = [-1, -1]
        guard socketpair(AF_UNIX, SOCK_STREAM, 0, &ends) == 0 else {
            link.close(polite: true)
            throw ConnectionFailure.ssh(String(cString: strerror(errno)))
        }
        ends.forEach(NetworkSocket.configure)
        near = ends[0]
        far = ends[1]
        do {
            channel = try link.openChannel(deadline) {
                libssh2_channel_direct_tcpip_ex(link.session, endpoint.host, Int32(endpoint.port), "127.0.0.1", 0)
            }
        } catch {
            ends.forEach { Darwin.close($0) }
            link.close(polite: true)
            if case ConnectionFailure.ssh(let reason) = error { throw ConnectionFailure.unreachable(reason) }
            throw error
        }
    }

    /// The end for the second connection, which then owns it.
    func takeSocket() -> Int32 {
        defer { far = -1 }
        return far
    }

    var descriptors: [pollfd] {
        // Data that cannot be passed on yet must not wake the poll again and again.
        let events = fromServer.isEmpty ? link.events : link.events & ~Int16(POLLIN)
        var local: Int16 = 0
        if toServer.isEmpty { local |= Int16(POLLIN) }
        if !fromServer.isEmpty { local |= Int16(POLLOUT) }
        return [pollfd(fd: link.socket, events: events, revents: 0), pollfd(fd: isOver ? -1 : near, events: local, revents: 0)]
    }

    /// Copies what is ready. True if anything moved.
    func pump() throws -> Bool {
        guard !isOver else { return false }
        var moved = false
        var buffer = [UInt8](repeating: 0, count: 32 * 1024)

        if toServer.isEmpty {
            let count = read(near, &buffer, buffer.count)
            if count > 0 { toServer = buffer[..<count] }
        }
        while !toServer.isEmpty {
            let count = toServer.withUnsafeBytes {
                libssh2_channel_write_ex(channel, 0, $0.baseAddress!.assumingMemoryBound(to: CChar.self), $0.count)
            }
            if count <= 0 {
                if count != Int(LIBSSH2_ERROR_EAGAIN) { end() }
                break
            }
            toServer = toServer.dropFirst(count)
            moved = true
        }

        while !isOver, fromServer.isEmpty {
            let count = buffer.withUnsafeMutableBytes {
                libssh2_channel_read_ex(channel, 0, $0.baseAddress!.assumingMemoryBound(to: CChar.self), $0.count)
            }
            if count > 0 {
                fromServer = buffer[..<count]
                moved = true
            } else {
                if count != Int(LIBSSH2_ERROR_EAGAIN), count < 0 || libssh2_channel_eof(channel) != 0 { end() }
                break
            }
            while !fromServer.isEmpty {
                let written = fromServer.withUnsafeBytes { write(near, $0.baseAddress!, $0.count) }
                if written <= 0 { break }
                fromServer = fromServer.dropFirst(written)
            }
        }
        while !fromServer.isEmpty {
            let written = fromServer.withUnsafeBytes { write(near, $0.baseAddress!, $0.count) }
            if written <= 0 { break }
            fromServer = fromServer.dropFirst(written)
            moved = true
        }
        var seconds: Int32 = 0
        libssh2_keepalive_send(link.session, &seconds)
        return moved
    }

    /// The jump host has gone. The second connection sees the end of its socket.
    private func end() {
        isOver = true
        shutdown(near, SHUT_RDWR)
    }

    func close() {
        if far >= 0 { Darwin.close(far) }
        link.close(polite: true)
        Darwin.close(near)
    }
}
