import XCTest
@testable import Sutty

/// The app's own SSH code against real servers on this Mac.
final class SSHTests: XCTestCase {
    private var server: OpenSSHServer!
    private var hosts: KnownHosts!

    override func setUpWithError() throws {
        server = try OpenSSHServer()
        hosts = temporaryHosts()
    }

    override func tearDown() { server.remove() }

    private func target(_ method: SSHMethod) throws -> SSHTarget { SSHTarget(login: try server.login(method)) }
    private var key: SSHMethod { .key(path: server.key("ed25519"), passphrase: "") }

    // MARK: - Terminal

    func testAShellOverSSH() async throws {
        let connection = TestConnection(try target(key), hosts: hosts, size: TerminalSize(columns: 91, rows: 27))
        await connection.expect("printf 'size=%s\\n' \"$(stty size)\"", "size=27 91")
        connection.backend.resize(to: TerminalSize(columns: 133, rows: 41))
        await connection.expect("sleep 0.5; printf 'now=%s\\n' \"$(stty size)\"", "now=41 133")
        await connection.expect("printf '%s=%s %s\\n' 한글 $((6*7)) $TERM", "한글=42 xterm-256color")
        connection.send("sleep 600\r")
        try await Task.sleep(for: .milliseconds(700))
        connection.send("\u{03}")
        await connection.expect("printf 'int=%s\\n' $((3+4))", "int=7")
        connection.send("exit 5\r")
        await connection.finish()
        XCTAssertEqual(connection.end, .exited(5))
        await connection.close()
    }

    func testLargeTransfersOverSSHAreComplete() async throws {
        let connection = TestConnection(try target(key), hosts: hosts)
        connection.send("exec /bin/bash --norc\r")
        await connection.expect("printf 'up=%s\\n' $((10+1))", "up=11")
        connection.send("stty -opost; seq 1 200000; stty opost; printf 'end=%s\\n' $((90+9))\r")
        await connection.expect(nil, "end=99", seconds: 60)
        XCTAssertNotNil(connection.received.range(of: Data((1...200_000).map { "\($0)\n" }.joined().utf8)))

        let input = Data((0..<1_000_000).map { (index: Int) -> UInt8 in UInt8(97 + (index * 7 + index / 26) % 26) })
        let file = server.folder.appendingPathComponent("input")
        try input.write(to: file)
        connection.send("stty raw -echo; head -c \(input.count) | cmp - '\(file.path)'; r=$?; stty sane; printf 'same=%s\\n' $r-$((8+1))\r")
        try await Task.sleep(for: .milliseconds(700))
        connection.backend.write(Array(input))
        await connection.expect(nil, "same=0-9", seconds: 60)
        await connection.close()
    }

    func testVimOverSSH() async throws {
        let connection = TestConnection(try target(key), hosts: hosts)
        await connection.expect("vim -u NONE -N", "VIM - Vi IMproved")
        connection.send(":q!\r")
        await connection.expect(nil, "\u{1B}[?1049l")
        try await Task.sleep(for: .seconds(1))
        await connection.expect("printf 'back=%s\\n' $((4*4))", "back=16")
        await connection.close()
    }

    func testTenSessionsAreIsolatedAndLeaveNothingBehind() async throws {
        func descriptors() throws -> Int { try FileManager.default.contentsOfDirectory(atPath: "/dev/fd").count }
        let first = TestConnection(try target(key), hosts: hosts)
        await first.expect("printf 'x=%s\\n' $((1+1))", "x=2")
        await first.close()
        let before = try descriptors()
        let connections = try (0..<10).map { _ in TestConnection(try target(key), hosts: hosts) }
        for connection in connections { await connection.settle() }
        for (index, connection) in connections.enumerated() { connection.send("printf 'only=%s=\\n' $((1000+\(index)))\r") }
        for (index, connection) in connections.enumerated() {
            await connection.expect(nil, "only=\(1000 + index)=")
            for other in 0..<10 where other != index { XCTAssertFalse(connection.text.contains("only=\(1000 + other)=")) }
        }
        for connection in connections { await connection.close() }
        XCTAssertLessThanOrEqual(try descriptors(), before)
    }

    // MARK: - Sign-in

