import AppKit
import SwiftUI

extension AppModel {
    /// Requests of other processes and addresses the system opens come one after the other.
    func run(_ request: LaunchRequest, _ run: LaunchRun) async {
        waitingLaunches += 1
        let previous = launchTask
        let task = Task { [self] in
            await previous?.value
            waitingLaunches -= 1
            openingLaunches += 1
            defer { openingLaunches -= 1 }
            if !isQuitting { await perform(request, run) }
            if run.sessionID.map({ workspace.sessions[$0] == nil }) ?? true { run.complete() }
        }
        launchTask = task
        await task.value
        closeIfIdle()
    }

    /// Takes the requests of other processes from now on.
    func serve() {
        Launch.host?.listen { message, accept in
            guard let run = await AppModel.shared.accept(message, accept) else { return await (AppModel.shared.isQuitting ? .closing : .refused, 0) }
            return (.accepted, await run.result.rawValue)
        }
    }

    private func accept(_ message: LaunchHost.Message, _ accept: @Sendable () -> Bool) -> LaunchRun? {
        let request = LaunchRequest.parse(message.arguments, folder: message.folder)
        guard !isQuitting, request.canForward, accept() else { return nil }
        let run = LaunchRun()
        bringToFront()
        Task { await self.run(request, run) }
        return run
    }

    /// An address from the system can come from any page or message, so the user is asked first.
    func open(address: String) async {
        bringToFront()
        let request = LaunchRequest.parse([address]), run = LaunchRun()
        let target: String
        switch request.action {
        case .server(let server): target = (server.user.isEmpty ? "" : server.user + "@") + server.endpoint.description + (server.mode == .filesOnly ? " · SFTP \(server.path)" : " · SSH")
        case .telnet(let endpoint): target = "\(endpoint) · Telnet"
        default: return await self.run(request, run)
        }
        waitingLaunches += 1
        let answer = await DialogCenter.shared.ask(T("외부 링크로 연결", "Connect from a link"),
            T("다른 앱이나 웹 페이지가 다음 서버에 연결하도록 요청했습니다.\n\n\(target)\n\n아는 서버일 때만 연결하세요.",
              "Another app or a web page asked to connect to this server.\n\n\(target)\n\nConnect only if you know it."), primary: T("연결", "Connect"))
        waitingLaunches -= 1
        guard answer == .primary else { return closeIfIdle() }
        await self.run(request, run)
    }

    func bringToFront() {
        NSApp.activate(ignoringOtherApps: true)
        guard let window = NSApp.windows.first(where: { $0.identifier == Self.windowID }) else { return }
        if window.isMiniaturized { window.deminiaturize(nil) }
        window.makeKeyAndOrderFront(nil)
    }

    /// Whether the window was opened for a request. It closes with the last tab and leaves the remembered tabs alone.
    var isLaunchWindow: Bool { Launch.mode != .standard }

    private var isIdle: Bool {
        (Launch.mode == .host || Launch.mode == .address) && !isQuitting && waitingLaunches == 0 && openingLaunches == 0 && workspace.sessions.isEmpty
    }

    func closeIfIdle() { if isIdle { endApp { self.isIdle } } }

    /// `NSApp.terminate` waits inside the call until `quit` has ended, and nothing else runs on the main actor
    /// while one of its tasks waits. Called from a task it would wait forever, so the run loop calls it.
    /// - Parameter condition: Asked again right before, because a request can come in between.
    func endApp(if condition: @escaping @MainActor () -> Bool = { true }) {
        RunLoop.main.perform(inModes: [.common]) { MainActor.assumeIsolated { if condition() { NSApp.terminate(nil) } } }
    }

    /// What the window does first if it was opened for a request.
    func startLaunch() async {
        switch Launch.mode {
        case .standard: return
        case .host, .address:
            serve()
            try? await Task.sleep(for: .seconds(30))
            closeIfIdle()
        case .request(let request):
            let run = LaunchRun(isLocal: true)
            await self.run(request, run)
            guard workspace.sessions.isEmpty, !isQuitting else { return }
            if case .savedHost = request.action, !hasLaunchedHost { await openLocal() } else { endApp() }
        }
    }

    // MARK: - Requests

    private func tell(_ title: String, _ message: String) async {
        _ = await DialogCenter.shared.ask(title, close: "OK") { MonoText(message) }
    }

