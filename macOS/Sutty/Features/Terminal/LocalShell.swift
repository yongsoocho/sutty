import Darwin
import Foundation
import SwiftTerm

/// One shell on its own pseudoterminal and session.
///
/// Reading, writing and waiting happen off the main thread. The handlers run on the main queue.
/// Output is read only as fast as the main queue takes it, so a noisy program is slowed down
/// instead of filling memory.
final class LocalShell: TerminalBackend, @unchecked Sendable {
    private static let hangupLimit = 1.0
    private static let forcedLimit = 2.0
    private static let lastOutputLimit = 0.2
    private static let chunksInFlight = 8

    let processID: pid_t

    /// Where the shell is now.
    var folder: String? {
        var info = proc_vnodepathinfo()
        let size = Int32(MemoryLayout<proc_vnodepathinfo>.size)
        guard proc_pidinfo(processID, PROC_PIDVNODEPATHINFO, 0, &info, size) == size else { return nil }
        let path = withUnsafeBytes(of: &info.pvi_cdir.vip_path) { String(decoding: $0.prefix { $0 != 0 }, as: UTF8.self) }
        return path.hasPrefix("/") ? path : nil
    }

    private let terminal: Int32
    // Closing the write end wakes every poll that also watches the read end.
    private let wakeReader: Int32
    private let wakeWriter: Int32
    private let writer = DispatchQueue(label: "Sutty shell input")
    private let slots = DispatchSemaphore(value: LocalShell.chunksInFlight)
    private let exited = DispatchGroup()
    private let readerDone = DispatchGroup()
    private let onOutput: (ArraySlice<UInt8>) -> Void
    private let onEnd: (Int32) -> Void

    private let lock = NSLock()
    private var isReaped = false
    private var isClosing = false
    private var stopReading = false
    private var closing: Task<Void, Never>?

    /// - Parameter onEnd: The exit status as a shell shows it: 128 plus the number for a signal.
    ///   Not called after `close()`.
    init(
        _ configuration: ShellConfiguration, size: TerminalSize,
        onOutput: @escaping (ArraySlice<UInt8>) -> Void, onEnd: @escaping (Int32) -> Void
    ) throws {
        self.onOutput = onOutput
        self.onEnd = onEnd

        var pipes: [Int32] = [-1, -1]
        guard pipe(&pipes) == 0 else { throw POSIXError(.init(rawValue: errno) ?? .EIO) }
        // Set this before fork so neither the shell nor its jobs keep the wake pipe open.
        for descriptor in pipes {
            guard fcntl(descriptor, F_SETFD, FD_CLOEXEC) != -1 else {
                let error = POSIXError(.init(rawValue: errno) ?? .EIO)
                pipes.forEach { Darwin.close($0) }
                throw error
            }
        }
        var window = Self.windowSize(size)
        guard let child = Self.fork(configuration, &window) else {
            let error = POSIXError(.init(rawValue: errno) ?? .EAGAIN)
            pipes.forEach { Darwin.close($0) }
            throw error
        }
        processID = child.pid
        terminal = child.terminal
        wakeReader = pipes[0]
        wakeWriter = pipes[1]

        // A later shell must not hold this terminal open, or closing it would hang up nobody.
        _ = fcntl(terminal, F_SETFD, FD_CLOEXEC)
        _ = fcntl(terminal, F_SETFL, fcntl(terminal, F_GETFL) | O_NONBLOCK)

        exited.enter()
        readerDone.enter()
        Self.startThread(named: "Sutty shell output") { [self] in readOutput() }
        Self.startThread(named: "Sutty shell exit") { [self] in waitForExit() }
    }

    func write(_ data: [UInt8]) {
        writer.async { [self] in
            var offset = 0
            while offset < data.count, !locked({ isClosing }) {
                let count = data.withUnsafeBytes {
                    Darwin.write(terminal, $0.baseAddress! + offset, data.count - offset)
                }
                if count > 0 {
                    offset += count
                } else if count == 0 || errno == EAGAIN {
                    // A program that does not read its input. Closing the terminal ends the wait.
                    guard waitUntilReady(Int16(POLLOUT)) else { return }
                } else if errno != EINTR {
                    return // The shell has gone. Its end is reported separately.
                }
            }
        }
    }

    func resize(to size: TerminalSize) {
        lock.lock()
        defer { lock.unlock() }
        guard !isClosing else { return }
        var window = Self.windowSize(size)
        _ = PseudoTerminalHelpers.setWinSize(masterPtyDescriptor: terminal, windowSize: &window)
    }

    /// Hangs up, and after a second forces the shell to end. A process in its own session, such
    /// as a tmux server, or one that ignores the hangup, such as nohup, keeps running as in every
    /// macOS terminal. Returns when the shell is gone.
    func close() async {
        let task: Task<Void, Never> = locked {
            isClosing = true
            let task = closing ?? Task.detached { [self] in await finish() }
            closing = task
            return task
        }
        await task.value
    }