    func testKeys() async throws {
        for (method, expected) in [
            (SSHMethod.key(path: server.key("rsa"), passphrase: ""), nil),
            (.key(path: server.key("locked"), passphrase: "synthetic"), nil),
            (.key(path: server.key("locked"), passphrase: "wrong"), ConnectionFailure.keyFile),
            (.key(path: server.key("stranger"), passphrase: ""), .rejected),
            (.key(path: server.key("missing"), passphrase: ""), .keyFile),
            // The server takes keys only. A password must be reported, not tried elsewhere.
            (.password("synthetic"), .methodUnavailable("publickey")),
            (.interactive, .methodUnavailable("publickey")),
        ] {
            let connection = TestConnection(try target(method), hosts: hosts)
            await connection.settle()
            XCTAssertEqual(connection.failure, expected, "\(method)")
            XCTAssertEqual(connection.isOpen, expected == nil, "\(method)")
            await connection.close()
        }
        let ppk = server.key("windows.ppk")
        try "PuTTY-User-Key-File-3: ssh-ed25519\n".write(toFile: ppk, atomically: true, encoding: .utf8)
        let connection = TestConnection(try target(.key(path: ppk, passphrase: "")), hosts: hosts)
        await connection.settle()
        XCTAssertEqual(connection.failure, .puttyKey)
        await connection.close()
    }

    func testClosingInterruptsASilentAgent() async throws {
        let path = server.key("agent.sock")
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8) + [0]
        guard bytes.count <= MemoryLayout.size(ofValue: address.sun_path) else { throw XCTSkip("Socket path too long") }
        withUnsafeMutableBytes(of: &address.sun_path) { $0.copyBytes(from: bytes) }
        let listener = socket(AF_UNIX, SOCK_STREAM, 0)
        defer { close(listener) }
        let result = withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(listener, $0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
        guard result == 0, listen(listener, 1) == 0 else { return XCTFail("Agent listener failed") }
        let previous = ProcessInfo.processInfo.environment["SSH_AUTH_SOCK"]
        setenv("SSH_AUTH_SOCK", path, 1)
        defer {
            if let previous { setenv("SSH_AUTH_SOCK", previous, 1) } else { unsetenv("SSH_AUTH_SOCK") }
        }
        let connection = TestConnection(try target(.agent), hosts: hosts)
        var waiting = pollfd(fd: listener, events: Int16(POLLIN), revents: 0)
        guard poll(&waiting, 1, 5000) > 0 else {
            await connection.close()
            return XCTFail("Agent was never contacted")
        }
        let client = accept(listener, nil, nil)
        defer { close(client) }
        waiting.fd = client
        XCTAssertGreaterThan(poll(&waiting, 1, 2000), 0, "Expected an identity request")
        let start = ContinuousClock.now
        await connection.close()
        XCTAssertLessThan(ContinuousClock.now - start, .seconds(2))
        XCTAssertTrue(connection.events.isEmpty)
    }

    @MainActor
    func testReconnectingCancelsPendingTrustAndIgnoresOldAnswers() async throws {
        let session = TerminalSession(.ssh(try target(key)), knownHosts: hosts)
        session.start()
        for _ in 0..<200 where session.question == nil { try await Task.sleep(for: .milliseconds(25)) }
        guard case .hostKey(_, _, let oldReply) = session.question else {
            await session.close()
            return XCTFail("Missing trust question")
        }
        session.reopen(as: .ssh(try target(key)))
        XCTAssertNil(session.question)
        for _ in 0..<200 where session.question == nil { try await Task.sleep(for: .milliseconds(25)) }
        oldReply(.save)
        XCTAssertNotNil(session.question)
        await session.close()
        XCTAssertTrue(try hosts.entries().isEmpty)
    }

    func testAgent() async throws {
        let previous = ProcessInfo.processInfo.environment["SSH_AUTH_SOCK"]
        let started = execute("/usr/bin/ssh-agent", ["-s"]).output
        let values = started.split(whereSeparator: { "=;".contains($0) }).map(String.init)
        let path = try XCTUnwrap(values.firstIndex { $0.hasSuffix("SSH_AUTH_SOCK") }.map { values[$0 + 1] })
        let process = try XCTUnwrap(values.firstIndex { $0.hasSuffix("SSH_AGENT_PID") }.flatMap { pid_t(values[$0 + 1]) })
        setenv("SSH_AUTH_SOCK", path, 1)
        defer {
            kill(process, SIGTERM)
            if let previous { setenv("SSH_AUTH_SOCK", previous, 1) } else { unsetenv("SSH_AUTH_SOCK") }
        }

        let empty = TestConnection(try target(.agent), hosts: hosts)
        await empty.settle()
        XCTAssertEqual(empty.failure, .agent)
        await empty.close()
        XCTAssertEqual(execute("/usr/bin/ssh-add", ["-q", server.key("agent")]).status, 0)
        let connection = TestConnection(try target(.agent), hosts: hosts)
        await connection.expect("printf 'agent=%s\\n' $((2+3))", "agent=5")
        await connection.close()
    }

    // MARK: - Host keys

