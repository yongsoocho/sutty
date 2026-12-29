import Foundation
import Testing
@testable import Sutty

/// The Python servers of Fixtures/servers.py. The SSH ones need asyncssh, whose interpreter the
/// workflow names in SUTTY_TEST_PYTHON. Without it their tests are skipped, not passed.
struct ScriptedServers {
    struct Ports: Decodable {
        let ssh: Int?
        let telnet: Int
        let silent: Int
        let proxy: Int
        let fingerprint: String?
    }

    static let python = ProcessInfo.processInfo.environment["SUTTY_TEST_PYTHON"]
    let ports: Ports
    private let process = Process()
    private let input = Pipe()
    private let exited = DispatchSemaphore(value: 0)

    init() throws {
        let output = Pipe()
        process.terminationHandler = { [exited] _ in exited.signal() }
        process.executableURL = URL(fileURLWithPath: Self.python ?? "/usr/bin/python3")
        process.arguments = [URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/servers.py").path]
        process.standardInput = input
        process.standardOutput = output
        try process.run()
        ports = try JSONDecoder().decode(Ports.self, from: output.fileHandleForReading.availableData)
    }

    func stop() {
        try? input.fileHandleForWriting.close()
        process.terminate()
        // Not waitUntilExit: a test resumes on another thread than the one that started the
        // process, and there it can miss the exit and wait forever.
        #expect(exited.wait(timeout: .now() + 10) == .success, "The test server ends")
    }
}

@Suite(.serialized, .timeLimit(.minutes(2)))
struct TelnetConnectionTests {
    @Test func talksToAServer() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        let output = Collected()
        let connection = TelnetConnection(Endpoint(host: "127.0.0.1", port: servers.ports.telnet)!, size: TerminalSize(columns: 91, rows: 27),
                                          onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.text.contains("size=91x27") && $0.text.contains("type=xterm-256color") }
        connection.write(Array("hello 한글\r".utf8))
        try await output.wait { $0.text.contains("[hello 한글]") }
        connection.resize(to: TerminalSize(columns: 255, rows: 40))
        connection.resize(to: TerminalSize(columns: 120, rows: 40))
        try await output.wait { $0.text.contains("size=120x40") }
        connection.write(Array("quit\r".utf8))
        try await output.wait { $0.end != nil }
        #expect(output.end == .exited(nil))
        await connection.close()
    }

    @Test func anIdleConnectionAsksForSignsOfLife() throws {
        func options(_ seconds: Int) throws -> [Int32] {
            let descriptor = socket(AF_INET, SOCK_STREAM, 0)
            defer { close(descriptor) }
            NetworkSocket.keepAlive(descriptor, every: seconds)
            return [(SOL_SOCKET, SO_KEEPALIVE), (IPPROTO_TCP, TCP_KEEPALIVE), (IPPROTO_TCP, TCP_KEEPINTVL), (IPPROTO_TCP, TCP_KEEPCNT)].map { level, option in
                var value: Int32 = 0, length = socklen_t(MemoryLayout<Int32>.size)
                getsockopt(descriptor, level, option, &value, &length)
                return value
            }
        }
        let asked = try options(45), silent = try options(0)
        #expect(asked[0] != 0 && Array(asked[1...]) == [45, 45, 3])
        #expect(silent[0] == 0, "Zero turns it off")
    }

    @Test func noticesADroppedConnectionAndARefusal() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        let output = Collected()
        let connection = TelnetConnection(Endpoint(host: "127.0.0.1", port: servers.ports.telnet)!, size: TerminalSize(columns: 80, rows: 24),
                                          onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.text.contains("size=") }
        connection.write(Array("drop\r".utf8))
        try await output.wait { $0.end != nil }
        await connection.close()

        let failed = Collected()
        let refused = TelnetConnection(Endpoint(host: "127.0.0.1", port: try SSHServer.freePort())!, size: TerminalSize(columns: 80, rows: 24),
                                       onOutput: { _ in }, onEvent: { if case .failed = $0 { failed.tunnel(.stopped) } })
        try await failed.wait { $0.stopped == 1 }
        await refused.close()
    }
}