    private func finish() async {
        // A full output queue can leave the reader waiting for the main thread.
        slots.signal()
        signal(SIGHUP)
        if await !Self.wait(for: exited, seconds: Self.hangupLimit) {
            signal(SIGKILL)
            _ = await Self.wait(for: exited, seconds: Self.forcedLimit)
        }
        locked { stopReading = true }
        Darwin.close(wakeWriter)
        // Both users of the descriptors have to be done before their numbers can be reused.
        await withCheckedContinuation { done in
            readerDone.notify(queue: .global()) { done.resume() }
        }
        await withCheckedContinuation { done in writer.async { done.resume() } }
        Darwin.close(terminal)
        Darwin.close(wakeReader)
    }

    private func signal(_ number: Int32) {
        lock.lock()
        defer { lock.unlock() }
        // Once reaped, the number can belong to another process.
        guard !isReaped else { return }
        let foreground = tcgetpgrp(terminal)
        if foreground > 1, foreground != processID {
            kill(-foreground, number)
            kill(-foreground, SIGCONT)
        }
        kill(-processID, number)
        kill(-processID, SIGCONT)
    }

    private func readOutput() {
        defer { readerDone.leave() }
        var buffer = [UInt8](repeating: 0, count: 64 * 1024)
        while !locked({ stopReading }) {
            let count = read(terminal, &buffer, buffer.count)
            if count > 0 {
                // Keep draining until the shell exits: macOS may wait for pending PTY output.
                if locked({ isClosing }) { continue }
                let chunk = Array(buffer[..<count])
                slots.wait()
                if locked({ isClosing }) { continue }
                DispatchQueue.main.async { [self] in
                    if !locked({ isClosing }) { onOutput(chunk[...]) }
                    slots.signal()
                }
            } else if count < 0, errno == EINTR {
                continue
            } else if count < 0, errno == EAGAIN {
                guard waitUntilReady(Int16(POLLIN)) else { return }
            } else {
                return // Every process has closed the terminal.
            }
        }
    }

    private func waitForExit() {
        // Wait without reaping, so the process number stays reserved until isReaped is set.
        var information = siginfo_t()
        while waitid(P_PID, id_t(processID), &information, WEXITED | WNOWAIT) < 0, errno == EINTR {}
        var status: Int32 = 0
        lock.lock()
        while waitpid(processID, &status, 0) < 0, errno == EINTR {}
        isReaped = true
        lock.unlock()
        exited.leave()

        // A background job can hold the terminal open, so the end of the shell counts, not the end
        // of its output. The last output still comes first.
        _ = readerDone.wait(timeout: .now() + Self.lastOutputLimit)
        let code = status & 0x7F == 0 ? (status >> 8) & 0xFF : 128 + (status & 0x7F)
        DispatchQueue.main.async { [self] in
            if !locked({ isClosing }) { onEnd(code) }
        }
    }

    /// False once the terminal is closing.
    private func waitUntilReady(_ events: Int16) -> Bool {
        var descriptors = [pollfd(fd: terminal, events: events, revents: 0),
                           pollfd(fd: wakeReader, events: Int16(POLLIN), revents: 0)]
        _ = poll(&descriptors, 2, -1)
        return descriptors[1].revents == 0
    }

    private func locked<Value>(_ body: () -> Value) -> Value {
        lock.lock()
        defer { lock.unlock() }
        return body()
    }

    /// Like the helper of SwiftTerm, but tells the terminal before the program starts that its text is UTF-8. At a plain
    /// prompt, as of `read`, Backspace then erases a whole Korean syllable and not only its last byte.
    private static func fork(_ configuration: ShellConfiguration, _ window: inout winsize) -> (pid: pid_t, terminal: Int32)? {
        var settings = termios()
        // Everything is allocated before the fork. The child only sets its terminal and folder, and execs.
        guard let path = strdup(configuration.path), let home = strdup(NSHomeDirectory()) else { return nil }
        var arguments = configuration.arguments.map { strdup($0) } + [nil]
        var environment = configuration.environment.map { strdup("\($0)=\($1)") } + [nil]
        defer { ([path, home] + arguments + environment).forEach { free($0) } }
        var terminal: Int32 = -1
        let child = arguments.withUnsafeMutableBufferPointer { arguments in
            environment.withUnsafeMutableBufferPointer { environment in
                let child = forkpty(&terminal, nil, nil, &window)
                if child == 0 {
                    if tcgetattr(STDIN_FILENO, &settings) == 0 {
                        settings.c_iflag |= tcflag_t(IUTF8)
                        _ = tcsetattr(STDIN_FILENO, TCSANOW, &settings)
                    }
                    _ = chdir(home)
                    _ = execve(path, arguments.baseAddress, environment.baseAddress)
                    _exit(127)
                }
                return child
            }
        }
        return child > 0 ? (child, terminal) : nil
    }

    private static func windowSize(_ size: TerminalSize) -> winsize {
        winsize(ws_row: UInt16(clamping: size.rows), ws_col: UInt16(clamping: size.columns), ws_xpixel: 0, ws_ypixel: 0)
    }

    private static func startThread(named name: String, _ body: @escaping @Sendable () -> Void) {
        let thread = Thread(block: body)
        thread.name = name
        thread.start()
    }

    private static func wait(for group: DispatchGroup, seconds: Double) async -> Bool {
        await withCheckedContinuation { done in
            DispatchQueue.global().async { done.resume(returning: group.wait(timeout: .now() + seconds) == .success) }
        }
    }
}