    func testHostKeysAreAskedForSavedAndGuarded() async throws {
        let endpoint = try server.login(key).endpoint
        let refused = TestConnection(try target(key), hosts: hosts, trust: .cancel)
        await refused.settle()
        XCTAssertEqual(refused.failure, .hostKeyRefused)
        XCTAssertEqual(refused.asked, ["key \(endpoint) \(server.fingerprint)"], "The user sees what ssh-keygen shows")
        await refused.close()

        let once = TestConnection(try target(key), hosts: hosts, trust: .once)
        await once.settle()
        XCTAssertTrue(once.isOpen)
        XCTAssertNil(try hosts.key(for: endpoint), "Once is not saved")
        await once.close()

        let saved = TestConnection(try target(key), hosts: hosts, trust: .save)
        await saved.settle()
        await saved.close()
        let known = TestConnection(try target(key), hosts: hosts, trust: .cancel)
        await known.settle()
        XCTAssertTrue(known.isOpen)
        XCTAssertEqual(known.asked, [], "A saved key is not asked for again")
        await known.close()

        // Another server answers on the same address.
        server.stop()
        for file in ["host", "host.pub"] { try FileManager.default.removeItem(atPath: server.key(file)) }
        let old = try XCTUnwrap(hosts.key(for: endpoint)).fingerprint
        XCTAssertEqual(execute("/usr/bin/ssh-keygen", ["-q", "-t", "ed25519", "-N", "", "-C", "", "-f", server.key("host")]).status, 0)
        try server.start(on: endpoint.port)
        let changed = TestConnection(try target(key), hosts: hosts, trust: .save)
        await changed.settle()
        XCTAssertEqual(changed.failure, .hostKeyChanged(endpoint: endpoint.description, saved: old, presented: server.fingerprint))
        XCTAssertEqual(changed.asked, [], "A changed key cannot be accepted with one click")
        XCTAssertEqual(try hosts.key(for: endpoint)?.fingerprint, old)
        await changed.close()
    }

    func testADamagedKnownHostsFileStopsTheConnection() async throws {
        let file = server.folder.appendingPathComponent("known-hosts.json")
        try "{ damaged".write(to: file, atomically: true, encoding: .utf8)
        let connection = TestConnection(try target(key), hosts: KnownHosts(file: file), trust: .save)
        await connection.settle()
        guard case .knownHosts = connection.failure else { return XCTFail("\(connection.events)") }
        XCTAssertEqual(connection.asked, [])
        XCTAssertEqual(try String(contentsOf: file, encoding: .utf8), "{ damaged")
        await connection.close()
    }

    // MARK: - Jump host

    func testAJumpHostHasItsOwnKeyAndSignIn() async throws {
        let inner = try OpenSSHServer()
        defer { inner.remove() }
        let through = SSHTarget(login: try inner.login(.key(path: inner.key("ed25519"), passphrase: "")), jump: try server.login(key))
        let connection = TestConnection(through, hosts: hosts, trust: .save)
        await connection.expect("printf 'jump=%s\\n' $((30+3))", "jump=33")
        XCTAssertEqual(connection.asked, ["key 127.0.0.1:\(server.port) \(server.fingerprint)", "key 127.0.0.1:\(inner.port) \(inner.fingerprint)"])
        connection.send("exec /bin/bash --norc\r")
        await connection.expect("printf 'up=%s\\n' $((10+1))", "up=11")
        connection.send("stty -opost; seq 1 100000; stty opost; printf 'end=%s\\n' $((90+9))\r")
        await connection.expect(nil, "end=99", seconds: 60)
        XCTAssertNotNil(connection.received.range(of: Data((1...100_000).map { "\($0)\n" }.joined().utf8)))
        connection.send("exit 4\r")
        await connection.finish()
        XCTAssertEqual(connection.end, .exited(4))
        await connection.close()

        // A key that only the jump host knows must not be offered as if it were the target's.
        let refused = TestConnection(SSHTarget(login: try inner.login(key), jump: try server.login(key)), hosts: hosts)
        await refused.settle()
        XCTAssertEqual(refused.failure, .rejected)
        await refused.close()

        let blocked = TestConnection(SSHTarget(login: try inner.login(.agent), jump: try server.login(
            .key(path: server.key("stranger"), passphrase: ""))), hosts: hosts)
        await blocked.settle()
        guard case .jumpHost = blocked.failure else { return XCTFail("\(blocked.events)") }
        await blocked.close()

        inner.stop()
        let gone = TestConnection(through, hosts: hosts)
        await gone.settle()
        guard case .unreachable = gone.failure else { return XCTFail("\(gone.events)") }
        await gone.close()
    }

    // MARK: - Faults

