import Darwin
import Foundation

enum ConnectionFailure: LocalizedError, Equatable {
    case unknownHost(String)
    case unreachable(String)
    case timedOut
    case lost
    case cancelled
    case hostKeyChanged(endpoint: String, saved: String, presented: String)
    case hostKeyRefused
    case knownHosts(String)
    case keyFile
    case puttyKey
    case agent
    case rejected
    case methodUnavailable(String)
    case shell
    case jumpHost(String)
    case ssh(String)

    var errorDescription: String? {
        switch self {
        case .unknownHost(let host): String(localized: "The server name \(host) was not found.")
        case .unreachable(let reason): String(localized: "The server could not be reached: \(reason)")
        case .timedOut: String(localized: "The server did not answer in time.")
        case .lost: String(localized: "The connection was lost.")
        case .cancelled: String(localized: "The connection was cancelled.")
        case .hostKeyChanged(let endpoint, let saved, let presented): String(localized: """
            The host key of \(endpoint) has changed, so the connection was blocked. Another server may be \
            answering in its place. Saved: \(saved). Presented: \(presented). If the change is expected, \
            remove the saved key in Known Hosts and connect again.
            """)
        case .hostKeyRefused: String(localized: "The host key was not trusted.")
        case .knownHosts(let reason): String(localized: "The saved host keys could not be used: \(reason)")
        case .keyFile: String(localized: "The private key could not be read. Check the file and its passphrase.")
        case .puttyKey: String(localized: """
            Keys in the PPK format are not supported yet. Convert the key to the OpenSSH format first.
            """)
        case .agent: String(localized: "The SSH agent has no usable key. Add one with ssh-add.")
        case .rejected: String(localized: "The server rejected the sign-in.")
        case .methodUnavailable(let offered): String(localized: "The server does not accept this sign-in method. It offers: \(offered)")
        case .shell: String(localized: "The server did not open a terminal.")
        case .jumpHost(let reason): String(localized: "Jump host: \(reason)")
        case .ssh(let reason): String(localized: "The SSH connection failed: \(reason)")
        }
    }
}

/// Wakes a thread that waits in poll.
final class Wake: @unchecked Sendable {
    let reader: Int32
    private let writer: Int32
    private let lock = NSLock()
    private var finished = false

    init() {
        var ends: [Int32] = [-1, -1]
        pipe(&ends)
        reader = ends[0]
        writer = ends[1]
        for end in ends {
            _ = fcntl(end, F_SETFD, FD_CLOEXEC)
            _ = fcntl(end, F_SETFL, O_NONBLOCK)
        }
    }

    deinit { finish() }

    // Only the connection thread retires the pipe after its last poll. A late
    // resize or close must never write to a recycled descriptor.
    func finish() {
        lock.withLock {
            guard !finished else { return }
            finished = true
            close(writer)
            close(reader)
        }
    }

    // A full pipe already wakes the reader, so a refused byte does not matter.
    func signal() {
        lock.withLock {
            guard !finished else { return }
            _ = withUnsafeBytes(of: UInt8(1)) { write(writer, $0.baseAddress!, 1) }
        }
    }

    func drain() {
        var buffer = [UInt8](repeating: 0, count: 256)
        while read(reader, &buffer, buffer.count) > 0 {}
    }
}

enum NetworkSocket {
    /// Opens a non-blocking TCP connection, trying each address of the name in turn.
    static func connect(
        to endpoint: Endpoint, until deadline: Date, wake: Wake, isCancelled: () -> Bool
    ) throws -> Int32 {
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        hints.ai_flags = AI_ADDRCONFIG | AI_NUMERICSERV
        var list: UnsafeMutablePointer<addrinfo>?
        guard getaddrinfo(endpoint.host, String(endpoint.port), &hints, &list) == 0, let first = list else {
            throw ConnectionFailure.unknownHost(endpoint.host)
        }
        defer { freeaddrinfo(first) }

        var reason = ""
        for address in sequence(first: first, next: { $0.pointee.ai_next }) {
            if isCancelled() { throw ConnectionFailure.cancelled }
            let descriptor = socket(address.pointee.ai_family, SOCK_STREAM, 0)
            guard descriptor >= 0 else { continue }
            configure(descriptor)
            var on: Int32 = 1
            setsockopt(descriptor, IPPROTO_TCP, TCP_NODELAY, &on, socklen_t(MemoryLayout<Int32>.size))
            var failure: Int32 = 0
            if Darwin.connect(descriptor, address.pointee.ai_addr, address.pointee.ai_addrlen) != 0 { failure = errno }
            while failure == EINPROGRESS {
                var waiting = [pollfd(fd: descriptor, events: Int16(POLLOUT), revents: 0),
                               pollfd(fd: wake.reader, events: Int16(POLLIN), revents: 0)]
                poll(&waiting, 2, milliseconds(until: deadline))
                wake.drain()
                if isCancelled() || deadline <= Date() {
                    close(descriptor)
                    throw isCancelled() ? ConnectionFailure.cancelled : ConnectionFailure.timedOut
                }
                guard waiting[0].revents != 0 else { continue }
                var length = socklen_t(MemoryLayout<Int32>.size)
                getsockopt(descriptor, SOL_SOCKET, SO_ERROR, &failure, &length)
            }
            if failure == 0 { return descriptor }
            reason = String(cString: strerror(failure))
            close(descriptor)
        }
        throw ConnectionFailure.unreachable(reason)
    }

    static func configure(_ descriptor: Int32) {
        _ = fcntl(descriptor, F_SETFD, FD_CLOEXEC)
        _ = fcntl(descriptor, F_SETFL, fcntl(descriptor, F_GETFL) | O_NONBLOCK)
        // A write after the other side has gone must fail, not end the app.
        var on: Int32 = 1
        setsockopt(descriptor, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
    }

    static func milliseconds(until deadline: Date) -> Int32 {
        Int32(min(max(deadline.timeIntervalSinceNow * 1000, 0) + 1, 3_600_000))
    }
}
