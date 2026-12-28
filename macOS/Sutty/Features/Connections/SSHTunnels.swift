import CLibssh2
import Darwin
import Foundation

extension SSHConnection {
    /// Carries a second connection inside this one. The caller owns the returned socket.
    func tunnel(to endpoint: Endpoint, job: SSHJob) throws -> Int32 {
        let channel = try openTunnel(job, host: endpoint.host, port: endpoint.port, from: ("127.0.0.1", 0))
        var ends: [Int32] = [-1, -1]
        guard socketpair(AF_UNIX, SOCK_STREAM, 0, &ends) == 0 else {
            free(job, channel)
            throw ConnectionFailure.ssh(String(cString: strerror(errno)))
        }
        ends.forEach(NetworkSocket.configure)
        let near = ends[0]
        start(SSHJob(), name: "Sutty SSH jump") { [self] job in
            carry(job, channel, near)
            free(job, channel)
            Darwin.close(near)
        }
        return ends[1]
    }

    func openTunnel(_ job: SSHJob, host: String, port: Int, from origin: (String, Int)) throws -> OpaquePointer {
        try open(job, by: Date(timeIntervalSinceNow: Self.answerLimit)) {
            libssh2_channel_direct_tcpip_ex($0, host, Int32(port), origin.0, Int32(origin.1))
        }
    }

    /// Copies both ways until one side ends. The end of one side is passed on, so that the other can finish.
    func carry(_ job: SSHJob, _ channel: OpaquePointer, _ socket: Int32) {
        var toServer: ArraySlice<UInt8> = [], fromServer: ArraySlice<UInt8> = []
        var isLocalOver = false, isServerOver = false, hasSentEnd = false
        var buffer = [UInt8](repeating: 0, count: 32 * 1024)
        while true {
            do {
                var moved = false
                if toServer.isEmpty, !isLocalOver {
                    let count = read(socket, &buffer, buffer.count)
                    if count > 0 { toServer = buffer[..<count] } else if count == 0 || (errno != EAGAIN && errno != EINTR) { isLocalOver = true }
                }
                if !toServer.isEmpty {
                    let count = try call(job) { _ in
                        toServer.withUnsafeBytes { libssh2_channel_write_ex(channel, 0, $0.bindMemory(to: CChar.self).baseAddress, $0.count) }
                    }
                    if count > 0 { (toServer, moved) = (toServer.dropFirst(count), true) } else if count != Int(LIBSSH2_ERROR_EAGAIN), count < 0 { return }
                } else if isLocalOver, !hasSentEnd {
                    let result = try call(job) { _ in libssh2_channel_send_eof(channel) }
                    if result != LIBSSH2_ERROR_EAGAIN { hasSentEnd = true }
                }
                if fromServer.isEmpty, !isServerOver {
                    let count = try call(job) { _ in
                        buffer.withUnsafeMutableBytes { libssh2_channel_read_ex(channel, 0, $0.bindMemory(to: CChar.self).baseAddress, $0.count) }
                    }
                    if count > 0 {
                        (fromServer, moved) = (buffer[..<count], true)
                    } else if count < 0, count != Int(LIBSSH2_ERROR_EAGAIN) {
                        return
                    } else if try call(job, { _ in libssh2_channel_eof(channel) }) != 0 {
                        isServerOver = true
                        shutdown(socket, SHUT_WR)
                    }
                }
                if !fromServer.isEmpty {
                    let count = fromServer.withUnsafeBytes { write(socket, $0.baseAddress!, $0.count) }
                    if count > 0 { (fromServer, moved) = (fromServer.dropFirst(count), true) } else if count < 0, errno != EAGAIN, errno != EINTR { return }
                }
                if isServerOver, fromServer.isEmpty { return }
                if moved { continue }
                var events: Int16 = 0
                if toServer.isEmpty, !isLocalOver { events |= Int16(POLLIN) }
                if !fromServer.isEmpty { events |= Int16(POLLOUT) }
                pause(job, until: Date(timeIntervalSinceNow: 60), watchesServer: fromServer.isEmpty,
                      also: [pollfd(fd: events == 0 ? -1 : socket, events: events, revents: 0)])
            } catch { return }
        }
    }
}

/// One port forwarding of a session: what it does and whether it runs.
struct Tunnel: Identifiable, Equatable, Sendable {
    enum State: Equatable, Sendable { case stopped, starting, running, stopping, failed }
    /// The listening port could not be opened, or one connection through it failed.
    enum Problem: Sendable { case start, connection }
    let id: UUID
    let rule: HostTunnel
    var state = State.stopped
    var error: Problem?

    /// Only this Mac can use the listening port.
    static func isLocal(_ host: String) -> Bool {
        let host = host.trimmed.lowercased()
        return host == "localhost" || host == "::1" || host == "[::1]" || host.hasPrefix("127.")
    }

    /// A remote rule listens on the server, the others on this Mac.
    var isExposed: Bool { !Self.isLocal(rule.bindHost) }
}

/// The tunnels of one connection. The changes go to the main queue.
final class TunnelRunner: @unchecked Sendable {
    private let connection: SSHConnection
    private let log: SessionLog
    private let onChange: (UUID, Tunnel.State, Tunnel.Problem?) -> Void
    private let lock = NSLock()
    private var jobs: [UUID: SSHJob] = [:]

    init(_ connection: SSHConnection, log: SessionLog, onChange: @escaping (UUID, Tunnel.State, Tunnel.Problem?) -> Void) {
        (self.connection, self.log, self.onChange) = (connection, log, onChange)
    }