/// What OpenSSH on a Mac cannot do without administrator rights: passwords, codes and faults.
@Suite(.serialized, .timeLimit(.minutes(2)))
struct PasswordTests {
    private let secret = SSHMethod.password("synthetic 비밀")
    private func target(_ user: String, _ method: SSHMethod, _ port: Int) -> SSHTarget {
        SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "127.0.0.1", port: port)!, user: user, method: method))
    }

    @Test(.enabled(if: ScriptedServers.python != nil, "NOT TESTED: SUTTY_TEST_PYTHON names no Python with asyncssh"))
    func passwordsAndCodes() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        let port = try #require(servers.ports.ssh)
        let connection = try await connect(target("password", secret, port), Answers().make())
        let output = Collected()
        let shell = SSHShell(connection, size: TerminalSize(columns: 91, rows: 27), onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.text.contains("open=91x27 xterm-256color") }
        shell.write(Array("hello 한글\r".utf8))
        try await output.wait { $0.text.contains("[hello 한글]") }
        shell.write(Array("exit 7\r".utf8))
        try await output.wait { $0.end == .exited(7) }
        // Without a status the end is unknown. It must not look like status 0.
        let silent = Collected()
        let dropped = SSHShell(connection, size: TerminalSize(columns: 91, rows: 27), onOutput: { silent.add($0) }, onEvent: { silent.event($0) })
        try await silent.wait { $0.text.contains("open=") }
        dropped.write(Array("leave\r".utf8))
        try await silent.wait { $0.end != nil }
        #expect(silent.end == .exited(nil))
        await connection.close()

        await #expect(throws: ConnectionFailure.rejected) { try await connect(target("password", .password("wrong"), port), Answers().make()) }
        // The server asks for the password as a question. The user has already typed it.
        let once = Answers()
        await (try connect(target("asks-password", secret, port), once.make())).close()
        #expect(once.questions.count == 1, "Only the host key is asked for")
        let code = Answers()
        await (try connect(target("code", secret, port), code.make(answers: ["홍길동", "123456"]))).close()
        #expect(code.questions.last == "answer Name: ,Code: ")
        await #expect(throws: ConnectionFailure.rejected) { try await connect(target("code", secret, port), Answers().make(answers: ["홍길동", "000000"])) }
        await #expect(throws: ConnectionFailure.cancelled) { try await connect(target("code", .interactive, port), Answers().make()) }
    }

    /// OpenSSH here takes keys only. A password must be reported, not tried elsewhere.
    @Test func aServerWithoutPasswords() async throws {
        let server = try SSHServer()
        for method in [secret, .interactive] {
            await #expect(throws: ConnectionFailure.methodUnavailable("publickey")) { try await connect(target(SSHServer.user, method, server.port), Answers().make()) }
        }
    }

    @Test func aServerThatNeverSpeaks() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        let started = Date()
        await #expect(throws: ConnectionFailure.timedOut) { try await connect(target("x", secret, servers.ports.silent), Answers().make()) }
        #expect(Date().timeIntervalSince(started) < SSHConnection.answerLimit + 5)
    }

    @Test func aServerThatIsNotThere() async throws {
        await #expect(throws: ConnectionFailure.refused) { try await connect(target("x", secret, SSHServer.freePort()), Answers().make()) }
        let nowhere = SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "nowhere.invalid", port: 22)!, user: "x", method: .agent))
        await #expect(throws: ConnectionFailure.unknownHost("nowhere.invalid")) { try await connect(nowhere, Answers().make()) }
    }

    /// An agent of its own, with no key of the user.
    @Test func theAgent() async throws {
        let server = try SSHServer()
        let previous = ProcessInfo.processInfo.environment["SSH_AUTH_SOCK"]
        let values = try SSHServer.run("/usr/bin/ssh-agent", ["-s"]).split(whereSeparator: { "=;".contains($0) }).map(String.init)
        let path = try #require(values.firstIndex { $0.hasSuffix("SSH_AUTH_SOCK") }.map { values[$0 + 1] })
        let process = try #require(values.firstIndex { $0.hasSuffix("SSH_AGENT_PID") }.flatMap { pid_t(values[$0 + 1]) })
        setenv("SSH_AUTH_SOCK", path, 1)
        defer {
            kill(process, SIGTERM)
            if let previous { setenv("SSH_AUTH_SOCK", previous, 1) } else { unsetenv("SSH_AUTH_SOCK") }
        }
        let login = SSHLogin(endpoint: server.endpoint, user: SSHServer.user, method: .agent)
        await #expect(throws: ConnectionFailure.agentEmpty) { try await connect(SSHTarget(login: login), Answers().make()) }
        try SSHServer.run("/usr/bin/ssh-add", ["-q", server.key("rsa")])
        let connection = try await connect(SSHTarget(login: login), Answers().make())
        #expect(try await connection.execute("echo agent").output == "agent\n")
        await connection.close()
    }
}
