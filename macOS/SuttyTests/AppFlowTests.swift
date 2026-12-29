import AppKit
import Testing
@testable import Sutty

/// Whole starts with arguments, from the parser to the tab, with real servers. The dialogs are the
/// app's own and are answered as a user would.
@MainActor
@Suite(.serialized, .timeLimit(.minutes(2)))
struct AppFlowTests {
    private let model = AppModel.shared
    init() { _ = NSApplication.shared }

    /// Answers the dialogs that open until the work is done, and returns their titles.
    private func answering(_ answers: [String: DialogCenter.Answer], _ work: () async -> Void) async -> [String] {
        var titles: [String] = []
        let answerer = Task {
            while !Task.isCancelled {
                if let dialog = DialogCenter.shared.current {
                    titles.append(dialog.title)
                    DialogCenter.shared.reply(answers[dialog.title] ?? .close)
                }
                try? await Task.sleep(for: .milliseconds(20))
            }
        }
        await work()
        answerer.cancel()
        await answerer.value
        return titles
    }

    private func launch(_ arguments: [String], _ answers: [String: DialogCenter.Answer] = [:]) async -> (LaunchRun, [String]) {
        let run = LaunchRun()
        let titles = await answering(answers) { await model.run(LaunchRequest.parse(arguments), run) }
        return (run, titles)
    }

    private func trusted(offersSFTP: Bool = true) throws -> SSHServer {
        let server = try SSHServer(offersSFTP: offersSFTP)
        let line = try String(contentsOfFile: server.key("host.pub"), encoding: .utf8).split(separator: " ")
        try KnownHosts.shared.trust(HostKey(data: #require(Data(base64Encoded: String(line[1])))), for: server.endpoint)
        return server
    }

    private var credentials: String { T("이번 연결의 인증", "Connection credentials") }

    @Test func anSSHTabGivesItsResultWhenItCloses() async throws {
        let server = try trusted()
        let (run, titles) = await launch(["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", server.key("ed25519")], [:])
        #expect(titles == [T("호스트 저장", "Save host")], "A key without a passphrase needs no question")
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(run.exit == .success && session.state == .open && session.ssh?.isConnected == true)
        async let result = run.result
        await model.close(session.id)
        #expect(await result == .success)
        #expect(model.workspace.sessions[session.id] == nil)
    }

    /// Asking again used to save the same server twice, and its tab did not know that the server is a production one.
    @Test func aSavedServerIsNotOfferedAgain() async throws {
        let server = try trusted(), arguments = ["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", server.key("ed25519")]
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username) = ("Front", "127.0.0.1", server.port, SSHServer.user)
        (host.authMethod, host.privateKeyPath, host.environment) = (.key, server.key("ed25519"), .production)
        let saved = try HostStore.shared.save(host)
        defer { _ = try? HostStore.shared.delete(saved.id) }
        let (run, titles) = await launch(arguments)
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(titles.isEmpty && session.displayName == "Front" && session.ssh?.request.hostID == saved.id)
        #expect(MultiCommand.isProduction(session))
        #expect(try HostStore.shared.all().filter { $0.identity == saved.identity }.count == 1)

        // Filed differently while it is open.
        #expect(try HostStore.shared.organize(#require(try HostStore.shared.host(saved.id)), name: "Back", group: "", tags: [], environment: .staging))
        model.organized(saved.id)
        #expect(session.displayName == "Back" && !MultiCommand.isProduction(session))
        await model.close(session.id)

        // Another way in is not the saved host, but the server is not offered again either.
        let other = await launch(Array(arguments.dropLast()) + [server.key("rsa")])
        let second = try #require(other.0.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(other.1.isEmpty && second.ssh?.isConnected == true && second.ssh?.request.hostID == nil)
        await model.close(second.id)
    }

    /// A command that was filled in for one tab must not run in the tab that takes its place.
    @Test func aCommandStaysWithItsTab() async throws {
        let first = try #require(await model.openLocal(.bash)), second = try #require(await model.openLocal(.bash))
        for _ in 0..<200 where first.state != .open || second.state != .open { try await Task.sleep(for: .milliseconds(20)) }
        let command = SavedCommand(id: -1, name: "x", text: "echo wrong-$((6*7))")
        let panel = CommandPanel(target: first, model: model)
        await model.close(first.id)
        for _ in 0..<200 where first.state != .closed { try await Task.sleep(for: .milliseconds(20)) }
        #expect(model.workspace.activeSession === second)
        let titles = await answering([:]) {
            _ = await panel.run(command, command.text)
            try? await Task.sleep(for: .seconds(1))
        }
        #expect(titles == [T("명령 실행 실패", "Command failed")])
        #expect(!second.view.visibleText.contains("wrong-42"))
        await model.close(second.id)
    }

    /// The open panel stays before, during and after a connection.
    @Test func aConnectionLeavesTheOpenPanel() async throws {
        let server = try trusted()
        model.open(.transfers)
        defer { model.closePage() }
        let (run, _) = await launch(["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", server.key("ed25519")], [credentials: .primary])
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(session.ssh?.isConnected == true && model.page == .transfers && model.workspace.activeSession === session)
        await model.close(session.id)
        #expect(model.page == .transfers)
    }

    /// After a connection the form is empty of everything that belongs to that host.
    @Test func theNextServerGetsNothingOfTheLast() async throws {
        let server = try trusted(), form = model.home
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username) = ("First", "127.0.0.1", server.port, SSHServer.user)
        (host.authMethod, host.privateKeyPath) = (.key, server.key("locked"))
        host.tunnels = [HostTunnel(.dynamic, bindPort: try SSHServer.freePort()), HostTunnel(.dynamic, bindPort: try SSHServer.freePort())]
        let saved = try HostStore.shared.save(host)
        defer { _ = try? HostStore.shared.delete(saved.id) }
        model.edit(try saved.request(route: .profile, hosts: .shared, vault: .hosts))
        form.passphrase = SSHServer.phrase
        let before = Set(model.workspace.sessions.keys)
        _ = await answering([:]) { await form.submit() }
        let session = try #require(model.workspace.sessions.values.first { !before.contains($0.id) })
        #expect(session.ssh?.isConnected == true && session.ssh?.request.hostID == saved.id)
        #expect(form.hostID == nil && form.credentialID == nil && form.passphrase.isEmpty && form.password.isEmpty)
        form.host = "other.example"
        let next = try form.request()
        #expect(next.hostID == nil && next.target.tunnels.isEmpty && !next.savesHost)
        #expect(try HostStore.shared.host(saved.id)?.host == "127.0.0.1")
        form.host = ""
        await model.close(session.id)
    }

