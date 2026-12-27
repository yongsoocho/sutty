import XCTest
@testable import Sutty

/// Real shells on real pseudoterminals.
final class LocalShellTests: XCTestCase {
    func testShellDoesNotInheritWakePipe() async throws {
        func endpoints(_ pid: pid_t) -> Set<Substring> {
            let result = execute("/usr/sbin/lsof", ["-nP", "-p", "\(pid)", "-Fn"])
            XCTAssertEqual(result.status, 0)
            return Set(result.output.split(separator: "\n").filter { $0.hasPrefix("n->0x") })
        }
        let before = endpoints(getpid())
        let shell = try await TestShell("/bin/zsh")
        let added = endpoints(getpid()).subtracting(before)
        XCTAssertTrue(added.count >= 2)
        XCTAssertTrue(added.isDisjoint(with: endpoints(shell.shell.processID)))
        await shell.close()
    }

    func testCloseWhileOutputQueueIsFull() async throws {
        let shell = try await TestShell("/bin/bash")
        let resume = DispatchSemaphore(value: 0)
        defer { resume.signal() }
        // Simulate a stalled renderer. The reader must stop without a main-queue callback.
        await withCheckedContinuation { (ready: CheckedContinuation<Void, Never>) in
            DispatchQueue.main.async {
                ready.resume()
                _ = resume.wait(timeout: .now() + 8)
            }
        }
        shell.send("exec /usr/bin/yes\r")
        try await Task.sleep(for: .seconds(1))
        let start = ContinuousClock.now
        await shell.close()
        XCTAssertLessThan(ContinuousClock.now - start, .seconds(2))
    }

    func testShellBasics() async throws {
        for path in ["/bin/zsh", "/bin/bash"] {
            let shell = try await TestShell(path)
            await shell.expect("printf 'v=%s\\n' $((6*7))", "v=42")
            await shell.expect("printf 'login=%s\\n' \"$0\"", "login=-\(shell.name)")
            await shell.expect("printf 'home=%s\\n' \"$([ \"$PWD\" = \"$HOME\" ] && echo yes)\"", "home=yes")
            await shell.expect("printf 'term=%s,%s\\n' $TERM $COLORTERM", "term=xterm-256color,truecolor")
            await shell.expect("printf 'dev=%s\\n' \"$(sh -c 'echo ok > /dev/tty' 2>&1 | wc -c | tr -d ' ')\"", "dev=0")
            await shell.expect("printf '\\xed\\x95\\x9c\\xea\\xb8\\x80=%s\\n' $((1+1))", "한글=2")
            await shell.expect("printf '%s:%s\\n' 가나다 $((2+2))", "가나다:4")
            await shell.expect("sh -c 'kill -PIPE $$'; printf 'pipe=%s\\n' $?", "pipe=141")
            await shell.close()
        }
    }

    func testControlKeysReachTheForegroundProgram() async throws {
        let shell = try await TestShell("/bin/zsh")
        for (key, name) in [("\u{03}", "int"), ("\u{1C}", "quit")] {
            shell.send("sleep 600\r")
            try await Task.sleep(for: .milliseconds(500))
            shell.send(key)
            await shell.expect("printf '\(name)=%s\\n' $((3+4))", "\(name)=7")
        }
        shell.send("sleep 601\r")
        try await Task.sleep(for: .milliseconds(500))
        shell.send("\u{1A}")
        await shell.expect("printf 'jobs=%s\\n' \"$(jobs | grep -c 'sleep 601')\"", "jobs=1")
        await shell.close()
    }

    func testResizeReachesTheForegroundProgram() async throws {
        let shell = try await TestShell("/bin/zsh", size: .init(columns: 90, rows: 25))
        await shell.expect("printf 'size=%s\\n' \"$(stty size)\"", "size=25 90")
        await shell.expect("trap 'printf \"winch=%s\\n\" \"$(stty size)\"' WINCH; printf 'set=%s\\n' $((1+0))", "set=1")
        shell.shell.resize(to: .init(columns: 133, rows: 41))
        shell.send("\r")
        await shell.expect(nil, "winch=41 133")
        await shell.close()
    }

    func testLargeOutputArrivesCompleteAndInOrder() async throws {
        let shell = try await TestShell("/bin/bash")
        shell.send("stty -opost; seq 1 200000; stty opost; printf 'end=%s\\n' $((90+9))\r")
        await shell.expect(nil, "end=99", seconds: 60)
        let expected = Data((1...200_000).map { "\($0)\n" }.joined().utf8)
        XCTAssertNotNil(shell.received.range(of: expected))
        await shell.close()
    }

