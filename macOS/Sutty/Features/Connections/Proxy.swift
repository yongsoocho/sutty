import Darwin
import Foundation

/// Reads and writes a non-blocking socket until a deadline.
struct SocketStream {
    let socket: Int32
    let job: SSHJob
    let deadline: Date

    private func wait(_ event: Int32) throws {
        if job.isCancelled { throw ConnectionFailure.cancelled }
        if deadline <= Date() { throw ConnectionFailure.timedOut }
        var waiting = [pollfd(fd: job.wake.reader, events: Int16(POLLIN), revents: 0), pollfd(fd: socket, events: Int16(event), revents: 0)]
        poll(&waiting, 2, NetworkSocket.milliseconds(until: deadline))
        if waiting[0].revents != 0 { job.wake.drain() }
    }

    func write(_ data: [UInt8]) throws {
        var rest = data[...]
        while !rest.isEmpty {
            let count = rest.withUnsafeBytes { Darwin.write(socket, $0.baseAddress!, $0.count) }
            if count > 0 { rest = rest.dropFirst(count); continue }
            guard count < 0, errno == EAGAIN || errno == EINTR else { throw ConnectionFailure.lost }
            try wait(POLLOUT)
        }
    }

    /// Exactly this many bytes, so that nothing of what follows is taken away.
    func read(_ count: Int) throws -> [UInt8] {
        var result: [UInt8] = []
        var buffer = [UInt8](repeating: 0, count: count)
        while result.count < count {
            let read = Darwin.read(socket, &buffer, count - result.count)
            if read > 0 { result += buffer[..<read]; continue }
            guard read < 0, errno == EAGAIN || errno == EINTR else { throw ConnectionFailure.lost }
            try wait(POLLIN)
        }
        return result
    }
}

/// Asks a proxy to open the way to the server.
struct ProxyHandshake {
    private let stream: SocketStream

    init(socket: Int32, job: SSHJob, deadline: Date) { stream = SocketStream(socket: socket, job: job, deadline: deadline) }

    func open(_ route: SSHRoute, to endpoint: Endpoint) throws {
        switch route {
        case .http(let proxy): try openHTTP(proxy, endpoint)
        case .socks4(let proxy): try openSocks4(proxy, endpoint)
        case .socks5(let proxy): try openSocks5(proxy, endpoint)
        default: break
        }
    }

    private func openHTTP(_ proxy: ProxyServer, _ endpoint: Endpoint) throws {
        guard !(proxy.user + proxy.password).hasControlCharacters else { throw ConnectionFailure.proxyRejected }
        var request = "CONNECT \(endpoint) HTTP/1.1\r\nHost: \(endpoint)\r\n"
        if !proxy.user.isEmpty {
            request += "Proxy-Authorization: Basic \(Data("\(proxy.user):\(proxy.password)".utf8).base64EncodedString())\r\n"
        }
        try stream.write(Array((request + "\r\n").utf8))
        var answer: [UInt8] = []
        while !answer.suffix(4).elementsEqual([13, 10, 13, 10]) {
            guard answer.count < 16_384 else { throw ConnectionFailure.proxy("HTTP") }
            answer += try stream.read(1)
        }
        let status = String(decoding: answer.prefix { $0 != 13 }, as: UTF8.self)
        let code = status.split(separator: " ").dropFirst().first.flatMap { Int($0) } ?? 0
        if code == 407 { throw ConnectionFailure.proxyRejected }
        guard (200..<300).contains(code) else { throw ConnectionFailure.proxy(ConnectionLog.clean(status, limit: 200)) }
    }

    private func port(_ endpoint: Endpoint) -> [UInt8] { [UInt8(endpoint.port >> 8), UInt8(endpoint.port & 0xFF)] }

