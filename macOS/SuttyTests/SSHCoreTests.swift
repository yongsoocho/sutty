import Foundation
import Testing
@testable import Sutty

@Suite(.timeLimit(.minutes(1)))
struct SSHCoreTests {
    let server: SSHServer

    init() throws { server = try SSHServer() }

    private func open(_ target: SSHTarget? = nil) async throws -> SSHConnection {
        let connection = try await connect(target ?? SSHTarget(login: server.login()), Answers().make())
        connection.watch { _ in }
        return connection
    }

    @Test(arguments: ["ed25519", "rsa", "ecdsa"])
    func signsInWithEachKeyType(_ key: String) async throws {
        let connection = try await open(SSHTarget(login: server.login(key)))
        let result = try await connection.execute("printf hello; printf problem >&2; exit 3")
        #expect(result.output == "hello")
        #expect(result.error == "problem")
        #expect(result.status == 3)
        #expect(connection.agreement.serverVersion.contains("OpenSSH"))
        await connection.close()
    }

    @Test func asksForThePassphraseOfALockedKey() async throws {
        let answers = Answers()
        let connection = try await connect(SSHTarget(login: server.login("locked")), answers.make(answers: ["synthetic"]))
        #expect(answers.questions.contains { $0.contains("passphrase") })
        await connection.close()
        await #expect(throws: ConnectionFailure.passphrase) {
            try await connect(SSHTarget(login: server.login("locked", passphrase: "wrong")), Answers().make())
        }
    }

    /// libssh2 cannot finish a keep-alive that went out only in part. A socket that is ready for writing always takes a whole one.
    @Test func aReadySocketTakesAWholeKeepAlive() throws {
        let port = try SSHServer.freePort(), listener = try NetworkSocket.listen(host: "127.0.0.1", port: port)
        let writer = try NetworkSocket.connect(to: #require(Endpoint(host: "127.0.0.1", port: port)), until: Date(timeIntervalSinceNow: 5), wake: Wake(), isCancelled: { false })
        var pending = [pollfd(fd: listener, events: Int16(POLLIN), revents: 0)]
        try #require(poll(&pending, 1, 5_000) == 1)
        let reader = accept(listener, nil, nil)
        defer { [listener, writer, reader].forEach { close($0) } }
        var block = [UInt8](repeating: 1, count: 64 * 1024), rounds = 0
        for _ in 0..<20_000 where rounds < 10 {
            // The upload fills the buffer until not one byte more goes in.
            while write(writer, block, block.count) > 0 {}
            while write(writer, block, 1) > 0 {}
            _ = read(reader, &block, 4_096)
            var ready = [pollfd(fd: writer, events: Int16(POLLOUT), revents: 0)]
            guard poll(&ready, 1, 0) > 0 else { continue }
            #expect(write(writer, block, 256) == 256)
            rounds += 1
        }
        #expect(rounds == 10)
    }

    /// Keep-alives every second while the connection is busy.
    @Test func aBusyUploadSurvivesItsKeepAlives() async throws {
        let connection = try await open(SSHTarget(login: server.login(), keepAliveSeconds: 1)), path = server.folder.path + "/busy"
        let sftp = try await SFTPSession.open(on: connection)
        try await sftp.perform { sftp in
            let block = [UInt8](repeating: 7, count: 512 * 1024), end = Date(timeIntervalSinceNow: 5)
            try sftp.withFile(path, .create) { file in
                while Date() < end {
                    file.seek(to: 0)
                    for _ in 0..<50 { try block.withUnsafeBytes { try file.write($0) } }
                }
            }
        }
        #expect(connection.isOpen)
        #expect(try await connection.execute("echo alive").output == "alive\n")
        await connection.close()
    }

    /// With no file left for its pipe, a job cannot be woken, but it still ends when it is cancelled.
    @Test func aJobWithoutAPipeCanBeCancelled() async throws {
        let connection = try await open(), job = SSHJob(wake: Wake { _ in -1 }), began = Date()
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.3) { job.cancel() }
        await withCheckedContinuation { done in
            connection.start(job, name: "test") { job in
                while !job.isCancelled { connection.pause(job, until: Date(timeIntervalSinceNow: 30), watchesServer: false) }
                done.resume()
            }
        }
        #expect(Date().timeIntervalSince(began) < 3)
        await connection.close()
    }

    /// The app raised its limit when it started. More than the system allows changes nothing.
    @Test func theAppMayOpenManyFiles() {
        func limit() -> rlimit {
            var files = rlimit()
            getrlimit(RLIMIT_NOFILE, &files)
            return files
        }
        #expect(limit().rlim_cur >= min(limit().rlim_max, 10_240))
        let before = limit().rlim_cur
        Main.raiseFileLimit(to: .max)
        #expect(limit().rlim_cur >= before)
    }

    @Test func knowsWhichKeysNeedAPassphrase() {
        for name in ["ed25519", "rsa", "ecdsa"] { #expect(!PrivateKey.isEncrypted(file: server.key(name))) }
        #expect(PrivateKey.isEncrypted(file: server.key("locked")) && !PrivateKey.isEncrypted(file: server.key("missing")))
    }

    @Test func refusesAStrangerAndAnUntrustedServer() async throws {
        await #expect(throws: ConnectionFailure.rejected) { try await connect(SSHTarget(login: server.login("stranger")), Answers().make()) }
        await #expect(throws: ConnectionFailure.hostKeyRefused) { try await connect(SSHTarget(login: server.login()), Answers().make(trust: .cancel)) }
        var pinned = SSHTarget(login: server.login())
        pinned.requiredHostKey = "SHA256:AAAA"
        let failure = await #expect(throws: ConnectionFailure.self) { try await connect(pinned, Answers().make()) }
        #expect(failure?.code == "HOST_KEY_REJECTED")
    }

    @Test func remembersASavedKeyAndReplacesAChangedOneOnlyWithAReason() async throws {
        let hosts = KnownHosts(file: server.folder.appendingPathComponent("known.json"))
        let first = Answers()
        await (try connect(SSHTarget(login: server.login()), first.make(trust: .save), knownHosts: hosts)).close()
        #expect(first.questions == ["trust \(server.endpoint)"])
        let second = Answers()
        await (try connect(SSHTarget(login: server.login()), second.make(), knownHosts: hosts)).close()
        #expect(second.questions.isEmpty)

        // The same address with another key.
        let real = try #require(try hosts.key(for: server.endpoint))
        try hosts.remove(server.endpoint)
        let other = HostKey(data: Data(real.data.dropLast() + [real.data.last! ^ 1]))
        try hosts.trust(other, for: server.endpoint)
        let failure = await #expect(throws: ConnectionFailure.self) {
            try await connect(SSHTarget(login: server.login()), Answers().make(), knownHosts: hosts)
        }
        #expect(failure?.code == "HOST_KEY_CHANGED")
        #expect(try hosts.key(for: server.endpoint) == other)
        await (try connect(SSHTarget(login: server.login()), Answers().make(reason: "planned"), knownHosts: hosts)).close()
        #expect(try hosts.key(for: server.endpoint) == real)
        #expect(try hosts.activity().first?.kind == .rotated)
        #expect(try hosts.activity().first?.reason == "planned")
    }

    @Test func runsManyThingsOnOneConnection() async throws {
        let connection = try await open()
        let output = Collected()
        let shell = SSHShell(connection, size: TerminalSize(columns: 80, rows: 24), onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.isOpen }
        shell.write(Array("echo shell-$((40+2)); stty size\n".utf8))
        try await output.wait { $0.text.contains("shell-42") && $0.text.contains("24 80") }
        shell.resize(to: TerminalSize(columns: 100, rows: 30))
        async let sleepers: [CommandResult] = withThrowingTaskGroup(of: CommandResult.self) { group in
            for number in 0..<8 { group.addTask { try await connection.execute("sleep 0.3; echo \(number)") } }
            return try await group.reduce(into: []) { $0.append($1) }
        }
        let big = try await connection.execute("head -c 3000000 /dev/zero | tr '\\0' x")
        #expect(big.output.count == 3_000_000)
        let results = try await sleepers
        #expect(Set(results.map(\.output.trimmed)) == Set((0..<8).map(String.init)))
        shell.write(Array("stty size; exit 7\n".utf8))
        try await output.wait { $0.end != nil }
        #expect(output.text.contains("30 100"))
        #expect(output.end == .exited(7))
        await connection.close()
    }

    @Test func cancellingACommandLeavesTheConnectionUsable() async throws {
        let connection = try await open()
        let task = Task { try await connection.execute("sleep 30") }
        try await Task.sleep(for: .milliseconds(300))
        task.cancel()
        let started = Date()
        await #expect(throws: ConnectionFailure.cancelled) { try await task.value }
        #expect(Date().timeIntervalSince(started) < 3)
        #expect(try await connection.execute("echo ok").output == "ok\n")
        await connection.close()
        await #expect(throws: ConnectionFailure.self) { try await connection.execute("echo no") }
    }

    /// One command must not block the ones after it for good.
    @MainActor @Test func theCommandPageGoesOn() async throws {
        let session = SSHSession(SSHRequest(target: SSHTarget(login: server.login())))
        try await session.connect(Answers().make(), knownHosts: KnownHosts(file: server.folder.appendingPathComponent("known-page")))
        let runner = CommandRunner(session)
        #expect(await runner.run("cat; echo read").output == "read\n", "A command gets an empty input")
        #expect(await runner.run("cd /usr && ls").output.contains("bin"))
        #expect(runner.directory == "~", "A line that goes on is for the shell")

        let endless = Task { await runner.run("sleep 30") }
        while runner.cells.last?.isRunning != true { try await Task.sleep(for: .milliseconds(10)) }
        try await Task.sleep(for: .milliseconds(200))
        runner.stop()
        #expect(await endless.value.signal == "CANCELLED")
        #expect(await runner.run("echo next").output == "next\n")
        // Going to a folder can be stopped as well, and changes nothing then. What waits behind it runs afterwards.
        let going = Task { await runner.run("cd /usr") }
        while runner.cells.last?.isRunning != true { await Task.yield() }
        runner.stop()
        let waiting = Task { await runner.run("echo waited") }
        #expect(await going.value.signal == "CANCELLED" && runner.directory == "~")
        #expect(await waiting.value.output == "waited\n")

        // The folder it was in is gone.
        let folder = server.folder.path + "/gone"
        try FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: false)
        #expect(await runner.run("cd \(folder)").isSuccess && runner.directory.hasSuffix("/gone"))
        try FileManager.default.removeItem(atPath: folder)
        #expect(await runner.run("echo lost").error.contains("gone"), "It says why")
        #expect(await runner.run("cd /").isSuccess && runner.directory == "/")
        // Closing the tab ends what runs and starts nothing that waits.
        let last = Task { await runner.run("sleep 30") }
        while runner.cells.last?.isRunning != true { try await Task.sleep(for: .milliseconds(10)) }
        let never = Task { await runner.run("echo never") }
        try await Task.sleep(for: .milliseconds(100))
        runner.close()
        #expect(await last.value.signal == "CANCELLED")
        #expect(await never.value.signal == "CANCELLED")
        await session.close()
    }

    /// Logging out in the terminal used to break off what was being copied beside it.
    @MainActor @Test func leavingTheShellKeepsTheConnectionForTransfers() async throws {
        let session = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: server.login())))), size = 120_000_000
        let browser = try #require(session.files), source = server.folder.path + "/big", folder = server.folder.path + "/up"
        try FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: false)
        #expect(FileManager.default.createFile(atPath: source, contents: Data(count: size)))
        // Keep the test inside its fixture instead of opening the user’s Downloads folder.
        await browser.local.open(server.folder.path)
        try await session.connect(Answers().make())
        SettingsStore.shared.change { $0.sftpConflictPolicy = "Skip" }
        var hasEnded = false
        session.onEnded = { hasEnded = true }
        let upload = Task { await browser.upload([source], to: folder) }
        while browser.rows.first?.state != .running { try await Task.sleep(for: .milliseconds(5)) }
        session.type("exit\r")
        while !hasEnded { try await Task.sleep(for: .milliseconds(5)) }
        #expect(session.state == .closed && session.ssh?.isConnected == true)
        await upload.value
        #expect(browser.rows.first?.state == .completed)
        #expect(try FileManager.default.attributesOfItem(atPath: folder + "/big")[.size] as? Int == size)
        await session.close()
        #expect(session.ssh?.isConnected == false)
    }

    @Test func browsesAndChangesFiles() async throws {
        let connection = try await open()
        let folder = server.folder.appendingPathComponent("files").path
        let session = try await SFTPSession.open(on: connection)
        let content = [UInt8]((0..<1_500_000).map { UInt8(truncatingIfNeeded: $0 &* 31) })
        try await session.perform { sftp in
            #expect(try sftp.realPath(".").hasPrefix("/"))
            #expect(try sftp.attributesIfPresent(folder) == nil)
            try sftp.makeDirectory(folder)
            let file = RemotePath.join(folder, "한글 파일.bin")
            try sftp.withFile(file, .create) { remote in try content.withUnsafeBytes { try remote.write($0) } }
            #expect(throws: SFTPError.self) { try sftp.withFile(file, .create) { _ in } }
            var read: [UInt8] = []
            try sftp.withFile(file, .read) { remote in
                var buffer = [UInt8](repeating: 0, count: 200_000)
                while case let count = try remote.read(into: &buffer), count > 0 { read += buffer[..<count] }
            }
            #expect(read == content)
            try sftp.setPermissions(0o600, of: file)
            try sftp.setModified(Date(timeIntervalSince1970: 1_000_000_000), of: file)
            let attributes = try sftp.attributes(file)
            #expect(attributes.size == UInt64(content.count))
            #expect(attributes.mode == 0o600)
            #expect(attributes.modified == Date(timeIntervalSince1970: 1_000_000_000))
            let second = RemotePath.join(folder, "second")
            try sftp.withFile(second, .create) { _ in }
            #expect(throws: SFTPError(.exists, second)) { try sftp.rename(file, to: second) }
            #expect(try sftp.replace(file, at: second))
            let items = try sftp.list(folder)
            #expect(items.map(\.name) == ["second"])
            #expect(items.first?.owner == SSHServer.user)
            #expect(try sftp.freeSpace(at: folder) ?? 0 > 0)
            #expect(throws: SFTPError.self) { try sftp.removeDirectory(folder) }
            try sftp.removeFile(second)
            try sftp.removeDirectory(folder)
        }
        session.close()
        await connection.close()
    }

    @Test func forwardsPortsBothWaysAndAsAProxy() async throws {
        let connection = try await open()
        let ports = try (0..<3).map { _ in try SSHServer.freePort() }
        let states = Collected()
        let runner = TunnelRunner(connection, log: SessionLog(session: UUID(), title: "t", endpoint: "t")) { _, state, _ in states.tunnel(state) }
        // Each tunnel leads back to the SSH server, whose first line is easy to know.
        runner.start(Tunnel(id: UUID(), rule: HostTunnel(.local, bindPort: ports[0], destinationPort: server.port)))
        runner.start(Tunnel(id: UUID(), rule: HostTunnel(.remote, bindPort: ports[1], destinationPort: server.port)))
        let dynamic = Tunnel(id: UUID(), rule: HostTunnel(.dynamic, bindPort: ports[2]))
        runner.start(dynamic)
        try await states.wait { $0.running == 3 }
        for port in ports[0...1] {
            #expect(try await SSHTarget(login: SSHLogin(endpoint: Endpoint(host: "127.0.0.1", port: port)!, user: SSHServer.user, method: server.login().method)).echo())
        }
        for route in [SSHRoute.socks5(ProxyServer(host: "127.0.0.1", port: ports[2])), .socks4(ProxyServer(host: "127.0.0.1", port: ports[2]))] {
            #expect(try await SSHTarget(login: server.login(), route: route).echo())
        }
        runner.stop(dynamic.id)
        try await states.wait { $0.stopped == 1 }
        await #expect(throws: ConnectionFailure.self) {
            try await connect(SSHTarget(login: server.login(), route: .socks5(ProxyServer(host: "127.0.0.1", port: ports[2]))), Answers().make())
        }
        await connection.close()
    }

    /// The port stays open, and the user learns that nothing answers behind it.
    @Test func reportsADestinationThatRefuses() async throws {
        let connection = try await open()
        let ports = try (0..<3).map { _ in try SSHServer.freePort() }
        let states = Collected(), failed = Collected()
        let runner = TunnelRunner(connection, log: SessionLog(session: UUID(), title: "t", endpoint: "t")) { _, state, problem in
            (problem == .connection ? failed : states).tunnel(state)
        }
        runner.start(Tunnel(id: UUID(), rule: HostTunnel(.local, bindPort: ports[0], destinationPort: ports[2])))
        runner.start(Tunnel(id: UUID(), rule: HostTunnel(.remote, bindPort: ports[1], destinationPort: ports[2])))
        try await states.wait { $0.running == 2 }
        for port in ports[0...1] {
            let socket = try NetworkSocket.connect(to: Endpoint(host: "127.0.0.1", port: port)!, until: .now + 5, wake: Wake(), isCancelled: { false })
            defer { Darwin.close(socket) }
            let count = failed.running
            try await failed.wait { $0.running > count }
        }
        #expect(states.stopped == 0)
        await connection.close()
    }

    @Test func goesThroughAJumpHostAndAProxyCommand() async throws {
        #expect(try await SSHTarget(login: server.login(), route: .jump(server.login("rsa"))).echo())
        #expect(try await SSHTarget(login: server.login(), route: .command("/usr/bin/nc %h %p")).echo())
        let failure = await #expect(throws: ConnectionFailure.self) {
            try await connect(SSHTarget(login: server.login(), route: .command("echo no way >&2; exit 1")), Answers().make())
        }
        #expect(failure?.reason.english.contains("no way") == true)
        await #expect(throws: ConnectionFailure.directBlocked) {
            try await connect(SSHTarget(login: server.login(), requiresRoute: true), Answers().make())
        }
    }

    /// Only the proxy knows server.invalid, so an answer from it came through the proxy.
    @Test func goesThroughEachKindOfProxy() async throws {
        let servers = try ScriptedServers()
        defer { servers.stop() }
        var hidden = server.login()
        hidden.endpoint = try #require(Endpoint(host: "server.invalid", port: server.endpoint.port))
        let proxy = ProxyServer(host: "127.0.0.1", port: servers.ports.proxy, user: "proxy", password: "synthetic 비밀")
        for route in [SSHRoute.http(proxy), .socks4(proxy), .socks5(proxy)] {
            #expect(try await SSHTarget(login: hidden, route: route).echo())
            #expect(try await SSHTarget(login: server.login(), route: route, requiresRoute: true).echo())
        }
        var stranger = proxy
        stranger.user = "stranger"
        for route in [SSHRoute.http(stranger), .socks4(stranger), .socks5(stranger), .http(.init(host: "127.0.0.1", port: proxy.port))] {
            await #expect(throws: ConnectionFailure.route(route.kind, .proxyRejected)) { try await connect(SSHTarget(login: hidden, route: route), Answers().make()) }
        }
        hidden.endpoint = try #require(Endpoint(host: "other.invalid", port: 22))
        for (route, reason) in [(SSHRoute.http(proxy), "403"), (.socks4(proxy), "91"), (.socks5(proxy), "not allowed")] {
            let failure = await #expect(throws: ConnectionFailure.self) { try await connect(SSHTarget(login: hidden, route: route), Answers().make()) }
            #expect(failure?.reason.english.contains(reason) == true)
        }
    }

    @Test func noticesALostConnection() async throws {
        let connection = try await connect(SSHTarget(login: server.login(), keepAliveSeconds: 0), Answers().make())
        let lost = Collected()
        connection.watch { _ in lost.tunnel(.stopped) }
        await #expect(throws: ConnectionFailure.lost) { try await connection.execute("kill -9 $PPID") }
        try await lost.wait { $0.stopped == 1 }
        await connection.close()
    }
}

