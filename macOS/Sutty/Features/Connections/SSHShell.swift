import CLibssh2
import Darwin
import Foundation

/// An interactive shell on a connection.
final class SSHShell: TerminalBackend, @unchecked Sendable {
    enum Event: Sendable {
        case opened
        case ended(TerminalEnd)
        case failed(ConnectionFailure)
    }

    private static let chunksInFlight = 8

    private let connection: SSHConnection
    private let onOutput: (ArraySlice<UInt8>) -> Void
    private let onEvent: (Event) -> Void
    private let job = SSHJob()
    private let slots = DispatchSemaphore(value: SSHShell.chunksInFlight)
    private let finished = DispatchGroup()

    private let lock = NSLock()
    private var input: [UInt8] = []
    private var size: TerminalSize
    private var hasNewSize = false
    private let erase: UInt8
    private let isUTF8: Bool

    /// - Parameters:
    ///   - erase: What Backspace sends.
    ///   - isUTF8: Whether the text of the server is UTF-8. This cannot be changed once the shell runs.
    init(
        _ connection: SSHConnection, size: TerminalSize, erase: UInt8 = 0x7F, isUTF8: Bool = true,
        onOutput: @escaping (ArraySlice<UInt8>) -> Void, onEvent: @escaping (Event) -> Void
    ) {
        (self.connection, self.size, self.erase, self.isUTF8, self.onOutput, self.onEvent) = (connection, size, erase, isUTF8, onOutput, onEvent)
        finished.enter()
        connection.start(job, name: "Sutty SSH shell") { [self] _ in
            run()
            finished.leave()
        }
    }

    func write(_ data: [UInt8]) {
        lock.withLock { input += data }
        job.wake.signal()
    }

    func resize(to size: TerminalSize) {
        lock.withLock {
            self.size = size
            hasNewSize = true
        }
        job.wake.signal()
    }

    func close() async {
        job.cancel()
        await withCheckedContinuation { done in
            DispatchQueue.global().async { [finished] in
                _ = finished.wait(timeout: .now() + 3)
                done.resume()
            }
        }
    }

    private func send(_ event: Event) {
        DispatchQueue.main.async { [self] in
            if !job.isCancelled { onEvent(event) }
        }
    }

    private func soon() -> Date { Date(timeIntervalSinceNow: SSHConnection.answerLimit) }

    private func run() {
        let channel: OpaquePointer
        do { channel = try openShell() } catch {
            let failure = error as? ConnectionFailure ?? .shell
            return send(.failed(failure.stage == .handshake && failure != .lost && !failure.isCancelled ? .shell : failure))
        }
        connection.setProbe(channel)
        send(.opened)
        do { send(.ended(try serve(channel))) } catch {
            send(.ended(.lost((error as? ConnectionFailure ?? .lost).reason)))
        }
        connection.free(job, channel)
    }

    private func openShell() throws -> OpaquePointer {
        let deadline = soon()
        let channel = try connection.open(job, by: deadline) {
            libssh2_channel_open_ex($0, "session", 7, 2 * 1024 * 1024, 32768, nil, 0)
        }
        let size = lock.withLock {
            hasNewSize = false
            return self.size
        }
        let name = "xterm-256color"
        // At a plain prompt, as of `read` or a database client, the terminal of the server erases. Tell it which key does that
        // (VERASE), and whether the text is UTF-8 (IUTF8). Without that it removes only the last byte of a syllable in UTF-8. With it,
        // it takes several syllables in EUC-KR for one character and removes them all. RFC 4254, 8 and RFC 8160.
        let modes = [3, 0, 0, 0, erase, 42, 0, 0, 0, isUTF8 ? 1 : 0, 0].map { CChar(bitPattern: $0) }
        do {
            let terminal = try connection.request(job, by: deadline) { _ in
                libssh2_channel_request_pty_ex(channel, name, UInt32(name.utf8.count), modes, UInt32(modes.count),
                                               Int32(size.columns), Int32(size.rows), 0, 0)
            }
            guard terminal == 0, try connection.request(job, by: deadline, { _ in libssh2_channel_process_startup(channel, "shell", 5, nil, 0) }) == 0 else {
                throw ConnectionFailure.shell
            }
            return channel
        } catch {
            connection.free(job, channel)
            throw error
        }
    }

    private func serve(_ channel: OpaquePointer) throws -> TerminalEnd {
        var buffer = [CChar](repeating: 0, count: 32 * 1024)
        var unsent: ArraySlice<UInt8> = []
        while true {
            var isBusy = false
            let count = try connection.call(job) { _ in libssh2_channel_read_ex(channel, 0, &buffer, buffer.count) }
            if count > 0 {
                deliver(buffer[..<count].map { UInt8(bitPattern: $0) })
                isBusy = true
            } else if count < 0, count != Int(LIBSSH2_ERROR_EAGAIN) {
                throw ConnectionFailure.lost
            } else if try connection.call(job, { _ in libssh2_channel_eof(channel) }) != 0 {
                return .exited(exitStatus(channel))
            }

            if unsent.isEmpty {
                unsent = lock.withLock {
                    defer { input = [] }
                    return input[...]
                }
            }
            if !unsent.isEmpty {
                let written = try connection.call(job) { _ in
                    unsent.withUnsafeBytes { libssh2_channel_write_ex(channel, 0, $0.bindMemory(to: CChar.self).baseAddress, $0.count) }
                }
                if written > 0 {
                    unsent = unsent.dropFirst(written)
                    isBusy = true
                } else if written < 0, written != Int(LIBSSH2_ERROR_EAGAIN) {
                    throw ConnectionFailure.lost
                }
            }

            let changed: TerminalSize? = lock.withLock {
                defer { hasNewSize = false }
                return hasNewSize ? size : nil
            }
            if let changed {
                try connection.finish(job, by: soon()) { _ in
                    libssh2_channel_request_pty_size_ex(channel, Int32(changed.columns), Int32(changed.rows), 0, 0)
                }
            }
            if !isBusy { connection.pause(job, until: Date(timeIntervalSinceNow: 60)) }
        }
    }