    private func perform(_ request: LaunchRequest, _ run: LaunchRun) async {
        if let (text, code) = LaunchText.answer(request) {
            run.finish(code)
            return await tell(LaunchText.title(request), text)
        }
        switch request.action {
        case .standard, .help, .version, .invalid: return
        case .telnet(let endpoint):
            run.finish(.cancelled)
            await openTelnet(TelnetRequest(endpoint: endpoint), launch: run)
            await waitForTelnet(run)
        case .server(let server): await open(server, run)
        case .profile(let name, let changes): await openProfile(name, changes, run)
        case .savedHost(let reference): await openSaved(reference, run)
        }
    }

    /// A server that never answered gives its result at once. The tab stays and shows why.
    private func waitForTelnet(_ run: LaunchRun) async {
        guard let id = run.sessionID, let session = workspace.sessions[id] else { return }
        for await state in session.$state.values {
            switch state {
            case .opening: continue
            case .open: return
            case .closed, .failed, .disconnected:
                run.finish(session.opened == nil && state != .closed ? .connection : .cancelled)
                return run.complete()
            }
        }
    }

    private func open(_ server: LaunchRequest.Server, _ run: LaunchRun) async {
        let method: SSHMethod = switch server.method {
        case .key: .key(path: server.keyPath, passphrase: "")
        case .agent: .agent
        case .password, .interactive: .password("")
        }
        var target = SSHTarget(login: SSHLogin(endpoint: server.endpoint, user: server.user, method: method),
                               keepAliveSeconds: settings.current.defaultKeepAliveSeconds)
        (target.tunnels, target.requiredHostKey) = (server.tunnels, server.requiredHostKey)
        await openDraft(SSHRequest(target: target, mode: server.mode, initialPath: server.path), commandFile: server.commandFile, run)
    }

    private func openDraft(_ draft: SSHRequest, commandFile: String = "", _ run: LaunchRun) async {
        run.finish(.cancelled)
        var request = draft
        if request.target.login.user.isEmpty {
            let user = Box("")
            guard await DialogCenter.shared.ask(request.target.login.endpoint.description, primary: "OK", standard: .primary, isPrimaryEnabled: { !user.value.trimmed.isEmpty }, content: {
                BoxField(box: user, label: T("사용자 이름", "Username"))
            }) == .primary else { return }
            request.target.login.user = user.value.trimmed
        }
        if !commandFile.isEmpty { return await runFile(commandFile, request, run) }
        if !request.target.login.triesAgentFirst, await !askCredentials(&request) { return }
        await open(request, launch: run)
    }

    // MARK: Saved hosts

    /// A host by its ID, or by its name if only one has it.
    static func find(_ reference: String, isNameOnly: Bool, in store: HostStore = .shared) throws -> (host: HostProfile?, isAmbiguous: Bool) {
        if !isNameOnly, reference.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") }), let host = try store.host(reference) { return (host, false) }
        let matches = try store.all(limit: .max).filter { $0.displayName.compare(reference, options: .caseInsensitive) == .orderedSame }
        return (matches.count == 1 ? matches[0] : nil, matches.count > 1)
    }

    private func missing(_ reference: String, _ isAmbiguous: Bool) async {
        await tell(T("저장 Host를 찾을 수 없음", "Saved Host not found"), isAmbiguous
            ? T("같은 이름의 저장 Host가 여러 개입니다. 고유한 Host ID를 사용하세요.", "More than one Saved Host has that name. Use its unique Host ID.")
            : T("'\(reference)' 저장 Host가 없습니다.", "Saved Host '\(reference)' does not exist."))
    }

    private func openSaved(_ reference: String, _ run: LaunchRun) async {
        do {
            let (host, isAmbiguous) = try Self.find(reference, isNameOnly: false)
            guard let host else { return await missing(reference, isAmbiguous) }
            hasLaunchedHost = !host.isCommand
            if host.isCommand {
                await openHost(host.id)
            } else if host.isTelnet {
                run.finish(.connection)
                await openHost(host.id, purpose: .launch(run))
                await waitForTelnet(run)
            } else {
                run.finish(.connection)
                await openHost(host.id, purpose: .launch(run))
            }
        } catch { await unreadable() }
    }

    private func unreadable() async {
        await tell(T("저장 Host 열기 실패", "Could not open Saved Host"), T("저장 Host 데이터베이스를 읽을 수 없습니다.", "The Saved Host database could not be read."))
    }