private extension SSHTarget {
    func echo() async throws -> Bool {
        let connection = try await connect(self, Answers().make())
        connection.watch { _ in }
        let output = try await connection.execute("echo through").output
        await connection.close()
        return output == "through\n"
    }
}

/// What came from a shell or a tunnel so far.
final class Collected: @unchecked Sendable {
    private let lock = NSLock()
    private var bytes: [UInt8] = []
    private(set) var isOpen = false
    private(set) var end: TerminalEnd?
    private(set) var running = 0
    private(set) var stopped = 0
    /// Only the end is kept of more than this.
    private let limit: Int
    var text: String { lock.withLock { String(decoding: bytes, as: UTF8.self) } }

    init(limit: Int = .max) { self.limit = limit }

    func add(_ data: ArraySlice<UInt8>) {
        lock.withLock {
            bytes += data
            if bytes.count > limit { bytes.removeFirst(bytes.count - limit) }
        }
    }
    func forget() { lock.withLock { bytes = [] } }
    func event(_ event: SSHShell.Event) {
        lock.withLock {
            switch event {
            case .opened: isOpen = true
            case .ended(let end): self.end = end
            case .failed: break
            }
        }
    }
    func tunnel(_ state: Tunnel.State) {
        lock.withLock {
            if state == .running { running += 1 }
            if state == .stopped { stopped += 1 }
        }
    }

    func wait(_ condition: (Collected) -> Bool, sourceLocation: SourceLocation = #_sourceLocation) async throws {
        for _ in 0..<500 {
            if condition(self) { return }
            try await Task.sleep(for: .milliseconds(20))
        }
        Issue.record("Nothing happened. Text so far: \(text.suffix(300))", sourceLocation: sourceLocation)
        throw CancellationError()
    }
}
