import XCTest
@testable import Sutty

/// The Python servers of Fixtures/servers.py. They need asyncssh, whose interpreter the
/// workflow names in SUTTY_TEST_PYTHON. Without it these tests are skipped, not passed.
struct ScriptedServers {
    struct Ports: Decodable {
        let ssh: Int
        let other: Int
        let telnet: Int
        let silent: Int
        let fingerprint: String
    }

    let ports: Ports
    private let process: Process
    private let input: Pipe

    init() throws {
        guard let python = ProcessInfo.processInfo.environment["SUTTY_TEST_PYTHON"] else {
            throw XCTSkip("NOT TESTED: SUTTY_TEST_PYTHON names no Python with asyncssh")
        }
        let script = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/servers.py")
        process = Process()
        input = Pipe()
        let output = Pipe()
        process.executableURL = URL(fileURLWithPath: python)
        process.arguments = [script.path]
        process.standardInput = input
        process.standardOutput = output
        try process.run()
        ports = try JSONDecoder().decode(Ports.self, from: output.fileHandleForReading.availableData)
    }

    func stop() {
        try? input.fileHandleForWriting.close()
        process.terminate()
        process.waitUntilExit()
    }
}

/// The OpenSSH server of this Mac on loopback, without administrator rights. It accepts only
/// keys made for one test.
final class OpenSSHServer {
    let folder: URL
    private(set) var port = 0
    private var process: Process?
    var user: String { NSUserName() }
    var fingerprint: String {
        execute("/usr/bin/ssh-keygen", ["-lf", folder.path + "/host.pub"]).output.split(separator: " ")[1].description
    }

    init() throws {
        // sshd checks every parent of authorized_keys, so the shared temporary folder does not work.
        folder = URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent("sutty-tests-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        for (name, type, passphrase) in [("ed25519", "ed25519", ""), ("rsa", "rsa", ""), ("locked", "ed25519", "synthetic"),
                                         ("agent", "ed25519", ""), ("stranger", "ed25519", ""), ("host", "ed25519", "")] {
            XCTAssertEqual(execute("/usr/bin/ssh-keygen", ["-q", "-t", type, "-N", passphrase, "-C", "", "-f", key(name)]).status, 0)
        }
        let known = try ["ed25519", "rsa", "locked", "agent"].map { try String(contentsOfFile: key($0) + ".pub", encoding: .utf8) }
        try known.joined().write(toFile: key("authorized_keys"), atomically: true, encoding: .utf8)
        try start()
    }

    func key(_ name: String) -> String { folder.appendingPathComponent(name).path }

    func start(on port: Int? = nil) throws {
        self.port = try port ?? freePort()
        try? FileManager.default.removeItem(atPath: key("pid"))
        try """
            ListenAddress 127.0.0.1
            Port \(self.port)
            HostKey "\(key("host"))"
            PidFile "\(key("pid"))"
            AuthorizedKeysFile "\(key("authorized_keys"))"
            AuthenticationMethods publickey
            PasswordAuthentication no
            KbdInteractiveAuthentication no
            UsePAM no
            PrintMotd no
            PrintLastLog no
            LogLevel ERROR
            MaxStartups 100
            """.write(toFile: key("config"), atomically: true, encoding: .utf8)
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/sbin/sshd")
        process.arguments = ["-D", "-e", "-f", key("config")]
        try process.run()
        self.process = process
        for _ in 0..<100 where !FileManager.default.fileExists(atPath: key("pid")) { Thread.sleep(forTimeInterval: 0.05) }
    }

    /// Ends the listener. Open sessions are separate processes and go on.
    func stop() {
        process?.terminate()
        process?.waitUntilExit()
        process = nil
    }

    func remove() {
        stop()
        try? FileManager.default.removeItem(at: folder)
    }

    func login(_ method: SSHMethod) throws -> SSHLogin {
        SSHLogin(endpoint: try XCTUnwrap(Endpoint(host: "127.0.0.1", port: port)), user: user, method: method)
    }

