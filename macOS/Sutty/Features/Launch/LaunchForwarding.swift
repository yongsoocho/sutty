import Darwin
import Foundation

/// Lets the second Sutty process hand its request to the window that is already open. The process
/// then waits until its tab closes and ends with the result, as programs that start it expect.
final class LaunchHost: @unchecked Sendable {
    /// Starts a window that only serves other processes and closes when it has nothing to do.
    static let argument = "--window-host"

    struct Message: Codable, Equatable {
        var arguments: [String]
        var folder: String
        var isValid: Bool { arguments.count <= 64 && arguments.allSatisfy { $0.utf8.count <= 16_384 } && folder.utf8.count <= 4_096 }
    }

    enum Reply: UInt8 { case refused, accepted, closing }

    /// - Parameter accept: Call this before any work. It returns false if the caller has gone.
    typealias Handler = @Sendable (_ message: Message, _ accept: @escaping @Sendable () -> Bool) async -> (Reply, Int32)

    private let lock: Int32
    private var listener: Int32 = -1
    private let path: String
    private let serving = DispatchGroup()

    /// Nil if another process has the window.
    init?(folder: URL = AppFolder.url) {
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        path = Self.socketPath(folder)
        lock = open(folder.appendingPathComponent("window.lock").path, O_CREAT | O_RDWR | O_CLOEXEC, 0o600)
        guard lock >= 0 else { return nil }
        // Someone who only looks holds the lock for a moment.
        for _ in 0..<5 {
            if flock(lock, LOCK_EX | LOCK_NB) == 0 { return }
            usleep(20_000)
        }
        close(lock)
        return nil
    }

    static func socketPath(_ folder: URL) -> String { folder.appendingPathComponent("window.sock").path }

    static func exists(in folder: URL = AppFolder.url) -> Bool {
        let file = open(folder.appendingPathComponent("window.lock").path, O_RDWR | O_CLOEXEC)
        guard file >= 0 else { return false }
        defer { close(file) }
        return flock(file, LOCK_SH | LOCK_NB) != 0
    }

