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

    /// Whoever waits for the shell gets its result when the shell ends, however it ends. The tab stays for the user.
    @Test(arguments: ["exit 0\r", "exit 3\r", "kill -9 $$\r"]) func anEndedShellAnswersItsCallerAndKeepsItsTab(_ typed: String) async throws {
        SettingsStore.shared.change { $0.autoCloseDisconnectedTabs = true }
        let server = try trusted()
        let (run, _) = await launch(["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", server.key("ed25519")], [:])
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        async let result = run.result
        session.type(typed)
        #expect(await result == .success, "A shell that has opened is a success")
        for _ in 0..<200 where session.ssh?.state != .disconnected { try await Task.sleep(for: .milliseconds(20)) }
        #expect(model.workspace.sessions[session.id] === session && model.canReconnect(session))
        await model.close(session.id)
    }

    /// From a page of the rail the keyboard goes to the terminal, also with the files beside it (#404). A field of the files keeps it.
    @Test(arguments: [8, 9]) func theWayBackFromAPageLeadsToTheTerminal(_ number: Int) async throws {
        func eventually(_ what: String, _ condition: () -> Bool) async throws {
            for _ in 0..<200 where !condition() { try await Task.sleep(for: .milliseconds(25)) }
            #expect(condition(), "\(what)")
        }
        let server = try trusted()
        let (run, _) = await launch(["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", server.key("ed25519")], [:])
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        let window = try #require(NSApp.windows.first { $0.identifier == AppModel.windowID })
        // An earlier test can have left a page open.
        model.closePage()
        for page in [AppModel.Page.home, .settings, .multi] {
            model.open(page)
            try await eventually("the keyboard has left the terminal") { window.firstResponder !== session.view }
            model.navigate(number)
            try await eventually("the terminal has the keyboard after \(page)") { window.firstResponder === session.view }
            #expect(model.page == nil && session.section == (number == 9 ? .files : nil))
        }
        if number == 9 {
            func fields(_ view: NSView) -> [NSTextField] { ((view as? NSTextField).map { [$0] } ?? []) + view.subviews.flatMap(fields) }
            var path: NSTextField?
            try await eventually("the files are shown") {
                path = window.contentView.map(fields)?.first { $0.isEditable && $0.stringValue.hasPrefix("/") }
                return path != nil
            }
            window.makeFirstResponder(path)
            model.navigate(9)
            try await Task.sleep(for: .milliseconds(300))
            #expect(window.firstResponder is NSTextView && !(window.firstResponder is TerminalSurface), "The path is still being edited")
        }
        await model.close(session.id)
    }

    /// Asking again used to save the same server twice, and its tab did not know the name and environment of the saved host.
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
        #expect(session.ssh?.request.environment == .production)
        #expect(try HostStore.shared.all().filter { $0.identity == saved.identity }.count == 1)

        // Filed differently while it is open.
        #expect(try HostStore.shared.organize(#require(try HostStore.shared.host(saved.id)), name: "Back", group: "", tags: [], environment: .staging))
        model.organized(saved.id)
        #expect(session.displayName == "Back" && session.ssh?.request.environment == .staging)
        await model.close(session.id)

        // Another way in is not the saved host, but the server is not offered again either.
        let other = await launch(Array(arguments.dropLast()) + [server.key("rsa")])
        let second = try #require(other.0.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(other.1.isEmpty && second.ssh?.isConnected == true && second.ssh?.request.hostID == nil)
        await model.close(second.id)
    }

    /// A shared definition can rename and refile a host after its SSH tab has opened. However it is filed, a command for
    /// several tabs is confirmed once (R11).
    @Test func importRefilesTheOpenConnectionOnly() async throws {
        let server = try trusted()
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username) = ("Before", "127.0.0.1", server.port, SSHServer.user)
        (host.authMethod, host.privateKeyPath) = (.key, server.key("ed25519"))
        let saved = try HostStore.shared.save(host)
        defer { _ = try? HostStore.shared.delete(saved.id) }
        let (run, _) = await launch(["-ssh", "\(SSHServer.user)@127.0.0.1", "-P", "\(server.port)", "-i", host.privateKeyPath])
        let session = try #require(run.sessionID.flatMap { model.workspace.sessions[$0] })
        #expect(session.displayName == "Before" && session.ssh?.request.hostID == saved.id)

        func preview(_ host: HostProfile) throws -> ImportPreview {
            let json = try Sharing.export(hosts: [host], commands: [])
            var plan = try Sharing.shared.preview(json: Data(json.utf8))
            plan.hosts[0].choice = .update
            return plan
        }
        var changed = saved
        (changed.displayName, changed.groupName, changed.tags, changed.environment) = ("After", "Seoul", ["prod"], .production)
        var plan = try preview(changed)
        plan.hosts[0].choice = .skip
        #expect(await ImportReview.apply(plan) == .init(skipped: 1))
        plan.hosts[0].choice = .update
        plan.hosts[0].existing?.updated = .distantPast
        #expect(await ImportReview.apply(plan) == .init(failed: 1))
        #expect(session.displayName == "Before" && session.ssh?.request.tags == [] && session.ssh?.request.environment == saved.environment)

        let approved = try preview(changed)
        #expect(await ImportReview.apply(approved) == .init(updated: 1))
        #expect(session.displayName == "After" && session.ssh?.request.group == "Seoul")
        #expect(session.ssh?.request.tags == ["prod"] && session.ssh?.request.environment == .production)
        #expect(session.ssh?.isConnected == true && session.ssh?.request.hostID == saved.id)
        let multi = MultiCommand(model.workspace)
        multi.select(session, true)
        let review = T("일괄 실행 대상·명령 확인", "Review broadcast targets and command")
        #expect(await answering([:]) { _ = await multi.run("echo test") } == [review])
        #expect(multi.results.isEmpty, "Cancelling must send nothing")
        #expect(await answering([review: .primary]) { _ = await multi.run("echo refiled-$((6*7))") } == [review])
        #expect(multi.results[session.id]?.output.contains("refiled-42") == true)

        // The same id can be reassigned. This tab stays what it is connected to.
        (changed.displayName, changed.host, changed.tags, changed.environment) = ("Other", "other.example.test", [], .staging)
        let replacement = try preview(changed)
        #expect(await ImportReview.apply(replacement) == .init(updated: 1))
        #expect(session.displayName == "After" && session.ssh?.request.tags == ["prod"] && session.ssh?.request.environment == .production)
        await model.close(session.id)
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

    /// Whoever started the tab waits for the reconnected one, not for a tab that has gone. The end of its shell is enough.
    @Test(arguments: [false, true]) func areconnectedTabKeepsItsCaller(_ endsShell: Bool) async throws {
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
        old.encoding = .cp949
        _ = await answering([T("새 SSH 셸 열기", "Open a new SSH shell"): .primary, credentials: .primary]) { await model.reconnect(old) }
        #expect(run.sessionID.flatMap { model.workspace.sessions[$0] }?.encoding == .cp949)
        let new = try #require(run.sessionID)
        #expect(new != old.id && model.workspace.sessions[new]?.ssh?.isConnected == true && model.workspace.activeSession?.id == new)
        #expect(model.workspace.sessions[old.id] === old, "What the lost tab shows stays")
        if endsShell { model.workspace.sessions[new]?.type("exit 3\r") } else { await model.close(new) }
        #expect(await result == .success)
        #expect(model.workspace.sessions[old.id] === old && (model.workspace.sessions[new] != nil) == endsShell, "Both tabs keep their output")
        await model.close(new)
        await model.close(old.id)
    }

    // MARK: Telnet and saved hosts

    /// From the form to a saved host, its end and a new connection. Nothing of an SSH sign-in is kept with it.
    @Test func aTelnetHostIsSavedFoundAndReconnected() async throws {
        SettingsStore.shared.change { ($0.telnetPlaintextAcknowledged, $0.autoCloseDisconnectedTabs) = (true, true) }
        let server = try PlainServer(), form = model.home
        form.port = "22"
        form.isTelnet = true
        #expect(form.port == "23")
        (form.host, form.port, form.displayName, form.savesHost, form.environment) = ("127.0.0.1", "\(server.port)", "Switch", true, .production)
        let before = Set(model.workspace.sessions.keys)
        await form.submit()
        let first = try #require(model.workspace.sessions.values.first { !before.contains($0.id) })
        let id = try #require(first.telnetHostID), saved = try #require(try HostStore.shared.host(id))
        defer { _ = try? HostStore.shared.delete(id) }
        #expect(saved.isTelnet && saved.port == server.port && saved.username.isEmpty && saved.credentialID == nil && saved.environment == .production)
        #expect(first.state == .open && first.name == "Switch (127.0.0.1)" && form.hostID == nil)
        #expect(try HistoryStore.shared.recent().first.map { $0.isTelnet && $0.hostID == id && $0.outcome == .success } == true)

        first.encoding = .eucKR
        server.hangUp()
        while first.state == .open { try await Task.sleep(for: .milliseconds(10)) }
        #expect(model.canReconnect(first))
        await model.reconnect(first)
        let second = try #require(model.workspace.activeSession)
        #expect(second !== first && second.state == .open && second.encoding == .eucKR && second.telnetHostID == id)
        #expect(model.workspace.sessions[first.id] === first)
        let other = try #require(await model.openHost(id))
        #expect(other.state == .open && other.encoding == .standard, "A tab of its own has the encoding of the settings")
        for session in [first, second, other] { await model.close(session.id) }
        form.isTelnet = false
        (form.host, form.port) = ("", "22")
    }

    /// Editing changes that host and no other, once the connection works. The password was for the old address.
    @Test func editingAHostMovesItToItsNewServer() async throws {
        let server = try trusted(), form = model.home
        var host = HostProfile()
        (host.displayName, host.host, host.port, host.username, host.groupName) = ("Moved", "192.0.2.1", 22, SSHServer.user, "Seoul")
        (host.authMethod, host.privateKeyPath) = (.key, server.key("locked"))
        let saved = try HostStore.shared.save(host, id: nil, secret: CredentialSecret(privateKeyPassphrase: "old secret"))
        defer { _ = try? HostStore.shared.delete(saved.id); try? HostStore.shared.discardCredential(saved.credentialID) }
        await model.editHost(saved.id)
        #expect(form.hostID == saved.id && form.passphrase == "old secret" && form.savesHost)
        (form.host, form.port) = ("127.0.0.1", "\(server.port)")
        #expect(form.hostID == saved.id && form.passphrase.isEmpty && form.credentialID == nil && form.group == "Seoul")
        form.passphrase = SSHServer.phrase
        let before = Set(model.workspace.sessions.keys)
        #expect(try HostStore.shared.host(saved.id)?.host == "192.0.2.1", "Nothing is written before it works")
        _ = await answering([:]) { await form.submit() }
        let session = try #require(model.workspace.sessions.values.first { !before.contains($0.id) })
        let changed = try #require(try HostStore.shared.host(saved.id))
        #expect(changed.host == "127.0.0.1" && changed.port == server.port && changed.displayName == "Moved" && changed.groupName == "Seoul" && changed.credentialID == nil)
        await model.close(session.id)

        // Without saving, another address is just another server.
        await model.editHost(saved.id)
        form.host = "192.0.2.9"
        form.savesHost = false
        #expect(try form.request().hostID == nil)
        form.host = ""
        model.closePage()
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
            for _ in 0..<500 where session.state == .open { try? await Task.sleep(for: .milliseconds(20)) }
            // Only the user closes the tab of a server, and only that breaks the transfer off.
            #expect(model.workspace.sessions[session.id] === session && model.canReconnect(session) && session.ssh?.isConnected == true)
            await model.close(session.id)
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
