import Darwin
import Foundation

/// A Telnet connection. Everything on it is plain text, so the user is told before it starts.
final class TelnetConnection: TerminalBackend, @unchecked Sendable {
    private let onOutput: (ArraySlice<UInt8>) -> Void
    private let onEvent: (SSHShell.Event) -> Void
    private let wake = Wake()
    private let slots = DispatchSemaphore(value: 8)
    private let finished = DispatchGroup()

    private let lock = NSLock()
    private var isClosing = false
    private var outgoing: [UInt8] = []
    private var telnet: TelnetProtocol
    private let keepAlive: Int

    /// - Parameter keepAlive: Seconds between signs of life while nothing is sent. Zero asks for none.
    init(
        _ endpoint: Endpoint, size: TerminalSize, keepAlive: Int = 30,
        onOutput: @escaping (ArraySlice<UInt8>) -> Void, onEvent: @escaping (SSHShell.Event) -> Void
    ) {
        telnet = TelnetProtocol(size: size)
        self.keepAlive = keepAlive
        self.onOutput = onOutput
        self.onEvent = onEvent
        finished.enter()
        let thread = Thread { [self] in
            run(endpoint)
            wake.finish()
            finished.leave()
        }
        thread.name = "Sutty Telnet"
        thread.start()
    }

    func write(_ data: [UInt8]) {
        lock.withLock { outgoing += TelnetProtocol.encode(data) }
        wake.signal()
    }

    func resize(to size: TerminalSize) {
        lock.withLock { outgoing += telnet.resize(to: size) }
        wake.signal()
    }

    func close() async {
        lock.withLock { isClosing = true }
        wake.signal()
        await withCheckedContinuation { done in
            DispatchQueue.global().async { [finished] in
                _ = finished.wait(timeout: .now() + 3)
                done.resume()
            }
        }
    }

    private var isCancelled: Bool { lock.withLock { isClosing } }

    private func send(_ event: SSHShell.Event) {
        DispatchQueue.main.async { [self] in
            if !isCancelled { onEvent(event) }
        }
    }

    private func run(_ endpoint: Endpoint) {
        let socket: Int32
        do {
            socket = try NetworkSocket.connect(
                to: endpoint, until: Date(timeIntervalSinceNow: SSHConnection.connectLimit), wake: wake) { isCancelled }
        } catch {
            send(.failed(error as? ConnectionFailure ?? .lost))
            return
        }
        defer { Darwin.close(socket) }
        NetworkSocket.keepAlive(socket, every: keepAlive)
        send(.opened)

        var buffer = [UInt8](repeating: 0, count: 32 * 1024)
        var unsent: ArraySlice<UInt8> = []
        while !isCancelled {
            if unsent.isEmpty {
                unsent = lock.withLock {
                    defer { outgoing = [] }
                    return outgoing[...]
                }
            }
            var waiting = [pollfd(fd: socket, events: Int16(POLLIN) | (unsent.isEmpty ? 0 : Int16(POLLOUT)), revents: 0),
                           pollfd(fd: wake.reader, events: Int16(POLLIN), revents: 0)]
            poll(&waiting, 2, -1)
            if waiting[1].revents != 0 { wake.drain() }
            if isCancelled { return }

            if waiting[0].revents & Int16(POLLOUT) != 0, !unsent.isEmpty {
                let count = unsent.withUnsafeBytes { Darwin.write(socket, $0.baseAddress!, $0.count) }
                if count > 0 { unsent = unsent.dropFirst(count) }
            }
            guard waiting[0].revents & Int16(POLLIN | POLLHUP | POLLERR) != 0 else { continue }
            let count = read(socket, &buffer, buffer.count)
            if count > 0 {
                let (data, replies) = lock.withLock { telnet.receive(buffer[..<count]) }
                lock.withLock { outgoing += replies }
                if !data.isEmpty { deliver(data) }
            } else if count == 0 {
                return send(.ended(.exited(nil)))
            } else if errno != EAGAIN, errno != EINTR {
                return send(.ended(.lost(ConnectionFailure.lost.reason)))
            }
        }
    }

    private func deliver(_ chunk: [UInt8]) {
        slots.wait()
        DispatchQueue.main.async { [self] in
            if !isCancelled { onOutput(chunk[...]) }
            slots.signal()
        }
    }
}