    func testLargeInputArrivesUnchanged() async throws {
        let shell = try await TestShell("/bin/bash")
        // Letters only, so the count and sum do not depend on terminal settings.
        let input = Data((0..<2_000_000).map { (index: Int) -> UInt8 in
            let letter = (index * 7 + index / 26) % 26
            return UInt8(97 + letter)
        })
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try input.write(to: file)
        defer { try? FileManager.default.removeItem(at: file) }
        let compare = "head -c \(input.count) | cmp - '\(file.path)'"
        shell.send("stty raw -echo; " + compare + "; r=$?; stty sane; printf 'same=%s\\n' $r-$((8+1))\r")
        try await Task.sleep(for: .milliseconds(700))
        shell.shell.write(Array(input))
        await shell.expect(nil, "same=0-9", seconds: 60)
        await shell.close()
    }

    func testClosingEndsAPasteNobodyReads() async throws {
        let shell = try await TestShell("/bin/bash")
        shell.send("stty raw -echo; sleep 600\r")
        try await Task.sleep(for: .milliseconds(500))
        shell.shell.write([UInt8](repeating: 120, count: 1_000_000))
        try await Task.sleep(for: .milliseconds(300))
        let start = ContinuousClock.now
        await shell.close()
        XCTAssertLessThan(ContinuousClock.now - start, .seconds(6))
        XCTAssertFalse(isRunning(shell.shell.processID))
    }

    func testClosingEndsTheShellAndItsJobs() async throws {
        let shell = try await TestShell("/bin/zsh")
        let marker = Int.random(in: 910_000...919_999)
        shell.send("sleep \(marker) &\r")
        shell.send("sleep \(marker)\r")
        await eventually("both jobs start") { sleeps(marker).count == 2 }
        await shell.close()
        XCTAssertFalse(isRunning(shell.shell.processID), "The shell is gone and not a zombie")
        await eventually("the jobs are gone") { sleeps(marker).isEmpty }
        XCTAssertNil(shell.exitCode, "Closing is not reported as an exit")
        await shell.close() // A second close is harmless.
    }

    func testAStubbornShellIsForcedToEnd() async throws {
        let shell = try await TestShell("/bin/bash")
        let marker = Int.random(in: 920_000...929_999)
        shell.send("trap '' HUP TERM; while :; do sleep \(marker); done\r")
        await eventually("the loop starts") { !sleeps(marker).isEmpty }
        await shell.close()
        XCTAssertFalse(isRunning(shell.shell.processID))
        await eventually("its job is gone") { sleeps(marker).isEmpty }
    }

    func testAProcessInItsOwnSessionKeepsRunning() async throws {
        let shell = try await TestShell("/bin/zsh")
        let marker = Int.random(in: 930_000...939_999)
        defer { endSleeps(marker) }
        shell.send("perl -e 'use POSIX; fork and exit; POSIX::setsid(); exec \"sleep\", \"\(marker)\"' &\r")
        await eventually("the daemon starts") { sleeps(marker).count == 1 }
        let start = ContinuousClock.now
        await shell.close()
        XCTAssertLessThan(ContinuousClock.now - start, .seconds(5))
        XCTAssertEqual(sleeps(marker).count, 1)
    }

    func testAnExitIsReportedWithItsLastOutput() async throws {
        let shell = try await TestShell("/bin/bash")
        let marker = Int.random(in: 940_000...949_999)
        defer { endSleeps(marker) }
        shell.send("nohup sleep \(marker) & sleep 0.3; printf 'last=%s\\n' $((9+9)); exit 3\r")
        await eventually("the exit is reported") { shell.exitCode == 3 }
        XCTAssertTrue(shell.text.contains("last=18"))
        await shell.close()
    }

    func testTwentyShellsAreIsolatedAndLeaveNothingBehind() async throws {
        func descriptors() throws -> Int { try FileManager.default.contentsOfDirectory(atPath: "/dev/fd").count }
        let warmUp = try await TestShell("/bin/zsh")
        await warmUp.close()
        let before = try descriptors()

        var shells: [TestShell] = []
        for _ in 0..<20 { shells.append(try await TestShell("/bin/zsh")) }
        for (index, shell) in shells.enumerated() { shell.send("printf 'only=%s=\\n' $((1000+\(index)))\r") }
        for (index, shell) in shells.enumerated() { await shell.expect(nil, "only=\(1000 + index)=") }
        for (index, shell) in shells.enumerated() {
            for other in 0..<20 where other != index { XCTAssertFalse(shell.text.contains("only=\(1000 + other)=")) }
        }
        for shell in shells { await shell.close() }
        XCTAssertLessThanOrEqual(try descriptors(), before)
    }