    private func openSocks4(_ proxy: ProxyServer, _ endpoint: Endpoint) throws {
        var request: [UInt8] = [4, 1] + port(endpoint)
        let address = Self.address(endpoint.host)
        if let address, address.count == 4 {
            request += address + Array(proxy.user.utf8) + [0]
        } else if proxy.resolvesNames, address == nil {
            request += [0, 0, 0, 1] + Array(proxy.user.utf8) + [0] + Array(endpoint.host.utf8) + [0]
        } else {
            guard let address = try Self.resolve(endpoint.host).first(where: { $0.count == 4 }) else { throw ConnectionFailure.proxy("SOCKS4: IPv4") }
            request += address + Array(proxy.user.utf8) + [0]
        }
        try stream.write(request)
        let answer = try stream.read(8)
        if answer[1] == 92 || answer[1] == 93 { throw ConnectionFailure.proxyRejected }
        guard answer[0] == 0, answer[1] == 90 else { throw ConnectionFailure.proxy("SOCKS4 \(answer[1])") }
    }

    private func openSocks5(_ proxy: ProxyServer, _ endpoint: Endpoint) throws {
        let hasSignIn = !proxy.user.isEmpty
        try stream.write(hasSignIn ? [5, 2, 0, 2] : [5, 1, 0])
        let choice = try stream.read(2)
        guard choice[0] == 5 else { throw ConnectionFailure.proxy("SOCKS5") }
        switch choice[1] {
        case 0: break
        case 2 where hasSignIn:
            let (user, password) = (Array(proxy.user.utf8), Array(proxy.password.utf8))
            guard user.count <= 255, password.count <= 255 else { throw ConnectionFailure.proxyRejected }
            try stream.write([1, UInt8(user.count)] + user + [UInt8(password.count)] + password)
            guard try stream.read(2)[1] == 0 else { throw ConnectionFailure.proxyRejected }
        default: throw ConnectionFailure.proxyRejected
        }
        var request: [UInt8] = [5, 1, 0]
        var known = Self.address(endpoint.host)
        if known == nil, !proxy.resolvesNames { known = try Self.resolve(endpoint.host).first }
        if let address = known {
            request += [address.count == 4 ? 1 : 4] + address
        } else {
            request += [3, UInt8(endpoint.host.utf8.count)] + Array(endpoint.host.utf8)
        }
        try stream.write(request + port(endpoint))
        let answer = try stream.read(4)
        guard answer[0] == 5, answer[1] == 0 else {
            let reasons = ["", "general failure", "not allowed", "network unreachable", "host unreachable", "connection refused", "TTL expired",
                           "command not supported", "address type not supported"]
            throw ConnectionFailure.proxy("SOCKS5 " + (reasons.indices.contains(Int(answer[1])) ? reasons[Int(answer[1])] : "\(answer[1])"))
        }
        var length = answer[3] == 1 ? 4 : 16
        if answer[3] != 1, answer[3] != 4 { length = Int(try stream.read(1)[0]) }
        _ = try stream.read(length + 2)
    }

    static func address(_ host: String) -> [UInt8]? {
        var four = in_addr(), six = in6_addr()
        if inet_pton(AF_INET, host, &four) == 1 { return withUnsafeBytes(of: &four, Array.init) }
        if inet_pton(AF_INET6, host, &six) == 1 { return withUnsafeBytes(of: &six, Array.init) }
        return nil
    }

    private static func resolve(_ host: String) throws -> [[UInt8]] {
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        var list: UnsafeMutablePointer<addrinfo>?
        guard getaddrinfo(host, nil, &hints, &list) == 0, let first = list else { throw ConnectionFailure.unknownHost(host) }
        defer { freeaddrinfo(first) }
        return sequence(first: first, next: { $0.pointee.ai_next }).compactMap { item in
            switch item.pointee.ai_family {
            case AF_INET: item.pointee.ai_addr.withMemoryRebound(to: sockaddr_in.self, capacity: 1) { withUnsafeBytes(of: $0.pointee.sin_addr, Array.init) }
            case AF_INET6: item.pointee.ai_addr.withMemoryRebound(to: sockaddr_in6.self, capacity: 1) { withUnsafeBytes(of: $0.pointee.sin6_addr, Array.init) }
            default: nil
            }
        }
    }
}