    private static func withAddress<Result>(_ path: String, _ body: (UnsafePointer<sockaddr>, socklen_t) -> Result) -> Result? {
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8) + [0]
        guard bytes.count <= MemoryLayout.size(ofValue: address.sun_path) else { return nil }
        withUnsafeMutableBytes(of: &address.sun_path) { $0.copyBytes(from: bytes) }
        return withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { body($0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
    }

    private static func makeSocket() -> Int32 {
        let descriptor = socket(AF_UNIX, SOCK_STREAM, 0)
        guard descriptor >= 0 else { return -1 }
        prepare(descriptor)
        return descriptor
    }

    private static func prepare(_ descriptor: Int32) {
        var on: Int32 = 1
        setsockopt(descriptor, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        _ = fcntl(descriptor, F_SETFD, FD_CLOEXEC)
    }

    private static func limit(_ descriptor: Int32, _ option: Int32, _ seconds: Int) {
        var time = timeval(tv_sec: seconds, tv_usec: 0)
        setsockopt(descriptor, SOL_SOCKET, option, &time, socklen_t(MemoryLayout<timeval>.size))
    }

    private static func write(_ data: [UInt8], to descriptor: Int32) -> Bool {
        var sent = 0
        while sent < data.count {
            let count = data[sent...].withUnsafeBytes { Darwin.write(descriptor, $0.baseAddress, $0.count) }
            if count < 0, errno == EINTR { continue }
            guard count > 0 else { return false }
            sent += count
        }
        return true
    }

    private static func read(_ count: Int, from descriptor: Int32) -> [UInt8]? {
        var data = [UInt8](repeating: 0, count: count), received = 0
        while received < count {
            let part = data[received...].withUnsafeMutableBytes { Darwin.read(descriptor, $0.baseAddress, $0.count) }
            if part < 0, errno == EINTR { continue }
            guard part > 0 else { return nil }
            received += part
        }
        return data
    }

    // MARK: The window

    func listen(_ handler: @escaping Handler) {
        let descriptor = Self.makeSocket()
        guard descriptor >= 0 else { return }
        // Left over from a process that ended without cleaning up. The lock says it is ours now.
        unlink(path)
        guard Self.withAddress(path, { bind(descriptor, $0, $1) }) == 0, chmod(path, 0o600) == 0, Darwin.listen(descriptor, 16) == 0 else {
            close(descriptor)
            return
        }
        listener = descriptor
        let thread = Thread { [weak self] in
            while true {
                let client = accept(descriptor, nil, nil)
                if client < 0 {
                    if errno == EINTR || errno == ECONNABORTED { continue }
                    return
                }
                guard let self else { return void(close(client)) }
                Self.prepare(client)
                var user = uid_t.max, group = gid_t.max
                guard getpeereid(client, &user, &group) == 0, user == getuid() else {
                    close(client)
                    continue
                }
                serving.enter()
                DispatchQueue.global().async { [self] in
                    guard let message = Self.receive(client) else { return self.finish(client, [Reply.refused.rawValue]) }
                    Task {
                        let (reply, code) = await handler(message) { Self.write([Reply.accepted.rawValue], to: client) }
                        self.finish(client, reply == .accepted ? withUnsafeBytes(of: code.littleEndian, Array.init) : [reply.rawValue])
                    }
                }
            }
        }
        thread.name = "Sutty launch requests"
        thread.start()
    }

    private static func receive(_ client: Int32) -> Message? {
        limit(client, SO_RCVTIMEO, 5)
        guard let header = read(4, from: client) else { return nil }
        let count = header.withUnsafeBytes { Int(UInt32(littleEndian: $0.loadUnaligned(as: UInt32.self))) }
        guard (2...2_097_152).contains(count), let body = read(count, from: client),
              let message = try? JSONDecoder().decode(Message.self, from: Data(body)), message.isValid else { return nil }
        return message
    }

    private func finish(_ client: Int32, _ data: [UInt8]) {
        _ = Self.write(data, to: client)
        close(client)
        serving.leave()
    }

    /// Gives waiting processes their results before this one ends.
    func stop() {
        if listener >= 0 { close(listener) }
        listener = -1
        unlink(path)
        _ = serving.wait(timeout: .now() + 2)
        flock(lock, LOCK_UN)
    }

    // MARK: The other process

    /// Nil if no window takes the request. This process then opens its own.
    static func forward(_ arguments: [String], folder: URL = AppFolder.url, startHost: () -> Bool) -> Int32? {
        let message = Message(arguments: arguments, folder: FileManager.default.currentDirectoryPath)
        guard message.isValid, let body = try? JSONEncoder().encode(message) else { return nil }
        for _ in 0..<3 {
            if !exists(in: folder), !startHost() { return nil }
            switch send(body, folder) {
            case .done(let code): return code
            case .refused: return nil
            case .busy: break
            }
            // The window is closing. A new one can open once it has gone.
            let deadline = Date.now + 15
            while exists(in: folder), Date.now < deadline { usleep(100_000) }
        }
        return nil
    }

    private enum Outcome { case done(Int32), refused, busy }

    private static func send(_ body: Data, _ folder: URL) -> Outcome {
        let deadline = Date.now + 20
        var server: Int32
        while true {
            server = makeSocket()
            guard server >= 0 else { return .refused }
            guard let result = withAddress(socketPath(folder), { connect(server, $0, $1) }) else {
                close(server)
                return .refused
            }
            if result == 0 { break }
            close(server)
            guard Date.now < deadline else { return .busy }
            usleep(100_000)
        }
        defer { close(server) }
        guard write(withUnsafeBytes(of: UInt32(body.count).littleEndian, Array.init) + body, to: server) else { return .busy }
        limit(server, SO_RCVTIMEO, 30)
        guard let status = read(1, from: server).flatMap({ Reply(rawValue: $0[0]) }), status != .closing else { return .busy }
        guard status == .accepted else { return .refused }
        limit(server, SO_RCVTIMEO, 0)
        // Without a result the window has ended in the middle.
        guard let code = read(4, from: server) else { return .done(LaunchRun.Exit.cancelled.rawValue) }
        return .done(code.withUnsafeBytes { Int32(littleEndian: $0.loadUnaligned(as: Int32.self)) })
    }

    /// Opens Sutty as an app of its own, so that ending the calling program does not end the window.
    static func startWindow() -> Bool {
        let data = ProcessInfo.processInfo.environment["SUTTY_DATA"]
        let bundle = Bundle.main.bundlePath
        if bundle.hasSuffix(".app") {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
            process.arguments = ["-n"] + (data.map { ["--env", "SUTTY_DATA=\($0)"] } ?? []) + [bundle, "--args", argument]
            do { try process.run() } catch { return false }
            process.waitUntilExit()
            return process.terminationStatus == 0
        }
        guard let program = Bundle.main.executablePath else { return false }
        var attributes: posix_spawnattr_t?, actions: posix_spawn_file_actions_t?
        posix_spawnattr_init(&attributes)
        posix_spawn_file_actions_init(&actions)
        defer {
            posix_spawnattr_destroy(&attributes)
            posix_spawn_file_actions_destroy(&actions)
        }
        posix_spawnattr_setflags(&attributes, Int16(POSIX_SPAWN_SETSID | POSIX_SPAWN_CLOEXEC_DEFAULT))
        for descriptor: Int32 in 0...2 { posix_spawn_file_actions_addopen(&actions, descriptor, "/dev/null", O_RDWR, 0) }
        var words: [UnsafeMutablePointer<CChar>?] = [strdup(program), strdup(argument), nil]
        defer { words.forEach { free($0) } }
        var child: pid_t = 0
        return posix_spawn(&child, program, &actions, &attributes, &words, environ) == 0
    }
}

private func void(_ value: some Any) {}