    private func freePort() throws -> Int {
        let descriptor = socket(AF_INET, SOCK_STREAM, 0)
        defer { close(descriptor) }
        var address = sockaddr_in()
        address.sin_family = sa_family_t(AF_INET)
        address.sin_addr.s_addr = inet_addr("127.0.0.1")
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let result = withUnsafeMutablePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { bind(descriptor, $0, length) == 0 && getsockname(descriptor, $0, &length) == 0 }
        }
        XCTAssertTrue(result)
        return Int(address.sin_port.bigEndian)
    }
}

/// A connection, everything it has shown and everything it has asked.
final class TestConnection: @unchecked Sendable {
    private(set) var backend: TerminalBackend!
    private let lock = NSLock()
    private var data = Data()
    private var list: [SSHShell.Event] = []
    private var questions: [String] = []

    var received: Data { lock.withLock { data } }
    var text: String { String(decoding: received, as: UTF8.self) }
    var events: [SSHShell.Event] { lock.withLock { list } }
    var asked: [String] { lock.withLock { questions } }
    var failure: ConnectionFailure? { events.lazy.compactMap { if case .failed(let reason) = $0 { reason } else { nil } }.first }
    var end: TerminalEnd? { events.lazy.compactMap { if case .ended(let end) = $0 { end } else { nil } }.first }
    var isOpen: Bool { events.contains { if case .opened = $0 { true } else { false } } }

    init(
        _ target: SSHTarget, hosts: KnownHosts, size: TerminalSize = TerminalSize(columns: 100, rows: 30),
        trust: HostKeyDecision = .once, answers: [[String]?] = []
    ) {
        let answers = AnswerList(answers)
        let ask = SSHQuestions { [weak self] key, endpoint in
            self?.note("key \(endpoint) \(key.fingerprint)")
            return trust
        } answer: { [weak self] title, prompts in
            self?.note("\(title): \(prompts.map { $0.text + ($0.isSecret ? "*" : "") }.joined(separator: "|"))")
            return answers.next()
        }
        backend = SSHShell(target, size: size, knownHosts: hosts, questions: ask) { [weak self] in self?.receive($0) } onEvent: { [weak self] in
            self?.note($0)
        }
    }

    init(telnet port: Int, size: TerminalSize = TerminalSize(columns: 100, rows: 30)) {
        backend = TelnetConnection(Endpoint(host: "127.0.0.1", port: port)!, size: size) { [weak self] in self?.receive($0) } onEvent: { [weak self] in
            self?.note($0)
        }
    }

    private func receive(_ chunk: ArraySlice<UInt8>) { lock.withLock { data.append(contentsOf: chunk) } }
    private func note(_ event: SSHShell.Event) { lock.withLock { list.append(event) } }
    private func note(_ question: String) { lock.withLock { questions.append(question) } }

    func send(_ text: String) { backend.write(Array(text.utf8)) }
    func close() async { await backend.close() }

    /// Commands compute the expected text, because the terminal also echoes the command.
    func expect(_ command: String?, _ expected: String, seconds: Double = 20, file: StaticString = #filePath, line: UInt = #line) async {
        if let command { send(command + "\r") }
        guard await wait(seconds, { received.range(of: Data(expected.utf8)) != nil }) else {
            return XCTFail("No \(expected) in:\n\(text.suffix(1200).debugDescription)\n\(events)", file: file, line: line)
        }
    }

    /// Waits until the attempt has succeeded or failed.
    func settle(_ seconds: Double = 30) async { _ = await wait(seconds) { isOpen || failure != nil } }
    func finish(_ seconds: Double = 15) async { _ = await wait(seconds) { end != nil } }

    private func wait(_ seconds: Double, _ condition: () -> Bool) async -> Bool {
        let limit = Date().addingTimeInterval(seconds)
        while Date() < limit {
            if condition() { return true }
            try? await Task.sleep(for: .milliseconds(30))
        }
        return condition()
    }
}

private final class AnswerList: @unchecked Sendable {
    private let lock = NSLock()
    private var answers: [[String]?]
    init(_ answers: [[String]?]) { self.answers = answers }
    func next() -> [String]? { lock.withLock { answers.isEmpty ? nil : answers.removeFirst() } }
}

func temporaryHosts() -> KnownHosts {
    KnownHosts(file: FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString)/known-hosts.json"))
}