/// The other side of SOCKS: a program on this Mac asks a dynamic tunnel for a server.
struct SocksServer {
    private let stream: SocketStream

    init(socket: Int32, job: SSHJob, deadline: Date) { stream = SocketStream(socket: socket, job: job, deadline: deadline) }

    func readRequest() throws -> (host: String, port: Int, reply: (Bool) throws -> Void) {
        switch try stream.read(1)[0] {
        case 5: return try readVersion5()
        case 4: return try readVersion4()
        default: throw ConnectionFailure.tunnel("SOCKS")
        }
    }

    private func readVersion5() throws -> (host: String, port: Int, reply: (Bool) throws -> Void) {
        let methods = try stream.read(Int(stream.read(1)[0]))
        guard methods.contains(0) else {
            try stream.write([5, 0xFF])
            throw ConnectionFailure.tunnel("SOCKS5")
        }
        try stream.write([5, 0])
        let head = try stream.read(4)
        let reply = { (isOpen: Bool) in try stream.write([5, isOpen ? 0 : 5, 0, 1, 0, 0, 0, 0, 0, 0]) }
        let host: String
        switch head[3] {
        case 1: host = try stream.read(4).map(String.init).joined(separator: ".")
        case 3: host = String(decoding: try stream.read(Int(stream.read(1)[0])), as: UTF8.self)
        case 4:
            var bytes = try stream.read(16)
            var text = [CChar](repeating: 0, count: Int(INET6_ADDRSTRLEN))
            inet_ntop(AF_INET6, &bytes, &text, socklen_t(text.count))
            host = String(cString: text)
        default: throw ConnectionFailure.tunnel("SOCKS5")
        }
        let port = try stream.read(2)
        guard head[1] == 1, !host.isEmpty, !host.hasControlCharacters else {
            try stream.write([5, 7, 0, 1, 0, 0, 0, 0, 0, 0])
            throw ConnectionFailure.tunnel("SOCKS5")
        }
        return (host, Int(port[0]) << 8 | Int(port[1]), reply)
    }

    private func readVersion4() throws -> (host: String, port: Int, reply: (Bool) throws -> Void) {
        func text() throws -> String {
            var bytes: [UInt8] = []
            while true {
                let byte = try stream.read(1)[0]
                if byte == 0 { return String(decoding: bytes, as: UTF8.self) }
                guard bytes.count < 255 else { throw ConnectionFailure.tunnel("SOCKS4") }
                bytes.append(byte)
            }
        }
        let head = try stream.read(7)
        let address = Array(head[3..<7])
        _ = try text()
        let isName = address[0] == 0 && address[1] == 0 && address[2] == 0 && address[3] != 0
        let host = isName ? try text() : address.map(String.init).joined(separator: ".")
        guard head[0] == 1, !host.isEmpty, !host.hasControlCharacters else {
            try stream.write([0, 91, 0, 0, 0, 0, 0, 0])
            throw ConnectionFailure.tunnel("SOCKS4")
        }
        return (host, Int(head[1]) << 8 | Int(head[2]), { try stream.write([0, $0 ? 90 : 91, 0, 0, 0, 0, 0, 0]) })
    }
}

/// The program of a ProxyCommand. Its input and output are the connection to the server.
final class ProxyProcess: @unchecked Sendable {
    private let lock = NSLock()
    private var process: pid_t = 0
    private var socket: Int32
    private var errors = Data()