    /// The form stays open while it connects. It is emptied at once, and what is typed meanwhile is for the next connection.
    @Test func whatIsTypedWhileConnectingStays() async throws {
        let server = try trusted(), form = model.home
        (form.host, form.port, form.user, form.keyPath) = ("127.0.0.1", String(server.port), SSHServer.user, server.key("locked"))
        form.choose(.key)
        form.passphrase = SSHServer.phrase
        let before = Set(model.workspace.sessions.keys)
        _ = await answering([:]) {
            async let submitted: Void = form.submit()
            while !form.isConnecting { await Task.yield() }
            #expect(form.passphrase.isEmpty)
            form.passphrase = "typed later"
            await submitted
        }
        let session = try #require(model.workspace.sessions.values.first { !before.contains($0.id) })
        #expect(session.ssh?.isConnected == true && form.passphrase == "typed later")
        form.clearSecrets()
        (form.host, form.keyPath) = ("", "")
        await model.close(session.id)
    }

    /// Every try used to leave another dead tab, until there was no room for a new one.
    @Test func aFailedReconnectLeavesOneTab() async throws {
        let server = try trusted()
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username) = ("Down", "127.0.0.1", server.port, SSHServer.user)
        (host.authMethod, host.privateKeyPath) = (.key, server.key("ed25519"))
        let saved = try HostStore.shared.save(host)
        defer { _ = try? HostStore.shared.delete(saved.id) }
        let (run, _) = await launch(["--host", saved.id])
        let old = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        server.stop()
        _ = try? await old.ssh?.connection?.execute("kill -9 $PPID")
        while !model.canReconnect(old) { try await Task.sleep(for: .milliseconds(20)) }
        let before = Set(model.workspace.sessions.keys)
        _ = await answering([T("새 SSH 셸 열기", "Open a new SSH shell"): .primary]) { await model.reconnect(old) }
        #expect(Set(model.workspace.sessions.keys) == before && model.workspace.activeSession === old)
        await model.close(old.id)
    }

    @Test func anSFTPAddressOpensFilesOnly() async throws {
        let server = try trusted()
        // An address has no place for a key, so the agent's or a password would be asked for.
        let (run, titles) = await launch(["sftp://\(SSHServer.user)@127.0.0.1:\(server.port)/tmp"])
        #expect(titles == [credentials] && run.exit == .cancelled && run.sessionID == nil)
    }

    private func files(_ server: SSHServer, _ run: LaunchRun) -> SSHRequest {
        SSHRequest(target: SSHTarget(login: server.login()), mode: .filesOnly, initialPath: "/tmp")
    }

    @Test(arguments: [true, false]) func filesOnlyNeedsSFTP(_ offersSFTP: Bool) async throws {
        let server = try trusted(offersSFTP: offersSFTP), run = LaunchRun()
        _ = await answering([:]) { await model.open(files(server, run), launch: run) }
        #expect(run.exit == (offersSFTP ? .success : .connection))
        if let id = run.sessionID { await model.close(id) }
    }

    /// Whoever started the tab waits for the reconnected one, not for a tab that has gone.
    @Test func areconnectedTabKeepsItsCaller() async throws {
        let server = try trusted()
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username) = ("Again", "127.0.0.1", server.port, SSHServer.user)
        (host.authMethod, host.privateKeyPath) = (.key, server.key("ed25519"))
        let saved = try HostStore.shared.save(host)
        defer { _ = try? HostStore.shared.delete(saved.id) }
        let (run, _) = await launch(["--host", saved.id], [credentials: .primary])
        let old = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        async let result = run.result
        _ = try? await old.ssh?.connection?.execute("kill -9 $PPID")
        while !model.canReconnect(old) { try await Task.sleep(for: .milliseconds(20)) }
        _ = await answering([T("새 SSH 셸 열기", "Open a new SSH shell"): .primary, credentials: .primary]) { await model.reconnect(old) }
        let new = try #require(run.sessionID)
        #expect(new != old.id && model.workspace.sessions[old.id] == nil && model.workspace.sessions[new]?.ssh?.isConnected == true)
        await model.close(new)
        #expect(await result == .success)
    }

    /// The question that closing a tab by hand asks. What is broken off can go on over the next connection.
    @Test func leavingAShellAsksAboutTransfers() async throws {
        SettingsStore.shared.change { ($0.autoCloseDisconnectedTabs, $0.sftpConflictPolicy) = (true, "Skip") }
        let server = try trusted(), source = server.folder.path + "/big", folder = server.folder.path + "/up"
        try FileManager.default.createDirectory(atPath: folder, withIntermediateDirectories: false)
        #expect(FileManager.default.createFile(atPath: source, contents: Data(count: 200_000_000)))
        var opened: TerminalSession?
        _ = await answering([:]) { opened = await model.open(SSHRequest(target: SSHTarget(login: server.login()))) }
        let session = try #require(opened), browser = try #require(session.files)
        let question = T("서버 연결 종료", "Close server connection")
        let upload = Task { await browser.upload([source], to: folder) }
        while browser.rows.first?.state != .running { try await Task.sleep(for: .milliseconds(5)) }
        let titles = await answering([question: .primary]) {
            session.type("exit\r")
            for _ in 0..<500 where model.workspace.sessions[session.id] != nil { try? await Task.sleep(for: .milliseconds(20)) }
        }
        #expect(titles == [question] && model.workspace.sessions[session.id] == nil)
        await upload.value
        #expect(try browser.queue.job(browser.rows[0].job.id)?.state == .interrupted)
    }

    /// A visit that needed a route is never repeated without one.
    @Test func aVisitWithARouteOpensTheForm() async throws {
        let server = try trusted(), before = model.workspace.sessions.count
        for (route, isRequired) in [(HostRoute.Kind.jump, true), (.socks5, false), (nil, false)] as [(HostRoute.Kind?, Bool)] {
            let entry = HistoryEntry(alias: "x", host: "127.0.0.1", username: SSHServer.user, port: server.port, authMethod: .key,
                                     privateKeyPath: server.key("ed25519"), route: route, requiresRoute: isRequired)
            _ = await answering([:]) { await model.open(.visit(entry, nil)) }
            #expect(model.workspace.sessions.count == before && model.page == .home)
            #expect(model.home.problem?.input == .route && model.home.isStrict == (route != nil))
            #expect(model.home.focus == .host, "The route is a menu and takes no keyboard")
        }
        model.closePage()
    }

    @Test(arguments: [("echo hello-$((40+2))", LaunchRun.Exit.success), ("exit 3", .remote)])
    func aCommandFileRunsOnce(_ command: String, _ exit: LaunchRun.Exit) async throws {
        let server = try trusted()
        let file = server.key("run.sh")
        try command.write(toFile: file, atomically: true, encoding: .utf8)
        let review = T("원격 명령 확인", "Review remote command")
        let arguments = ["\(SSHServer.user)@127.0.0.1", "\(server.port)", "-i", server.key("ed25519"), "-m", file]
        let (run, titles) = await launch(arguments, [review: .primary])
        #expect(run.exit == exit && run.sessionID == nil)
        #expect(titles == [review, exit == .success ? T("실행 완료", "Command completed") : T("실행 실패", "Command failed")])
        let (declined, _) = await launch(arguments)
        #expect(declined.exit == .cancelled)
        let (missing, _) = await launch(Array(arguments.dropLast()) + [file + ".none"])
        #expect(missing.exit == .file)
    }

    @Test func refusalsAndQuestions() async throws {
        SettingsStore.shared.change { $0.telnetPlaintextAcknowledged = false }
        let port = try SSHServer.freePort()
        let notice = T("Telnet은 암호화되지 않습니다", "Telnet is not encrypted")
        let (declined, first) = await launch(["telnet://127.0.0.1:\(port)"])
        #expect(first == [notice] && declined.exit == .cancelled && declined.sessionID == nil)
        let (refused, second) = await launch(["telnet://127.0.0.1:\(port)"], [notice: .primary])
        #expect(second == [notice] && refused.exit == .connection)
        #expect(await refused.result == .connection)
        if let id = refused.sessionID { await model.close(id) }

        let (nameless, third) = await launch(["127.0.0.1", "\(port)"])
        #expect(third == ["127.0.0.1:\(port)"] && nameless.exit == .cancelled)
        let (unknown, fourth) = await launch(["--host", "no such host"])
        #expect(fourth == [T("저장 Host를 찾을 수 없음", "Saved Host not found")] && unknown.sessionID == nil)
        let (invalid, fifth) = await launch(["server", "0"])
        #expect(fifth == [T("명령줄 확인", "Check command line")] && invalid.exit == .invalid)
    }
}