    /// -load: a PuTTY session, or a saved host with that name.
    private func openProfile(_ name: String, _ changes: LaunchRequest.Changes?, _ run: LaunchRun) async {
        run.finish(.connection)
        do {
            let (host, isAmbiguous) = try Self.find(name, isNameOnly: true)
            if let session = try PuttySession.find(name, changes) {
                guard host == nil, !isAmbiguous else { throw PuttySession.Unsupported() }
                var request = try session.profile.request(route: .profile, hosts: .shared, vault: .hosts)
                request.savesHost = false
                request.target.login.triesAgentFirst = session.triesAgentFirst
                request.target.requiredHostKey = changes?.requiredHostKey
                return await openDraft(request, run)
            }
            guard changes == nil else { throw PuttySession.Unsupported() }
            guard let host else {
                run.finish(.invalid)
                return await missing(name, isAmbiguous)
            }
            guard host.isSSH else {
                run.finish(.invalid)
                return await tell("Sutty", T("SSH 저장 Host만 사용할 수 있습니다.", "Only saved SSH profiles can be loaded."))
            }
            await openHost(host.id, purpose: .launch(run))
        } catch is DatabaseError { await unreadable() } catch {
            run.finish(.invalid)
            await tell("Sutty", T("저장 세션 이름이 중복되거나 지원하지 않는 설정 또는 옵션이 있습니다.", "Ambiguous saved session or unsupported settings or overrides."))
        }
    }

    // MARK: A command file

    /// The text of a command file, or nil if it is not short plain text.
    nonisolated static func command(in file: String) -> String? {
        guard let handle = FileHandle(forReadingAtPath: file), let data = try? handle.read(upToCount: 65_537), data.count <= 65_536,
              var text = String(data: data, encoding: .utf8) else { return nil }
        if text.hasPrefix("\u{FEFF}") { text.unicodeScalars.removeFirst() }
        let isPlain = !text.unicodeScalars.contains {
            $0.properties.generalCategory == .format || ($0.properties.generalCategory == .control && !["\r", "\n", "\t"].contains($0))
        }
        return isPlain && !text.trimmed.isEmpty ? text : nil
    }

    private func runFile(_ file: String, _ draft: SSHRequest, _ run: LaunchRun) async {
        func failed() async {
            await tell("Sutty", T("명령 파일을 읽거나 실행하지 못했습니다. 원격 상태를 확인하세요.", "Could not read or complete the command. Check the remote state before retrying."))
        }
        var request = draft
        run.finish(.connection)
        do { try Self.check(request) } catch { return await failed() }
        run.finish(.file)
        guard let command = await Task.detached(operation: { Self.command(in: file) }).value else { return await failed() }
        run.finish(.cancelled)
        let host = request.target.login.endpoint.host, typed = Box("")
        guard await DialogCenter.shared.ask(T("원격 명령 확인", "Review remote command"), primary: T("한 번 실행", "Run once"), width: 560, isPrimaryEnabled: { typed.value == host }, content: {
            VStack(alignment: .leading, spacing: 10) {
                DialogText(request.identity)
                MonoBlock(command)
                BoxField(box: typed, label: T("확인하려면 호스트 이름 입력", "Type the host name to confirm"), placeholder: host)
            }
        }) == .primary, await askCredentials(&request), !isQuitting else { return }

        run.finish(.connection)
        let session = SSHSession(request)
        let work = Task { () -> CommandResult in
            try await session.connect(questions)
            guard let connection = session.connection else { throw ConnectionFailure.cancelled }
            run.finish(.remote)
            return try await connection.execute(command, encoding: .standard)
        }
        launchedCommand = work
        let limit = Task {
            try await Task.sleep(for: .seconds(60))
            run.finish(.timeout)
            work.cancel()
            await session.close()
        }
        let result = await work.result
        let isLate = run.exit == .timeout
        limit.cancel()
        launchedCommand = nil
        await session.close()
        guard !isQuitting else { return run.finish(.cancelled) }
        switch result {
        case .success(let result) where !isLate:
            run.finish(result.isSuccess ? .success : .remote)
            let text = "Exit \(result.status.map(String.init) ?? result.signal ?? "?")\n\(result.combined)"
            await tell(result.isSuccess ? T("실행 완료", "Command completed") : T("실행 실패", "Command failed"), text.count <= 16_384 ? text : text.prefix(16_384) + "…")
        case .failure(let error) where !isLate && (error is CancellationError || (error as? ConnectionFailure)?.isCancelled == true):
            run.finish(.cancelled)
        default: await failed()
        }
    }
}
