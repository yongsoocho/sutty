import Foundation
@testable import Sutty

/// The OpenSSH server of this Mac on loopback, without administrator rights. It accepts only
/// keys made for one test, and everything it needs is in a folder that goes away with it.
final class SSHServer: @unchecked Sendable {
    let folder: URL
    let port: Int
    private let process: Process
    static var user: String { NSUserName() }
    /// Opens the key "locked", which exists only while a test runs.
    static let phrase = "synthetic"

    init(extra: String = "", offersSFTP: Bool = true) throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("sutty-sshd-\(UUID().uuidString.prefix(8))")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false, attributes: [.posixPermissions: 0o700])
        for (name, type, passphrase) in [("ed25519", "ed25519", ""), ("rsa", "rsa", ""), ("ecdsa", "ecdsa", ""), ("locked", "ed25519", Self.phrase),
                                         ("stranger", "ed25519", ""), ("host", "ed25519", "")] {
            try Self.run("/usr/bin/ssh-keygen", ["-q", "-t", type, "-N", passphrase, "-C", "", "-f", folder.appendingPathComponent(name).path])
        }
        self.folder = folder
        let known = try ["ed25519", "rsa", "ecdsa", "locked"].map { try String(contentsOf: folder.appendingPathComponent($0 + ".pub"), encoding: .utf8) }
        try known.joined().write(to: folder.appendingPathComponent("authorized_keys"), atomically: true, encoding: .utf8)
        // Another server can take the free port first. Then this one ends at once and gets a new port.
        var started: (Int, Process)?
        for _ in 0..<5 where started == nil {
            let port = try Self.freePort()
            try """
                ListenAddress 127.0.0.1
                Port \(port)
                HostKey "\(folder.path)/host"
                PidFile "\(folder.path)/pid"
                AuthorizedKeysFile "\(folder.path)/authorized_keys"
                StrictModes no
                AuthenticationMethods publickey
                PasswordAuthentication no
                KbdInteractiveAuthentication no
                UsePAM no
                PrintMotd no
                LogLevel ERROR
                MaxStartups 50
                MaxSessions 40
                \(offersSFTP ? "Subsystem sftp internal-sftp" : "")
                \(extra)
                """.write(to: folder.appendingPathComponent("config"), atomically: true, encoding: .utf8)
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/sbin/sshd")
            process.arguments = ["-D", "-e", "-f", folder.path + "/config"]
            process.standardError = FileHandle.nullDevice
            try process.run()
            for _ in 0..<200 where process.isRunning && !FileManager.default.fileExists(atPath: folder.path + "/pid") { usleep(20_000) }
            if process.isRunning, FileManager.default.fileExists(atPath: folder.path + "/pid") { started = (port, process) } else { process.terminate() }
        }
        guard let started else { throw CocoaError(.executableNotLoadable) }
        (port, process) = started
    }

    deinit {
        process.terminate()
        try? FileManager.default.removeItem(at: folder)
    }

    /// New connections are refused from now on.
    func stop() {
        process.terminate()
        process.waitUntilExit()
    }

    func key(_ name: String) -> String { folder.appendingPathComponent(name).path }
    var endpoint: Endpoint { Endpoint(host: "127.0.0.1", port: port)! }
    func login(_ key: String = "ed25519", passphrase: String = "") -> SSHLogin {
        SSHLogin(endpoint: endpoint, user: Self.user, method: .key(path: self.key(key), passphrase: passphrase))
    }

    static func freePort() throws -> Int {
        let descriptor = try NetworkSocket.listen(host: "127.0.0.1", port: 0)
        defer { close(descriptor) }
        var address = sockaddr_in()
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        _ = withUnsafeMutablePointer(to: &address) { $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { getsockname(descriptor, $0, &length) } }
        return Int(UInt16(bigEndian: address.sin_port))
    }

    @discardableResult
    static func run(_ program: String, _ arguments: [String]) throws -> String {
        let process = Process(), output = Pipe()
        process.executableURL = URL(fileURLWithPath: program)
        process.arguments = arguments
        process.standardOutput = output
        try process.run()
        let data = output.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        return String(decoding: data, as: UTF8.self)
    }
}

/// Answers every question of a connection in one way, and remembers what was asked.
final class Answers: @unchecked Sendable {
    private let lock = NSLock()
    private var asked: [String] = []
    var questions: [String] { lock.withLock { asked } }

    func note(_ text: String) { lock.withLock { asked.append(text) } }

    func make(trust: HostKeyDecision = .once, reason: String? = nil, answers: [String]? = nil) -> SSHQuestions {
        SSHQuestions(trust: { [self] _, endpoint in
            note("trust \(endpoint)")
            return trust
        }, replace: { [self] _, _, endpoint in
            note("replace \(endpoint)")
            return reason
        }, answer: { [self] title, prompts in
            note("answer \(prompts.map(\.text).joined(separator: ","))")
            return answers
        })
    }
}

func connect(_ target: SSHTarget, _ questions: SSHQuestions, knownHosts: KnownHosts? = nil) async throws -> SSHConnection {
    let hosts = knownHosts ?? KnownHosts(file: FileManager.default.temporaryDirectory.appendingPathComponent("known-\(UUID().uuidString).json"))
    let connector = SSHConnector(target: target, job: SSHJob(), knownHosts: hosts, questions: questions,
                                 log: SessionLog(session: UUID(), title: "test", endpoint: "test"))
    return try await withCheckedThrowingContinuation { continuation in
        Thread.detachNewThread { continuation.resume(with: Result { try connector.connect() }) }
    }
}