    func stop(_ id: UUID) { lock.withLock { jobs[id] }?.cancel() }

    func start(_ tunnel: Tunnel) {
        let job = SSHJob()
        let isFree = lock.withLock {
            guard jobs[tunnel.id] == nil else { return false }
            jobs[tunnel.id] = job
            return true
        }
        guard isFree else { return }
        let rule = tunnel.rule
        report(tunnel.id, .starting)
        connection.start(job, name: "Sutty tunnel") { [self] job in
            var failure: Tunnel.Problem?
            do {
                if rule.kind == .remote { try serveRemote(tunnel.id, rule, job) } else { try serveLocal(tunnel.id, rule, job) }
            } catch let error as ConnectionFailure where !error.isCancelled {
                failure = .start
                log("Port forwarding", error)
            } catch {}
            _ = lock.withLock { jobs.removeValue(forKey: tunnel.id) }
            report(tunnel.id, failure == nil ? .stopped : .failed, failure)
        }
    }

    private func report(_ id: UUID, _ state: Tunnel.State, _ error: Tunnel.Problem? = nil) {
        DispatchQueue.main.async { [onChange] in onChange(id, state, error) }
    }

    private func serveLocal(_ id: UUID, _ rule: HostTunnel, _ job: SSHJob) throws {
        let listener = try NetworkSocket.listen(host: rule.bindHost.trimmingCharacters(in: CharacterSet(charactersIn: "[]")), port: rule.bindPort)
        defer { Darwin.close(listener) }
        report(id, .running)
        while !job.isCancelled, connection.isOpen {
            let ready = connection.pause(job, until: Date(timeIntervalSinceNow: 60), watchesServer: false,
                                         also: [pollfd(fd: listener, events: Int16(POLLIN), revents: 0)])
            guard ready[0].revents != 0 else { continue }
            let client = accept(listener, nil, nil)
            guard client >= 0 else {
                // Without a free descriptor the client goes on waiting, and asking again at once would only burn time.
                connection.pause(job, until: Date(timeIntervalSinceNow: 0.2), watchesServer: false)
                continue
            }
            NetworkSocket.configure(client)
            connection.start(SSHJob(), name: "Sutty tunnel client") { [self] part in
                defer { Darwin.close(client) }
                do {
                    let target = rule.kind == .dynamic
                        ? try SocksServer(socket: client, job: part, deadline: Date(timeIntervalSinceNow: 15)).readRequest()
                        : (host: rule.destinationHost, port: rule.destinationPort, reply: { _ in })
                    let channel: OpaquePointer
                    do {
                        channel = try connection.openTunnel(part, host: target.host, port: target.port, from: ("127.0.0.1", 0))
                    } catch {
                        try? target.reply(false)
                        throw error
                    }
                    defer { connection.free(part, channel) }
                    try target.reply(true)
                    connection.carry(part, channel, client)
                } catch let error as ConnectionFailure where !error.isCancelled {
                    log(.warning, "Port forwarding", "터널 연결 하나가 실패했습니다: \(error.reason.korean)", "One tunnel connection failed: \(error.reason.english)")
                    if !job.isCancelled { report(id, .running, .connection) }
                } catch {}
            }
        }
    }

    private func serveRemote(_ id: UUID, _ rule: HostTunnel, _ job: SSHJob) throws {
        var bound: Int32 = 0
        let listener: OpaquePointer
        do {
            listener = try connection.open(job, by: Date(timeIntervalSinceNow: 20), undo: { connection, listener in
                _ = try? connection.finish(SSHJob(), by: Date(timeIntervalSinceNow: 2)) { _ in libssh2_channel_forward_cancel(listener) }
            }) {
                libssh2_channel_forward_listen_ex($0, rule.bindHost, Int32(rule.bindPort), &bound, 16)
            }
        } catch ConnectionFailure.ssh(let text) { throw ConnectionFailure.tunnel(text) }
        report(id, .running)
        defer {
            _ = try? connection.finish(SSHJob(), by: Date(timeIntervalSinceNow: 2)) { _ in libssh2_channel_forward_cancel(listener) }
        }
        while !job.isCancelled, connection.isOpen {
            var channel: OpaquePointer?
            let result = try connection.call(job) { session -> Int32 in
                channel = libssh2_channel_forward_accept(listener)
                return channel == nil ? libssh2_session_last_errno(session) : 0
            }
            guard let channel else {
                guard result == LIBSSH2_ERROR_EAGAIN || result == LIBSSH2_ERROR_CHANNEL_UNKNOWN else { throw ConnectionFailure.tunnel("\(result)") }
                connection.pause(job, until: Date(timeIntervalSinceNow: 60))
                continue
            }
            connection.start(SSHJob(), name: "Sutty tunnel client") { [self] part in
                defer { connection.free(part, channel) }
                guard let endpoint = Endpoint(host: rule.destinationHost, port: rule.destinationPort),
                      let socket = try? NetworkSocket.connect(to: endpoint, until: Date(timeIntervalSinceNow: 10), wake: part.wake, isCancelled: { part.isCancelled })
                else {
                    guard !part.isCancelled, !job.isCancelled else { return }
                    log(.warning, "Port forwarding", "터널의 목적지에 연결하지 못했습니다.", "The destination of a tunnel could not be reached.")
                    return report(id, .running, .connection)
                }
                defer { Darwin.close(socket) }
                connection.carry(part, channel, socket)
            }
        }
    }
}