    private func exitStatus(_ channel: OpaquePointer) -> Int32? {
        // The status can arrive just after the end of the output.
        let limit = Date(timeIntervalSinceNow: 1)
        guard (try? connection.finish(job, by: limit) { _ in libssh2_channel_close(channel) }) == 0,
              (try? connection.finish(job, by: limit) { _ in libssh2_channel_wait_closed(channel) }) != nil,
              connection.exitSignal(job, channel) == nil else { return nil }
        return connection.exitStatus(job, channel)
    }

    /// A flood of output waits here, so it cannot fill the memory while the screen draws.
    private func deliver(_ chunk: [UInt8]) {
        slots.wait()
        DispatchQueue.main.async { [self] in
            if !job.isCancelled { onOutput(chunk[...]) }
            slots.signal()
        }
    }
}

/// What a command printed and how it ended.
struct CommandResult: Equatable, Sendable {
    var output = ""
    var error = ""
    var status: Int32?
    var signal: String?
    var seconds = 0.0
    var isTruncated = false

    var combined: String {
        error.isEmpty ? output : output.isEmpty ? error : output + (output.hasSuffix("\n") ? "" : "\n") + error
    }
    var isSuccess: Bool { status == 0 && signal == nil }
}

extension SSHConnection {
    /// Runs one command without a terminal and input, and returns when it has ended. Cancelling the task closes its channel.
    /// - Parameter encoding: How the server reads the command and writes what comes of it.
    func execute(_ command: String, limit: Int = 4 * 1024 * 1024, encoding: TerminalEncoding = .utf8) async throws -> CommandResult {
        guard let sent = encoding.encode(Array(command.utf8)) else { throw InvalidValue(await encoding.refusal) }
        let job = SSHJob()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                start(job, name: "Sutty SSH command") { [self] job in
                    continuation.resume(with: Result { try run(job, sent, limit, encoding) })
                }
            }
        } onCancel: { job.cancel() }
    }

    private func run(_ job: SSHJob, _ command: [UInt8], _ limit: Int, _ encoding: TerminalEncoding) throws -> CommandResult {
        let started = Date()
        let soon = Date(timeIntervalSinceNow: Self.answerLimit)
        let channel = try open(job, by: soon) { libssh2_channel_open_ex($0, "session", 7, 2 * 1024 * 1024, 32768, nil, 0) }
        defer { free(job, channel) }
        let text = command.map { CChar(bitPattern: $0) }
        let begun = try request(job, by: soon) { _ in libssh2_channel_process_startup(channel, "exec", 4, text, UInt32(text.count)) }
        guard begun == 0 else { throw ConnectionFailure.ssh("exec (\(begun))") }
        // A program that reads its input, such as `cat`, would wait for ever.
        var hasSentEnd = false
        var streams = [Data(), Data()]
        var isTruncated = false
        var buffer = [CChar](repeating: 0, count: 32 * 1024)
        while true {
            var isBusy = false
            for index in 0...1 {
                let count = try call(job) { _ in libssh2_channel_read_ex(channel, Int32(index), &buffer, buffer.count) }
                guard count > 0 else { continue }
                isBusy = true
                let room = limit - streams[0].count - streams[1].count
                streams[index].append(contentsOf: buffer[..<min(count, max(0, room))].map { UInt8(bitPattern: $0) })
                if room < count { isTruncated = true }
            }
            if !hasSentEnd { hasSentEnd = try call(job) { _ in libssh2_channel_send_eof(channel) } != LIBSSH2_ERROR_EAGAIN }
            if isBusy { continue }
            if try call(job, { _ in libssh2_channel_eof(channel) }) != 0 { break }
            pause(job, until: Date(timeIntervalSinceNow: 60))
        }
        var result = CommandResult(output: encoding.decode(streams[0]), error: encoding.decode(streams[1]))
        let limit = Date(timeIntervalSinceNow: 2)
        if (try? finish(job, by: limit) { _ in libssh2_channel_close(channel) }) == 0,
           (try? finish(job, by: limit) { _ in libssh2_channel_wait_closed(channel) }) != nil {
            result.signal = exitSignal(job, channel)
            result.status = result.signal == nil ? exitStatus(job, channel) : nil
        }
        result.seconds = Date().timeIntervalSince(started)
        result.isTruncated = isTruncated
        return result
    }

    /// Nil if the server did not tell one, as when the program was killed. libssh2 gives 0 for that too.
    fileprivate func exitStatus(_ job: SSHJob, _ channel: OpaquePointer) -> Int32? {
        guard (try? call(job) { _ in libssh2_channel_has_exit_status(channel) }) == 1 else { return nil }
        return try? call(job) { _ in libssh2_channel_get_exit_status(channel) }
    }

    fileprivate func exitSignal(_ job: SSHJob, _ channel: OpaquePointer) -> String? {
        var name: String?
        _ = try? call(job) { session -> Int32 in
            var signal: UnsafeMutablePointer<CChar>?
            var length = 0
            libssh2_channel_get_exit_signal(channel, &signal, &length, nil, nil, nil, nil)
            if let signal {
                name = String(cString: signal)
                libssh2_free(session, signal)
            }
            return 0
        }
        return name
    }
}
