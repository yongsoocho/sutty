import Darwin
import Foundation

/// Wakes a thread that waits in poll.
final class Wake: @unchecked Sendable {
    let reader: Int32
    private let writer: Int32
    private let lock = NSLock()
    private var finished = false

    /// Without a pipe, because this process may open no more files, there is nothing to wait for: see `patience`.
    init(open: (UnsafeMutablePointer<Int32>) -> Int32 = { pipe($0) }) {
        var ends: [Int32] = [-1, -1]
        if open(&ends) != 0 { ends = [-1, -1] }
        reader = ends[0]
        writer = ends[1]
        for end in ends {
            _ = fcntl(end, F_SETFD, FD_CLOEXEC)
            _ = fcntl(end, F_SETFL, O_NONBLOCK)
        }
    }

    deinit { finish() }

    /// How long to wait at most. Whoever cannot be woken looks again by itself.
    func patience(_ deadline: Date) -> Date { reader < 0 ? min(deadline, Date(timeIntervalSinceNow: 0.2)) : deadline }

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

        var reason = ConnectionFailure.unreachable(endpoint.description)
        let addresses = Array(sequence(first: first, next: { $0.pointee.ai_next }))
        for (index, address) in addresses.enumerated() {
            if isCancelled() { throw ConnectionFailure.cancelled }
            // An address that never answers, such as a filtered IPv6 one, leaves time for the others.
            let limit = Date(timeIntervalSinceNow: max(0, deadline.timeIntervalSinceNow) / Double(addresses.count - index))
            let descriptor = socket(address.pointee.ai_family, SOCK_STREAM, 0)
            guard descriptor >= 0 else { continue }
            configure(descriptor)
            var on: Int32 = 1
            setsockopt(descriptor, IPPROTO_TCP, TCP_NODELAY, &on, socklen_t(MemoryLayout<Int32>.size))
            // As long as `ssh` waits with three keep-alives of 30 seconds. macOS alone goes on for many minutes.
            var patience: Int32 = 90
            setsockopt(descriptor, IPPROTO_TCP, TCP_RXT_CONNDROPTIME, &patience, socklen_t(MemoryLayout<Int32>.size))
            var failure: Int32 = 0
            if Darwin.connect(descriptor, address.pointee.ai_addr, address.pointee.ai_addrlen) != 0 { failure = errno }
            while failure == EINPROGRESS {
                var waiting = [pollfd(fd: descriptor, events: Int16(POLLOUT), revents: 0),
                               pollfd(fd: wake.reader, events: Int16(POLLIN), revents: 0)]
                poll(&waiting, 2, milliseconds(until: wake.patience(limit)))
                wake.drain()
                if isCancelled() {
                    close(descriptor)
                    throw ConnectionFailure.cancelled
                }
                guard waiting[0].revents != 0 else {
                    if limit <= Date() { failure = ETIMEDOUT }
                    continue
                }
                var length = socklen_t(MemoryLayout<Int32>.size)
                getsockopt(descriptor, SOL_SOCKET, SO_ERROR, &failure, &length)
            }
            if failure == 0 { return descriptor }
            reason = failure == ECONNREFUSED ? .refused : failure == ETIMEDOUT ? .timedOut : .unreachable(String(cString: strerror(failure)))
            close(descriptor)
        }
        throw reason
    }

    /// A listening TCP socket. Only 127.0.0.1 and ::1 keep it on this Mac.
    static func listen(host: String, port: Int) throws -> Int32 {
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        hints.ai_flags = AI_PASSIVE | AI_NUMERICSERV
        var list: UnsafeMutablePointer<addrinfo>?
        let name = host == "*" || host.isEmpty ? nil : host
        guard getaddrinfo(name, String(port), &hints, &list) == 0, let first = list else { throw ConnectionFailure.tunnel(host) }
        defer { freeaddrinfo(first) }
        var reason = ""
        for address in sequence(first: first, next: { $0.pointee.ai_next }) {
            let descriptor = socket(address.pointee.ai_family, SOCK_STREAM, 0)
            guard descriptor >= 0 else { continue }
            configure(descriptor)
            var on: Int32 = 1
            setsockopt(descriptor, SOL_SOCKET, SO_REUSEADDR, &on, socklen_t(MemoryLayout<Int32>.size))
            if Darwin.bind(descriptor, address.pointee.ai_addr, address.pointee.ai_addrlen) == 0, Darwin.listen(descriptor, 64) == 0 {
                return descriptor
            }
            reason = String(cString: strerror(errno))
            close(descriptor)
        }
        throw ConnectionFailure.tunnel("\(host):\(port) \(reason)")
    }

    static func configure(_ descriptor: Int32) {
        _ = fcntl(descriptor, F_SETFD, FD_CLOEXEC)
        _ = fcntl(descriptor, F_SETFL, fcntl(descriptor, F_GETFL) | O_NONBLOCK)
        // A write after the other side has gone must fail, not end the app.
        var on: Int32 = 1
        setsockopt(descriptor, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
    }

    /// Has the system ask a silent peer for a sign of life. A firewall then does not forget an idle connection,
    /// and a peer that is gone is noticed after the third question. The other side's program sees nothing of it.
    static func keepAlive(_ descriptor: Int32, every seconds: Int) {
        guard seconds > 0 else { return }
        for (level, option, value) in [(SOL_SOCKET, SO_KEEPALIVE, 1), (IPPROTO_TCP, TCP_KEEPALIVE, seconds),
                                       (IPPROTO_TCP, TCP_KEEPINTVL, seconds), (IPPROTO_TCP, TCP_KEEPCNT, 3)] {
            var value = Int32(value)
            setsockopt(descriptor, level, option, &value, socklen_t(MemoryLayout<Int32>.size))
        }
    }

    static func milliseconds(until deadline: Date) -> Int32 {
        Int32(min(max(deadline.timeIntervalSinceNow * 1000, 0) + 1, 3_600_000))
    }
}