    /// Puts the server into the command: %h, %p and %r. A value that a shell could read as more than
    /// a word is refused, because it can come from an imported file or a link.
    static func expand(_ command: String, endpoint: Endpoint, user: String) throws -> String {
        let command = command.trimmed
        guard (1...4096).contains(command.count), !command.hasControlCharacters else { throw ConnectionFailure.invalidInput("ProxyCommand") }
        func check(_ value: String) throws -> String {
            guard (1...255).contains(value.count), !value.contains(where: { $0.isWhitespace || "\"'`$\\&|;<>()*?[]{}!#~%^".contains($0) }), !value.hasPrefix("-") else {
                throw ConnectionFailure.invalidInput("ProxyCommand: \(value)")
            }
            return value
        }
        var result = ""
        var rest = command[...]
        while let character = rest.popFirst() {
            guard character == "%", let token = rest.popFirst() else { result.append(character); continue }
            switch token {
            case "h": result += try check(endpoint.host)
            case "p": result += String(endpoint.port)
            case "r": result += try check(user)
            case "%": result += "%"
            default: result += "%\(token)"
            }
        }
        return result
    }

    init(_ command: String, endpoint: Endpoint, user: String) throws {
        let line = try Self.expand(command, endpoint: endpoint, user: user)
        var ends: [Int32] = [-1, -1], report: [Int32] = [-1, -1]
        guard socketpair(AF_UNIX, SOCK_STREAM, 0, &ends) == 0, pipe(&report) == 0 else {
            throw ConnectionFailure.proxy(String(cString: strerror(errno)))
        }
        socket = ends[0]
        NetworkSocket.configure(ends[0])
        _ = fcntl(report[0], F_SETFD, FD_CLOEXEC)
        var actions: posix_spawn_file_actions_t?
        posix_spawn_file_actions_init(&actions)
        defer { posix_spawn_file_actions_destroy(&actions) }
        posix_spawn_file_actions_adddup2(&actions, ends[1], 0)
        posix_spawn_file_actions_adddup2(&actions, ends[1], 1)
        posix_spawn_file_actions_adddup2(&actions, report[1], 2)
        var attributes: posix_spawnattr_t?
        posix_spawnattr_init(&attributes)
        defer { posix_spawnattr_destroy(&attributes) }
        // Its own group, so that everything it starts ends with it. No other open file goes along.
        posix_spawnattr_setflags(&attributes, Int16(POSIX_SPAWN_SETPGROUP | POSIX_SPAWN_CLOEXEC_DEFAULT))
        posix_spawnattr_setpgroup(&attributes, 0)
        var environment = ProcessInfo.processInfo.environment
        environment["PATH"] = (environment["PATH"] ?? "/usr/bin:/bin") + ":/opt/homebrew/bin:/usr/local/bin"
        var arguments: [UnsafeMutablePointer<CChar>?] = ["/bin/sh", "-c", line].map { (text: String) in strdup(text) } + [nil]
        var variables: [UnsafeMutablePointer<CChar>?] = environment.map { strdup("\($0.key)=\($0.value)") } + [nil]
        defer { (arguments + variables).forEach { free($0) } }
        let status = posix_spawn(&process, "/bin/sh", &actions, &attributes, &arguments, &variables)
        close(ends[1])
        close(report[1])
        guard status == 0 else {
            close(ends[0])
            close(report[0])
            throw ConnectionFailure.proxy(String(cString: strerror(status)))
        }
        let (child, reader) = (process, report[0])
        Thread.detachNewThread { [self] in
            var buffer = [UInt8](repeating: 0, count: 4096)
            while case let count = read(reader, &buffer, buffer.count), count > 0 {
                lock.withLock { errors = (errors + buffer[..<count]).suffix(8192) }
            }
            close(reader)
            var status: Int32 = 0
            waitpid(child, &status, 0)
            lock.withLock { process = 0 }
        }
    }

    /// What the program printed as errors.
    var output: String { lock.withLock { ConnectionLog.clean(String(decoding: errors, as: UTF8.self)).trimmed } }

    func takeSocket() -> Int32 { socket }

    func stop() {
        let group = lock.withLock { process }
        guard group > 0 else { return }
        kill(-group, SIGTERM)
        DispatchQueue.global().asyncAfter(deadline: .now() + 1) { [self] in
            // Only if it is still the same process: a finished one is set to zero.
            if lock.withLock({ process }) == group { kill(-group, SIGKILL) }
        }
    }
}