    func testFullScreenProgramsOpenAndReturn() async throws {
        let programs = [("vim -u NONE -N", "\u{1B}[?1049h", ":q!\r"), ("vi", "\u{1B}[?1049h", ":q!\r"),
                        ("nano", "\u{1B}[?1049h", "\u{18}"), ("less /etc/services", "\u{1B}[?1049h", "q"),
                        ("top", "Processes:", "q"), ("htop", "\u{1B}[?1049h", "q"),
                        ("tmux -L sutty-tests -f /dev/null new-session 'printf tmux=%s $((7*7)); read'", "tmux=49", "\r")]
        for (command, shown, quit) in programs {
            let name = String(command.prefix { $0 != " " })
            // Homebrew is not on the PATH of a test host.
            let folders = ["/usr/bin", "/opt/homebrew/bin", "/usr/local/bin"]
            guard let folder = folders.first(where: { FileManager.default.isExecutableFile(atPath: "\($0)/\(name)") }) else {
                print("NOT TESTED: \(name) is not installed")
                continue
            }
            let shell = try await TestShell("/bin/zsh")
            shell.send("\(folder)/\(command)\r")
            await shell.expect(nil, shown)
            try await Task.sleep(for: .milliseconds(500))
            shell.send(quit)
            try await Task.sleep(for: .milliseconds(1000)) // A leaving program discards early input.
            await shell.expect("printf 'back=%s\\n' $((4*4))", "back=16")
            await shell.close()
            print("TESTED: \(name)")
        }
    }

    @MainActor
    func testSimultaneousRestartsOpenOneShell() async throws {
        let session = LocalSession()
        session.start()
        try await waitForMain { session.state == .running }
        let before = childCount()
        session.restart()
        session.restart()
        session.restart()
        try await waitForMain { session.state == .running && childCount() == before }
        session.restart()
        await session.close()
        try await Task.sleep(for: .seconds(1))
        XCTAssertEqual(childCount(), before - 1, "Closing during a restart leaves no shell")
    }

    @MainActor
    private func waitForMain(_ condition: () -> Bool) async throws {
        try await Task.sleep(for: .milliseconds(300))
        for _ in 0..<100 where !condition() { try await Task.sleep(for: .milliseconds(100)) }
        XCTAssertTrue(condition())
    }

    private func childCount() -> Int {
        execute("/usr/bin/pgrep", ["-P", "\(getpid())"]).output.split(separator: "\n").count
    }
}

/// A shell and everything it has written.
private final class TestShell: @unchecked Sendable {
    let name: String
    private(set) var shell: LocalShell!
    private let lock = NSLock()
    private var data = Data()
    private var code: Int32?

    var received: Data { lock.withLock { data } }
    var text: String { String(decoding: received, as: UTF8.self) }
    var exitCode: Int32? { lock.withLock { code } }

    init(_ path: String, size: LocalShell.Size = .init(columns: 100, rows: 30)) async throws {
        let configuration = ShellConfiguration(path: path, inherited: ProcessInfo.processInfo.environment)
        name = configuration.name
        shell = try LocalShell(configuration, size: size) { [weak self] chunk in
            self?.lock.withLock { self?.data.append(contentsOf: chunk) }
        } onEnd: { [weak self] code in
            self?.lock.withLock { self?.code = code }
        }
        // The first command waits until the line editor is ready.
        await expect("printf 'up=%s\\n' $((10+1))", "up=11")
    }

    func send(_ text: String) { shell.write(Array(text.utf8)) }
    func close() async { await shell.close() }

    /// Commands compute the expected text, because the terminal also echoes the command.
    func expect(_ command: String?, _ expected: String, seconds: Double = 15) async {
        if let command { send(command + "\r") }
        let end = Date().addingTimeInterval(seconds)
        while Date() < end {
            if received.range(of: Data(expected.utf8)) != nil { return }
            try? await Task.sleep(for: .milliseconds(50))
        }
        XCTFail("\(name) did not show \(expected). It ended with:\n\(text.suffix(1200).debugDescription)")
    }
}

private func eventually(_ what: String, _ condition: () -> Bool) async {
    for _ in 0..<200 {
        if condition() { return }
        try? await Task.sleep(for: .milliseconds(50))
    }
    XCTFail("Not in time: \(what)")
}

private func execute(_ program: String, _ arguments: [String]) -> (status: Int32, output: String) {
    let process = Process()
    let pipe = Pipe()
    process.executableURL = URL(fileURLWithPath: program)
    process.arguments = arguments
    process.standardOutput = pipe
    guard (try? process.run()) != nil else { return (-1, "") }
    let output = pipe.fileHandleForReading.readDataToEndOfFile()
    process.waitUntilExit()
    return (process.terminationStatus, String(decoding: output, as: UTF8.self))
}

private func isRunning(_ process: pid_t) -> Bool { execute("/bin/ps", ["-p", "\(process)"]).status == 0 }

/// Processes whose whole command line is this test's own random sleep.
private func sleeps(_ marker: Int) -> [pid_t] {
    execute("/bin/ps", ["-axo", "pid=,args="]).output.split(separator: "\n").compactMap { line in
        let parts = line.split(separator: " ", maxSplits: 1)
        return parts.count == 2 && parts[1].trimmingCharacters(in: .whitespaces) == "sleep \(marker)" ? pid_t(parts[0]) : nil
    }
}

private func endSleeps(_ marker: Int) { sleeps(marker).forEach { kill($0, SIGKILL) } }