    func testUnreachableServers() async throws {
        server.stop()
        let refused = TestConnection(try target(key), hosts: hosts)
        await refused.settle()
        guard case .unreachable = refused.failure else { return XCTFail("\(refused.events)") }
        await refused.close()
        let nowhere = SSHLogin(endpoint: Endpoint(host: "nowhere.invalid", port: 22)!, user: "x", method: .agent)
        let unknown = TestConnection(SSHTarget(login: nowhere), hosts: hosts)
        await unknown.settle()
        XCTAssertEqual(unknown.failure, .unknownHost("nowhere.invalid"))
        await unknown.close()
    }

    func testPasswordsCodesAndFaults() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        func login(_ user: String, _ method: SSHMethod, port: Int? = nil) -> SSHTarget {
            SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "127.0.0.1", port: port ?? servers.ports.ssh)!, user: user, method: method))
        }
        let secret = SSHMethod.password("synthetic 비밀")

        let password = TestConnection(login("password", secret), hosts: hosts, size: TerminalSize(columns: 91, rows: 27))
        await password.expect("hello 한글", "[hello 한글]")
        XCTAssertTrue(password.text.contains("open=91x27 xterm-256color"))
        XCTAssertEqual(password.asked, ["key 127.0.0.1:\(servers.ports.ssh) \(servers.ports.fingerprint)"])
        password.backend.resize(to: TerminalSize(columns: 120, rows: 40))
        await password.expect(nil, "now=120x40")
        password.send("exit 7\r")
        await password.finish()
        XCTAssertEqual(password.end, .exited(7))
        await password.close()

        let wrong = TestConnection(login("password", .password("wrong")), hosts: hosts)
        await wrong.settle()
        XCTAssertEqual(wrong.failure, .rejected)
        XCTAssertEqual(wrong.asked.count, 1)
        await wrong.close()

        // The server asks for the password as a question. The user has already typed it.
        let asked = TestConnection(login("asks-password", secret), hosts: hosts)
        await asked.expect("ok", "[ok]")
        XCTAssertEqual(asked.asked.count, 1)
        await asked.close()

        let code = TestConnection(login("code", .interactive), hosts: hosts, answers: [["synthetic 비밀"], ["홍길동", "123456"]])
        await code.expect("ok", "[ok]")
        XCTAssertEqual(Array(code.asked.dropFirst()), ["Step one: Password: *", "Step two: Name: |Code: *"])
        await code.close()
        let mistyped = TestConnection(login("code", secret), hosts: hosts, answers: [["홍길동", "000000"]])
        await mistyped.settle()
        XCTAssertEqual(mistyped.failure, .rejected)
        await mistyped.close()
        let cancelled = TestConnection(login("code", .interactive), hosts: hosts, answers: [nil])
        await cancelled.settle()
        XCTAssertEqual(cancelled.failure, .cancelled)
        await cancelled.close()

        let dropped = TestConnection(login("password", secret), hosts: hosts)
        await dropped.settle()
        dropped.send("drop\r")
        await dropped.finish()
        guard case .lost = dropped.end else { return XCTFail("\(dropped.events)") }
        await dropped.close()

        // A server that accepts the connection and never speaks.
        let silent = TestConnection(login("x", secret, port: servers.ports.silent), hosts: hosts)
        try await Task.sleep(for: .milliseconds(500))
        let start = ContinuousClock.now
        await silent.close()
        XCTAssertLessThan(ContinuousClock.now - start, .seconds(2), "Closing does not wait for the server")
        XCTAssertEqual(silent.events.count, 0, "Nothing is reported after closing")
        let slow = TestConnection(login("x", secret, port: servers.ports.silent), hosts: hosts)
        await slow.settle(SSHShell.answerLimit + 10)
        XCTAssertEqual(slow.failure, .timedOut)
        await slow.close()
    }

    func testTelnet() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        let connection = TestConnection(telnet: servers.ports.telnet, size: TerminalSize(columns: 91, rows: 27))
        await connection.expect(nil, "size=91x27")
        await connection.expect(nil, "type=xterm-256color")
        await connection.expect("hello 한글", "[hello 한글]")
        connection.backend.resize(to: TerminalSize(columns: 255, rows: 40))
        connection.backend.resize(to: TerminalSize(columns: 120, rows: 40))
        await connection.expect(nil, "size=120x40")
        connection.send("quit\r")
        await connection.finish()
        XCTAssertEqual(connection.end, .exited(nil))
        await connection.close()

        let dropped = TestConnection(telnet: servers.ports.telnet)
        await dropped.expect(nil, "size=")
        dropped.send("drop\r")
        await dropped.finish()
        XCTAssertNotNil(dropped.end)
        await dropped.close()
    }
}
