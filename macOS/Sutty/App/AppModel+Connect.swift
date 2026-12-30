import SwiftUI

// Opening SSH connections: from the form, from a saved host and again after a loss.

extension AppModel {
    // MARK: - Open

    /// Opens a tab and signs in. Returns the tab, or nil if none was opened. A failure is shown to the user.
    @discardableResult
    func open(_ request: SSHRequest, launch: LaunchRun? = nil) async -> TerminalSession? {
        guard workspace.canOpen else {
            await DialogCenter.shared.tell(T("세션 개수 제한", "Session limit"),
                T("세션은 최대 \(Workspace.maximumTabs)개까지 열 수 있습니다. 탭을 닫고 다시 시도하세요.",
                  "You can open up to \(Workspace.maximumTabs) sessions. Close a tab and try again."))
            return nil
        }
        do { try Self.check(request) } catch {
            let failure = error as? ConnectionFailure ?? .invalidInput(error.localizedDescription)
            launch?.finish(.connection)
            record(request, .failed, failure, since: nil)
            let correlation = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
            SessionLog(session: UUID(), title: request.title, endpoint: request.target.login.endpoint.description)("Connection Doctor", failure)
            ConnectionEvents.shared.append(correlation, failure.stage, .failed(failure.code))
            lastFailure = FailedAttempt(date: .now, failure: failure, route: request.target.route.kind, method: request.target.login.method.kind, correlation: correlation)
            await showDoctor(failure, request: request, stages: [.input: .failed(failure.code)], correlation: correlation, isPreflight: true)
            return nil
        }
        guard await confirmRisks(request) else {
            launch?.finish(.cancelled)
            return nil
        }

        makeWayForNewTab()
        let session = workspace.add(.ssh(request))
        if let encoding = request.encoding { session.encoding = encoding }
        guard let ssh = session.ssh else { return nil }
        launch?.adopt(session)
        let began = Date.now
        do {
            try await session.connect(questions)
            launch?.connected(session)
            await succeeded(session, request)
            // Trust and save dialogs clear the first responder. Only restore it if
            // the user is still looking at this terminal after the async prompts, and not typing in a panel.
            if workspace.activeSession === session, !(session.view.window?.firstResponder is NSTextView) {
                workspace.focusActive()
            }
            record(ssh.request, .success, nil, since: began)
            return session
        } catch {
            let failure = ssh.failure ?? error as? ConnectionFailure ?? .ssh(error.localizedDescription)
            lastFailure = FailedAttempt(date: .now, failure: failure, route: request.target.route.kind, method: request.target.login.method.kind,
                                        correlation: ssh.correlation)
            launch?.finish(failure.isCancelled ? .cancelled : .connection)
            record(ssh.request, failure.isCancelled ? .cancelled : .failed, failure, since: began)
            guard !failure.isCancelled, !isQuitting, workspace.sessions[session.id] != nil else { return session }
            await showDoctor(failure, request: ssh.request, stages: ssh.stages, correlation: ssh.correlation)
            return session
        }
    }

    /// What can be known to be wrong before anything is sent.
    static func check(_ request: SSHRequest) throws {
        func check(_ login: SSHLogin, _ name: String) throws {
            guard !login.user.trimmed.isEmpty, !login.user.hasControlCharacters else { throw ConnectionFailure.invalidInput(T("\(name) 사용자 이름을 확인하세요.", "Check the \(name) user name.")) }
            guard case .key(let path, _) = login.method else { return }
            let file = NSString(string: path).expandingTildeInPath
            guard FileManager.default.fileExists(atPath: file) else { throw ConnectionFailure.keyFileMissing(path) }
            guard FileManager.default.isReadableFile(atPath: file) else { throw ConnectionFailure.keyFileDenied(path) }
        }
        try check(request.target.login, "SSH")
        if case .jump(let jump) = request.target.route { try check(jump, "Bastion") }
        if request.target.requiresRoute, request.target.route == .direct { throw ConnectionFailure.directBlocked }
        guard request.target.tunnels.count <= SSHSession.maximumTunnels else {
            throw ConnectionFailure.invalidInput(T("터널은 최대 \(SSHSession.maximumTunnels)개입니다.", "Use at most \(SSHSession.maximumTunnels) tunnels."))
        }
        for tunnel in request.target.tunnels {
            do { _ = try tunnel.normalized() } catch { throw ConnectionFailure.invalidInput(error.localizedDescription) }
        }
    }

    /// A ProxyCommand runs a program, and an outside listener opens a port. Both need a yes.
    private func confirmRisks(_ request: SSHRequest) async -> Bool {
        if case .command(let command) = request.target.route {
            let text: String
            do { text = try ProxyProcess.expand(command, endpoint: request.target.login.endpoint, user: request.target.login.user) } catch {
                await DialogCenter.shared.tell(T("ProxyCommand 안전성 검사 실패", "ProxyCommand safety check failed"), error.localizedDescription)
                return false
            }
            let answer = await DialogCenter.shared.ask(T("ProxyCommand 실행 확인", "Confirm ProxyCommand execution"), primary: T("확인 후 연결", "Review and connect"), width: 520) {
                VStack(alignment: .leading, spacing: 12) {
                    DialogText(T("ProxyCommand는 이 컴퓨터에서 임의 명령을 실행할 수 있습니다. 아래 최종 명령을 확인한 뒤 계속하세요.",
                                 "ProxyCommand can run an arbitrary local command. Review the final command before continuing."))
                    MonoBlock(text)
                }
            }
            guard answer == .primary else { return false }
        }
        guard request.target.startsTunnels else { return true }
        let exposed = request.target.tunnels.filter { !Tunnel.isLocal($0.bindHost) }
        guard !exposed.isEmpty else { return true }
        let list = exposed.map { "• \($0.kind.rawValue) \($0.bindHost):\($0.bindPort)" }.joined(separator: "\n")
        return await DialogCenter.shared.ask(T("외부 포트 노출 경고", "External port exposure warning"),
            T("아래 포워딩은 루프백 전용이 아니므로 다른 장치에서 접근할 수 있습니다. 방화벽과 접근 정책을 확인한 경우에만 계속하세요.\n\n\(list)",
              "The forwarding listeners below are not loopback-only and may be reachable from other devices. Continue only after reviewing firewall and access policy.\n\n\(list)"),
            primary: T("위험을 이해하고 연결", "I understand, connect")) == .primary
    }

    private func record(_ request: SSHRequest, _ outcome: HistoryEntry.Outcome, _ failure: ConnectionFailure?, since began: Date?) {
        let login = request.target.login
        var entry = HistoryEntry(alias: request.title, host: login.endpoint.host, username: login.user, port: login.endpoint.port, authMethod: login.method.kind)
        if case .key(let path, _) = login.method { entry.privateKeyPath = path }
        (entry.hostID, entry.route, entry.requiresRoute) = (request.hostID, request.target.route.kind, request.target.requiresRoute)
        (entry.tags, entry.outcome, entry.errorCode) = (request.tags, outcome, failure?.code)
        entry.milliseconds = began.map { Int(Date.now.timeIntervalSince($0) * 1000) }
        do { try HistoryStore.shared.append(entry) } catch { NSLog("Sutty: the connection history could not be written") }
        hosts.reload()
    }

    // MARK: - After a success

    private func succeeded(_ session: TerminalSession, _ original: SSHRequest) async {
        var request = original
        if !request.isOneTimeBastion, !request.savesHost, request.hostID == nil, request.target.requiredHostKey == nil {
            // A server that is saved already is not offered again. The same way in is the saved host, with its name and environment.
            let profile = request.profile, known = ((try? HostStore.shared.all()) ?? []).filter { $0.isSSH && $0.identity == profile.identity }
            if let host = known.first(where: { ($0.route, $0.authMethod, $0.privateKeyPath) == (profile.route, profile.authMethod, profile.privateKeyPath) }) {
                session.displayName = host.displayName
                savedHost(host, for: session)
                try? HostStore.shared.markConnected(host.id)
                return
            }
            if known.isEmpty { await offerSaving(&request) }
        }
        if request.savesHost, !request.isOneTimeBastion, let host = await persist(request) {
            session.displayName = host.displayName
            savedHost(host, for: session)
            try? HostStore.shared.markConnected(host.id)
        } else if let id = request.hostID, !request.isOneTimeBastion { try? HostStore.shared.markConnected(id) }
    }

    /// An import or an edit can change the PROD warning while other tabs are open. The same saved ID
    /// can also be reassigned to a different connection. Never relabel the old connection in that case.
    func refreshSSHHosts(_ updates: [String: HostProfile]) {
        guard !updates.isEmpty else { return }
        for session in workspace.sessions.values {
            guard let ssh = session.ssh, let id = ssh.request.hostID, let host = updates[id], host.isSSH else { continue }
            var current = ssh.request.profile
            current.route.id = host.route.id // Local bookkeeping, absent from shared definitions.
            guard current.identity == host.identity, current.authMethod == host.authMethod,
                  current.privateKeyPath == host.privateKeyPath, current.route == host.route else { continue }
            session.displayName = host.displayName
            ssh.organized(as: host)
        }
    }

    private func offerSaving(_ request: inout SSHRequest) async {
        let name = Box(request.title), remembers = Box(false)
        let canRemember = !secret(of: request).isEmpty
        let title = request.target.login.endpoint.host
        let answer = await DialogCenter.shared.ask(T("호스트 저장", "Save host"), primary: T("저장", "Save"), close: T("지금은 안 함", "Not now"), standard: .primary) {
            VStack(alignment: .leading, spacing: 12) {
                DialogText(T("연결에 성공했습니다. 다음 연결을 위해 이 호스트를 저장할 수 있습니다.", "Connection succeeded. You can save this host for next time."))
                BoxField(box: name, label: T("표시 이름", "Display name"), placeholder: title)
                BoxCheck(box: remembers, label: T("자격증명을 이 Mac의 키체인에 저장", "Save credential in this Mac's Keychain")).disabled(!canRemember)
            }
        }
        guard answer == .primary else { return }
        (request.displayName, request.savesHost, request.remembersSecrets) = (name.value.trimmed, true, remembers.value)
    }

    private func secret(of request: SSHRequest) -> CredentialSecret {
        var secret = CredentialSecret()
        switch request.target.login.method {
        case .password(let text): secret.password = text
        case .key(_, let text): secret.privateKeyPassphrase = text
        case .agent, .interactive: break
        }
        switch request.target.route {
        case .http(let proxy), .socks4(let proxy), .socks5(let proxy): secret.routePassword = proxy.password
        case .jump(let login):
            if case .password(let text) = login.method { secret.routePassword = text }
            if case .key(_, let text) = login.method { secret.routePrivateKeyPassphrase = text }
        case .direct, .command: break
        }
        return secret
    }

    private func persist(_ request: SSHRequest) async -> HostProfile? {
        do {
            // A sign-in that could not be read was not unticked by the user. What was typed instead is used for this connection only,
            // and the stored one stays until the user saves another: an empty one keeps it.
            let credential: CredentialSecret? = request.remembersSecrets ? secret(of: request) : request.isSecretMissing ? CredentialSecret() : nil
            let saved = try HostStore.shared.save(request.profile, id: request.hostID, secret: credential)
            if request.hostID != nil { refreshSSHHosts([saved.id: saved]) }
            hosts.reload()
            return saved
        } catch {
            await DialogCenter.shared.tell(T("호스트 저장 실패", "Could not save host"),
                T("저장 호스트 또는 자격증명을 기록하지 못했습니다. 이번 연결은 계속 진행합니다.",
                  "The saved host or credential could not be written. This connection attempt will continue."))
            return nil
        }
    }

    // MARK: - Failures

    func showDoctor(_ failure: ConnectionFailure, request: SSHRequest, stages: [ConnectionStage: StageStatus], correlation: String,
                    isPreflight: Bool = false) async {
        let summary = Self.summary(failure, request: request, correlation: correlation)
        let headline = isPreflight ? T("네트워크에 연결하기 전에 설정을 확인해야 합니다.", "Review the settings before a network connection can start.") : failure.reason.text
        let answer = await DialogCenter.shared.ask("Connection Doctor", primary: T("상세 로그 열기", "Open detailed logs"),
                                                   secondary: T("안전한 요약 복사", "Copy safe summary"), close: T("닫기", "Close"), width: 520) {
            DoctorReport(headline: headline, failure: failure, stages: stages, correlation: correlation, isPreflight: isPreflight)
        }
        switch answer {
        case .primary:
            showsLogs = true
            openSettings(.troubleshooting)
        case .secondary: Clipboard.copy(summary)
        case .close: break
        }
    }

    /// Nothing here names a server, a person or a file.
    static func summary(_ failure: ConnectionFailure, request: SSHRequest, correlation: String) -> String {
        ["Sutty \(AppInfo.version)", "Code: \(failure.code)", "Stage: \(failure.stage.rawValue)", "Route: \(request.target.route.kind.rawValue)",
         "Authentication: \(request.target.login.method.kind.rawValue)", "Correlation ID: \(correlation)", "Action: \(failure.advice.text)"].joined(separator: "\n")
    }

    // MARK: - Saved hosts

    func open(_ item: HostList.Item) async {
        switch item {
        case .saved(let host): await openHost(host.id)
        case .visit(_, let host?): await openHost(host.id)
        case .visit(let entry, nil):
            // Not saved, so the form has to ask for what is missing.
            guard let endpoint = Endpoint(host: entry.host, port: entry.port) else {
                return await routeError(T("서버 주소를 확인하세요.", "Check the server address."))
            }
            if entry.isTelnet {
                await openTelnet(TelnetRequest(endpoint: endpoint, displayName: entry.alias == entry.host ? "" : entry.alias, tags: entry.tags))
                return
            }
            let method: SSHMethod = switch entry.authMethod {
            case .password: .password("")
            case .key: .key(path: entry.privateKeyPath, passphrase: "")
            case .agent: .agent
            case .interactive: .interactive
            }
            let login = SSHLogin(endpoint: endpoint, user: entry.username, method: method)
            var request = SSHRequest(target: SSHTarget(login: login, keepAliveSeconds: SettingsStore.shared.current.defaultKeepAliveSeconds))
            (request.displayName, request.tags) = (entry.alias, entry.tags)
            // The history does not know the way there, only that there was one. Going straight to the server is not a substitute.
            if entry.route != .direct || entry.requiresRoute {
                request.target.requiresRoute = entry.route != nil
                edit(request)
                return home.fail(.route, T("이 접속은 경유 경로를 사용했거나 경로가 기록되지 않았습니다. 연결 경로를 확인한 뒤 연결하세요.",
                                           "This connection used a route, or its route was not recorded. Review the connection route before connecting."))
            }
            if request.isLoginIncomplete { return edit(request) }
            if entry.authMethod == .password, await !askPassword(&request) { return }
            await open(request)
        }
    }

    enum HostPurpose {
        case open, restore, reconnect(TerminalSession), launch(LaunchRun)
        var isReconnect: Bool { if case .reconnect = self { true } else { false } }
    }

    /// Opens a saved host in a new tab. Nothing about the host is changed.
    @discardableResult
    func openHost(_ id: String, route once: HostStore.PersonalRoute? = nil, purpose: HostPurpose = .open,
                  adjust: (inout SSHRequest) -> Void = { _ in }) async -> TerminalSession? {
        let host: HostProfile
        do {
            guard let found = try HostStore.shared.host(id) else {
                await routeError(T("저장된 호스트가 삭제되었습니다.", "The saved host was deleted."))
                return nil
            }
            host = found
        } catch {
            await DialogCenter.shared.tell(T("저장 호스트 확인 필요", "Saved host needs attention"),
                T("저장된 연결 종류를 읽지 못했습니다. 저장소를 확인한 뒤 다시 시도하세요.", "The saved connection type could not be read. Check storage and try again."))
            return nil
        }
        if host.isCommand { return await openCommand(host, purpose) }
        if host.isTelnet { return await openTelnetHost(host, purpose) }
        guard host.route.canConnect else {
            await showRouteIssue(host)
            return nil
        }
        var request: SSHRequest
        do {
            let choice = try once ?? HostStore.shared.personalRoute(host.id)
            request = try await host.request(route: choice, hosts: .shared)
            guard !isQuitting else { return nil }
        } catch {
            await routeError(error.localizedDescription)
            return nil
        }
        let isIncomplete = request.isLoginIncomplete || request.target.requiresRoute && request.target.route == .direct
        if request.isSecretMissing || isIncomplete, !purpose.isReconnect {
            let answer = await DialogCenter.shared.ask(T("저장 Host 확인 필요", "Saved Host needs attention"),
                isIncomplete ? T("사용자 이름, 이 Mac에서 사용할 개인 키 파일 또는 필요한 연결 경로가 지정되지 않았습니다. 연결 편집기에서 지정한 뒤 연결하세요.",
                                 "The user name, the private-key file for this Mac or the required route is missing. Set it in the connection editor before connecting.")
                : T("재연결에 필요할 수 있는 자격증명이 저장되어 있지 않거나 읽히지 않았습니다. 연결 편집기에서 비밀번호, 키 Passphrase, Proxy 또는 SSH Jump 자격증명을 확인한 뒤 연결하세요.",
                  "A credential that may be required for reconnect is not stored or could not be read. Review the password, key passphrase, and proxy or SSH Jump credentials in the connection editor before connecting."),
                primary: T("연결 정보 확인", "Review connection"), standard: .primary)
            if case .launch(let run) = purpose { run.finish(.cancelled) }
            if answer == .primary {
                request.savesHost = true
                edit(request)
            }
            return nil
        }
        request.savesHost = false
        if case .restore = purpose { request.target.startsTunnels = false }
        if case .reconnect(let old) = purpose {
            request.encoding = old.encoding
            request.target.startsTunnels = false
            guard !request.isSecretMissing, !isIncomplete, let previous = old.ssh?.request, previous.isSameTarget(request) else {
                await routeError(T("저장된 대상, 인증 또는 경로를 확인하세요.", "Review the saved target, credentials and route."))
                return nil
            }
        }
        adjust(&request)
        let launch: LaunchRun? = if case .launch(let run) = purpose { run } else { nil }
        if !request.target.login.triesAgentFirst, await !askCredentials(&request) {
            launch?.finish(.cancelled)
            return nil
        }
        if case .reconnect(let old) = purpose, !canReconnect(old) { return nil }
        return await open(request, launch: launch)
    }

    private func openTelnetHost(_ host: HostProfile, _ purpose: HostPurpose) async -> TerminalSession? {
        guard let request = host.telnetRequest else {
            await routeError(T("서버 주소를 확인하세요.", "Check the server address."))
            return nil
        }
        switch purpose {
        case .open: return await openTelnet(request)
        case .launch(let run): return await openTelnet(request, launch: run)
        case .restore: return nil
        case .reconnect:
            await routeError(T("SSH 프로필이 변경되었습니다.", "The SSH profile changed."))
            return nil
        }
    }

    private func openCommand(_ host: HostProfile, _ purpose: HostPurpose) async -> TerminalSession? {
        switch purpose {
        case .restore: return nil
        case .reconnect, .launch:
            await routeError(T("SSH 프로필이 변경되었습니다.", "The SSH profile changed."))
            return nil
        case .open: break
        }
        do {
            let command = try LaunchCommand(host.launchCommand)
            _ = try command.executable()
            if await open(command, name: host.displayName) { try? HostStore.shared.markConnected(host.id) }
            hosts.reload()
        } catch {
            await DialogCenter.shared.tell(T("외부 연결 명령 확인", "Review external connection command"),
                T("저장한 명령을 실행할 수 없습니다. 프로그램 설치와 PATH, 명령 내용을 확인하세요.", "The saved command could not launch. Check the installed program, PATH, and command.")
                    + "\n" + error.localizedDescription)
        }
        return nil
    }

    func routeError(_ text: String) async {
        _ = await DialogCenter.shared.ask(T("접속 경로를 확인하세요", "Review the connection route"),
            T("호스트 메뉴에서 허용된 경로와 경유 서버를 다시 선택하세요.", "Select an available route and gateway in the host menu.") + "\n" + text, close: T("닫기", "Close"))
    }

    private func showRouteIssue(_ host: HostProfile) async {
        let isUnsupported = host.route.state == .unsupported
        let message = isUnsupported
            ? T("이 저장 Host는 더 이상 지원하지 않는 연결 경로를 사용합니다. Host를 편집하여 Direct, Proxy 또는 SSH Jump 경로를 다시 선택하세요.",
                "This Saved Host uses a connection route that is no longer supported. Edit the host and select Direct, Proxy, or SSH Jump again.")
            : T("이 저장 Host의 연결 경로 정보가 손상되었습니다. Host를 편집하여 Direct, Proxy 또는 SSH Jump 경로를 다시 선택하세요.",
                "This Saved Host has corrupt connection-route data. Edit the host and select Direct, Proxy, or SSH Jump again.")
        let code = isUnsupported ? "SAVED_ROUTE_UNSUPPORTED" : "SAVED_ROUTE_CORRUPT"
        guard await DialogCenter.shared.ask(T("저장된 연결 경로 확인", "Saved route needs attention"), "\(message)\n\n\(T("오류 코드", "Error code")): \(code)",
                                            primary: T("Host 편집", "Edit host")) == .primary else { return }
        var clean = host
        clean.route = HostRoute()
        guard var request = try? await clean.request(route: .profile, hosts: .shared) else { return }
        (request.target.requiresRoute, request.savesHost) = (true, true)
        edit(request)
    }

    /// Opens the form with a connection to look at first.
    func edit(_ request: SSHRequest, editing: Bool = false) {
        home.fill(request, editing: editing)
        open(.home)
    }

    /// Opens the form with a saved host. It changes once the connection that the form then describes succeeds.
    func editHost(_ id: String) async {
        do {
            guard let host = try HostStore.shared.host(id) else { return await routeError(T("저장된 호스트가 삭제되었습니다.", "The saved host was deleted.")) }
            if host.isTelnet {
                guard let request = host.telnetRequest else { return await routeError(T("서버 주소를 확인하세요.", "Check the server address.")) }
                home.fill(request)
                return open(.home)
            }
            guard host.isSSH else { return }
            guard host.route.canConnect else { return await showRouteIssue(host) }
            var request = try await host.request(route: .profile, hosts: .shared)
            request.savesHost = true
            if !isQuitting { edit(request, editing: true) }
        } catch { await routeError(error.localizedDescription) }
    }

    private func askPassword(_ request: inout SSHRequest) async -> Bool {
        let password = Box(""), identity = request.identity
        let answer = await DialogCenter.shared.ask(T("접속 기록에서 연결", "Connect from history"), primary: T("연결", "Connect"), standard: .primary,
                                                   isPrimaryEnabled: { !password.value.isEmpty }) {
            VStack(alignment: .leading, spacing: 10) {
                MonoText(identity)
                BoxField(box: password, label: T("비밀번호", "Password"), placeholder: T("SSH 비밀번호 입력", "Enter SSH password"), isSecret: true)
            }
        }
        request.target.login.method = .password(password.value)
        return answer == .primary
    }

    /// Asks for what is not stored. A passphrase may stay empty.
    func askCredentials(_ request: inout SSHRequest) async -> Bool {
        struct Question { let label: String, isRequired: Bool, box: Box<String>, isJump: Bool }
        var questions: [Question] = []
        func add(_ login: SSHLogin, _ label: String, _ isJump: Bool) {
            switch login.method {
            case .password(""): questions.append(Question(label: "\(label) · \(T("비밀번호", "Password"))", isRequired: true, box: Box(""), isJump: isJump))
            case .key(let path, "") where PrivateKey.isEncrypted(file: path): questions.append(Question(label: "\(label) · \(T("키 암호 (선택)", "Key passphrase (optional)"))", isRequired: false, box: Box(""), isJump: isJump))
            default: break
            }
        }
        func name(_ login: SSHLogin) -> String { "\(login.user)@\(login.endpoint.host)" }
        add(request.target.login, name(request.target.login), false)
        if case .jump(let jump) = request.target.route { add(jump, "Bastion · \(name(jump))", true) }
        guard !questions.isEmpty else { return true }
        let fields = questions
        let answer = await DialogCenter.shared.ask(T("이번 연결의 인증", "Connection credentials"), primary: T("연결", "Connect"), standard: .primary,
                                                   isPrimaryEnabled: { fields.allSatisfy { !$0.isRequired || !$0.box.value.isEmpty } }) {
            VStack(alignment: .leading, spacing: 10) {
                ForEach(Array(fields.enumerated()), id: \.offset) { index, field in BoxField(box: field.box, label: field.label, isSecret: true, focuses: index == 0) }
            }
        }
        guard answer == .primary else { return false }
        func filled(_ login: SSHLogin, _ text: String) -> SSHLogin {
            var login = login
            if case .password = login.method { login.method = .password(text) }
            if case .key(let path, _) = login.method { login.method = .key(path: path, passphrase: text) }
            return login
        }
        for field in fields {
            if field.isJump, case .jump(let jump) = request.target.route { request.target.route = .jump(filled(jump, field.box.value)) }
            if !field.isJump { request.target.login = filled(request.target.login, field.box.value) }
        }
        return true
    }

    /// The route this person takes to a saved host, for once or from now on.
    func chooseRoute(_ id: String) async {
        do {
            guard let host = try HostStore.shared.host(id) else { return await routeError(T("저장된 호스트가 삭제되었습니다.", "The saved host was deleted.")) }
            var options: [(value: String, title: String)] = [("profile", T("공유 호스트 설정 따르기", "Use saved host route"))]
            if !host.route.disableDirect { options.append(("direct", T("직접 연결", "Direct"))) }
            for bastion in try HostStore.shared.bastions() where bastion.id != host.id {
                options.append((bastion.id, "Bastion · \(bastion.bastionTitle)"))
            }
            let current = switch try HostStore.shared.personalRoute(id) {
            case .profile: "profile"
            case .direct: "direct"
            case .bastion(let gateway): gateway
            }
            let choice = Box(current), all = options
            let isValid = { all.contains { $0.value == choice.value } }
            let answer = await DialogCenter.shared.ask(host.displayName, primary: T("이번만 연결", "Connect once"), secondary: T("내 기본값으로 저장", "Save my default"),
                                                       isPrimaryEnabled: isValid) { BoxChoice(box: choice, options: all, label: T("접속 경로", "Connection route")) }
            guard answer != .close, isValid() else { return }
            let route: HostStore.PersonalRoute = choice.value == "profile" ? .profile : choice.value == "direct" ? .direct : .bastion(choice.value)
            if answer == .secondary { try HostStore.shared.setPersonalRoute(route, for: host) } else { await openHost(id, route: route) }
        } catch { await routeError(error.localizedDescription) }
    }

    // MARK: - Again

    func canReconnect(_ session: TerminalSession) -> Bool {
        guard !isQuitting, workspace.sessions[session.id] != nil else { return false }
        // The shell can end while transfers still use the connection.
        var hasEnded: Bool { if case .disconnected = session.state { true } else { false } }
        guard let ssh = session.ssh else {
            if case .failed = session.state { return session.isTelnet }
            return session.isTelnet && (hasEnded || session.state == .closed)
        }
        return ssh.request.mode == .integrated && ssh.request.target.requiredHostKey == nil && (ssh.state == .failed || ssh.state == .disconnected || hasEnded)
    }

    func reconnect(_ session: TerminalSession) async {
        guard canReconnect(session), !session.isReconnecting else { return }
        session.isReconnecting = true
        defer { session.isReconnecting = false }
        if case .telnet(let endpoint) = session.kind { return await reconnectTelnet(session, endpoint) }
        guard let ssh = session.ssh else { return }
        if let id = ssh.request.hostID {
            let answer = await DialogCenter.shared.ask(T("새 SSH 셸 열기", "Open a new SSH shell"),
                "\(ssh.request.title) · \(ssh.request.identity)\n\n" + T("명령과 입력을 재생하지 않습니다. 전송은 파일에서 재개하고 터널은 직접 시작하세요.",
                                                                       "Commands and input will not replay. Resume transfers in Files and start tunnels manually."),
                primary: T("재연결", "Reconnect"))
            guard answer == .primary, canReconnect(session) else { return }
            guard let new = await openHost(id, purpose: .reconnect(session)), workspace.sessions[session.id] != nil else { return }
            if new.ssh?.isConnected == true { return replace(session.id, with: new) }
            // Why it failed has been shown. Another dead tab for every try would soon take all places.
            workspace.close(new.id)
            workspace.select(session.id)
            return
        }
        let answer = await DialogCenter.shared.ask(T("새 SSH 세션 준비", "Prepare a new SSH session"),
            T("재연결은 새 원격 Shell을 엽니다. 이전 명령과 터미널 입력은 자동으로 다시 실행하지 않습니다. 보안을 위해 비밀번호와 Passphrase를 다시 확인한 뒤 연결하세요.",
              "Reconnect opens a new remote shell. Previous commands and terminal input are not replayed. For safety, review the password or passphrase before connecting."),
            primary: T("연결 정보 확인", "Review connection"), standard: .primary)
        guard answer == .primary, canReconnect(session) else { return }
        var draft = ssh.request.withoutSecrets
        draft.encoding = session.encoding
        draft.target.tunnels = []
        (draft.isOneTimeBastion, draft.savesHost) = (false, false)
        edit(draft)
    }

    /// A new connection to the same server. Nothing that was typed is sent again.
    private func reconnectTelnet(_ session: TerminalSession, _ endpoint: Endpoint) async {
        var request = TelnetRequest(endpoint: endpoint, displayName: session.displayName)
        if let id = session.telnetHostID, let host = try? HostStore.shared.host(id), host.isTelnet, host.host == endpoint.host, host.port == endpoint.port {
            (request.hostID, request.tags) = (id, host.tags)
        }
        request.encoding = session.encoding
        guard let new = await openTelnet(request, reconnecting: session), new.opened == nil, workspace.sessions[session.id] != nil else { return }
        // Another dead tab for every try would soon take all places.
        workspace.close(new.id)
        workspace.select(session.id)
    }

    // MARK: - Questions while signing in

    var questions: SSHQuestions {
        SSHQuestions(
            trust: { key, endpoint in await Self.askTrust(key, endpoint) },
            replace: { saved, presented, endpoint in await Self.askReplacement(saved, presented, endpoint) },
            answer: { title, prompts in await Self.askAnswers(title, prompts) })
    }

    private static func askTrust(_ key: HostKey, _ endpoint: Endpoint) async -> HostKeyDecision {
        let answer = await DialogCenter.shared.ask(T("알 수 없는 SSH 호스트", "Unknown SSH host"), primary: T("신뢰하고 저장", "Trust and save"),
                                                   secondary: T("이번만 연결", "Connect once"), width: 520) {
            VStack(alignment: .leading, spacing: 9) {
                DialogText(T("이 서버의 공개 호스트키가 아직 저장되어 있지 않습니다. 아래 지문을 서버 관리자와 확인하세요.",
                             "This server's public host key is not saved yet. Verify the fingerprint with the server administrator."))
                MonoText(endpoint.description, .textPrimary)
                MonoText(key.type)
                MonoText(key.fingerprint, .accentTeal)
            }
        }
        return answer == .primary ? .save : answer == .secondary ? .once : .cancel
    }

    private static func askReplacement(_ saved: HostKey, _ presented: HostKey, _ endpoint: Endpoint) async -> String? {
        let isChecked = Box(false), reason = Box("")
        let answer = await DialogCenter.shared.ask(T("SSH 호스트 키 변경", "SSH host key changed"), primary: T("확인한 키로 교체", "Rotate verified key"), width: 540,
                                                   isPrimaryEnabled: { isChecked.value && KnownHosts.reason(reason.value) != nil }) {
            VStack(alignment: .leading, spacing: 10) {
                Note(T("경고: 저장된 호스트 키와 서버가 제시한 키가 다릅니다. 예상한 교체인지 별도 경로로 확인하기 전에는 계속하지 마세요.",
                       "Warning: the server key differs from the saved key. Do not continue until you verify the change through an independent channel."), .statusRed, size: 13)
                MonoText(endpoint.description, .textPrimary)
                KeyBlock(title: T("기존 키", "Saved key"), key: saved, role: .textMuted)
                KeyBlock(title: T("새 키", "Presented key"), key: presented, role: .statusAmber)
                BoxCheck(box: isChecked, label: T("서버 관리자와 두 지문을 직접 확인했습니다.", "I independently verified both fingerprints with the server administrator."))
                BoxField(box: reason, label: T("변경 사유", "Reason for rotation"),
                         placeholder: T("예: 계획된 서버 키 교체", "For example: planned server-key rotation"), focuses: false)
                Note(T("변경 사유는 이 Mac의 로컬 보안 활동 기록에 평문으로 저장됩니다. 비밀번호·OTP 등 비밀정보를 입력하지 마세요.",
                       "The reason is stored in plaintext in this Mac's local security activity. Do not enter passwords, OTPs, or other secrets."), size: 10)
            }
        }
        return answer == .primary && isChecked.value ? KnownHosts.reason(reason.value) : nil
    }

    private static func askAnswers(_ title: String, _ prompts: [SignInPrompt]) async -> [String]? {
        guard (1...16).contains(prompts.count) else { return nil }
        let boxes = prompts.map { _ in Box("") }
        let answer = await DialogCenter.shared.ask(T("SSH 추가 인증", "Additional SSH authentication"), primary: T("응답 전송", "Submit responses"), standard: .primary) {
            VStack(alignment: .leading, spacing: 9) {
                if !title.trimmed.isEmpty { Note(title, size: 12) }
                ForEach(prompts.indices, id: \.self) { index in
                    let text = String(prompts[index].text.trimmed.prefix(512))
                    BoxField(box: boxes[index], label: text.isEmpty ? T("응답", "Response") : text, isSecret: prompts[index].isSecret, focuses: index == 0)
                }
            }
        }
        return answer == .primary ? boxes.map(\.value) : nil
    }
}

// MARK: - Requests and saved hosts

extension SSHRequest {
    /// A shared host comes without the path of its key, because everyone has their own, and an imported one can lack the user.
    var isLoginIncomplete: Bool {
        func isMissing(_ login: SSHLogin) -> Bool {
            if case .key(let path, _) = login.method, path.trimmed.isEmpty { return true }
            return login.user.trimmed.isEmpty
        }
        if case .jump(let jump) = target.route, isMissing(jump) { return true }
        return isMissing(target.login)
    }

    /// The parts that are kept when this connection is saved as a host.
    var profile: HostProfile {
        var host = HostProfile()
        let login = target.login
        (host.displayName, host.host, host.port, host.username, host.authMethod) = (title, login.endpoint.host, login.endpoint.port, login.user, login.method.kind)
        if case .key(let path, _) = login.method { host.privateKeyPath = path }
        (host.tags, host.groupName, host.environment, host.isFavorite, host.tunnels) = (tags, group, environment, isFavorite, target.tunnels)
        var route = HostRoute(target.route.kind)
        switch target.route {
        case .direct: break
        case .http(let proxy), .socks4(let proxy), .socks5(let proxy):
            (route.host, route.port, route.username, route.proxyDns) = (proxy.host, proxy.port, proxy.user, proxy.resolvesNames)
        case .jump(let jump):
            (route.host, route.port, route.username, route.authMethod) = (jump.endpoint.host, jump.endpoint.port, jump.user, jump.method.kind.rawValue)
            if case .key(let path, _) = jump.method { route.privateKeyPath = path }
        case .command(let command): route.command = command
        }
        route.disableDirect = target.requiresRoute
        host.route = route
        return host
    }

    /// Whether this is the same server, person and way there. Secrets and tunnels do not count.
    func isSameTarget(_ other: SSHRequest) -> Bool {
        func key(_ target: SSHTarget) -> SSHTarget {
            var target = target.withoutSecrets
            (target.tunnels, target.startsTunnels, target.keepAliveSeconds, target.login.triesAgentFirst) = ([], false, 0, false)
            return target
        }
        return hostID != nil && hostID == other.hostID && credentialID == other.credentialID && environment == other.environment && key(target) == key(other.target)
    }
}

extension HostProfile {
    /// The connection to this host, with what is stored for it, over the given route.
    ///
    /// After an update macOS asks the user before it gives a secret that an earlier version stored. So they are read off the
    /// main thread, and the terminals go on meanwhile.
    @MainActor
    func request(route choice: HostStore.PersonalRoute, hosts: HostStore,
                 read: @escaping @Sendable (String) throws -> CredentialSecret? = { try CredentialVault.hosts.read($0) }) async throws -> SSHRequest {
        var ids = [credentialID]
        if case .bastion(let id) = choice { ids.append(try hosts.host(id)?.credentialID) }
        let wanted = ids.compactMap { $0 }
        let found = await Task.detached { wanted.reduce(into: [String: CredentialSecret]()) { $0[$1] = try? read($1) } }.value
        return try request(route: choice, hosts: hosts, secrets: { found[$0] })
    }

    /// The same for a host whose secrets are at hand or not needed.
    @MainActor
    func request(route choice: HostStore.PersonalRoute, hosts: HostStore, vault: CredentialVault) throws -> SSHRequest {
        try request(route: choice, hosts: hosts, secrets: { try? vault.read($0) })
    }

    @MainActor
    private func request(route choice: HostStore.PersonalRoute, hosts: HostStore, secrets: (String) -> CredentialSecret?) throws -> SSHRequest {
        guard let endpoint = Endpoint(host: host, port: port) else { throw InvalidValue(T("서버 주소를 확인하세요.", "Check the server address.")) }
        let stored = credentialID.flatMap(secrets), secret = stored ?? CredentialSecret()
        func method(_ kind: AuthMethod, _ path: String, _ password: String, _ passphrase: String) -> SSHMethod {
            switch kind {
            case .password: .password(password)
            case .key: .key(path: path, passphrase: passphrase)
            case .agent: .agent
            case .interactive: .interactive
            }
        }
        let login = SSHLogin(endpoint: endpoint, user: username, method: method(authMethod, privateKeyPath, secret.password, secret.privateKeyPassphrase))
        var target = SSHTarget(login: login, keepAliveSeconds: SettingsStore.shared.current.defaultKeepAliveSeconds, tunnels: tunnels)
        try HostStore.check(choice, for: self)
        switch choice {
        case .direct: break
        case .bastion(let id):
            guard let bastion = try hosts.host(id), bastion.canBeBastion, let endpoint = Endpoint(host: bastion.host, port: bastion.port) else {
                throw InvalidValue(T("경유 서버가 삭제되었거나 변경되었습니다.", "The bastion was deleted or changed."))
            }
            let secret = bastion.credentialID.flatMap(secrets) ?? CredentialSecret()
            target.route = .jump(SSHLogin(endpoint: endpoint, user: bastion.username,
                                          method: method(bastion.authMethod, bastion.privateKeyPath, secret.password, secret.privateKeyPassphrase)))
            target.requiresRoute = true
        case .profile:
            target.requiresRoute = route.disableDirect
            let proxy = ProxyServer(host: route.host, port: route.port, user: route.username, password: secret.routePassword, resolvesNames: route.proxyDns)
            switch route.kind {
            case .direct: break
            case .http: target.route = .http(proxy)
            case .socks4: target.route = .socks4(proxy)
            case .socks5: target.route = .socks5(proxy)
            case .command: target.route = .command(route.command)
            case .jump:
                guard let endpoint = Endpoint(host: route.host, port: route.port) else {
                    throw InvalidValue(T("경유 서버 주소를 확인하세요.", "Check the bastion address."))
                }
                target.route = .jump(SSHLogin(endpoint: endpoint, user: route.username,
                                              method: method(AuthMethod(text: route.authMethod), route.privateKeyPath, secret.routePassword, secret.routePrivateKeyPassphrase)))
            }
        }
        var request = SSHRequest(target: target)
        (request.displayName, request.tags, request.group, request.environment, request.isFavorite) = (displayName, tags, groupName, environment, isFavorite)
        (request.hostID, request.credentialID, request.remembersSecrets) = (id, credentialID, stored != nil)
        request.isSecretMissing = credentialID != nil && stored == nil
        return request
    }
}

// MARK: - Views of the questions

struct MonoText: View {
    let text: String
    var role = Palette.Role.textMuted
    @Environment(\.palette) private var palette
    init(_ text: String, _ role: Palette.Role = .textMuted) { (self.text, self.role) = (text, role) }

    var body: some View {
        Text(verbatim: text).font(.system(size: 12, design: .monospaced)).foregroundStyle(palette[role]).textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading)
    }
}

struct MonoBlock: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View { MonoText(text, .textPrimary).card(.inputBg, padding: 10, radius: 7) }
}

private struct KeyBlock: View {
    let title: String
    let key: HostKey
    let role: Palette.Role

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            FormLabel(title)
            MonoText(key.type)
            MonoText(key.fingerprint, role)
        }
        .card(.cardBg, padding: 10, radius: 7)
    }
}

private struct DoctorReport: View {
    let headline: String
    let failure: ConnectionFailure
    let stages: [ConnectionStage: StageStatus]
    let correlation: String
    let isPreflight: Bool
    @State private var isOpen = false
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(verbatim: headline).font(.system(size: 13, weight: .semibold)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
            if isPreflight { Note(failure.reason.text, .textPrimary, size: 12) }
            Note(failure.advice.text, size: 12)
            Expander(T("진단 상세", "Diagnostic details"), isOpen: $isOpen) {
                VStack(alignment: .leading, spacing: 10) {
                    VStack(alignment: .leading, spacing: 4) {
                        FormLabel(T("연결 단계", "Connection stages"))
                        ForEach(ConnectionStage.allCases, id: \.self) { stage in
                            let status = stages[stage] ?? .notStarted
                            HStack(spacing: 8) {
                                Text(verbatim: status.symbol).font(.system(size: 11, weight: .semibold)).foregroundStyle(palette[status.color]).frame(width: 14)
                                Text(verbatim: stage.title).font(.system(size: 10.5)).foregroundStyle(palette[.textPrimary])
                                Spacer()
                                Text(verbatim: status.title).font(.system(size: 9.5, design: .monospaced)).foregroundStyle(palette[status.color])
                            }
                            .accessibilityElement(children: .combine)
                        }
                    }
                    .card(.cardBg, padding: 10, radius: 7)
                    Text(verbatim: "\(failure.code) · \(failure.stage.title)").font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[.statusRed])
                    Text(verbatim: "correlation=\(correlation)").font(.system(size: 10.5, design: .monospaced)).foregroundStyle(palette[.textMuted])
                }
                .textSelection(.enabled)
            }
            Note(isPreflight ? T("복사 요약과 지원 번들은 Hostname·사용자 이름·비밀번호·경로를 포함하지 않습니다.",
                                 "The copied summary and support bundle exclude hostnames, usernames, passwords, and paths.")
                     : T("복사 요약에는 Hostname·사용자 이름·비밀번호·경로·터미널 내용이 포함되지 않습니다.",
                         "The copied summary excludes hostnames, usernames, passwords, paths, and terminal content."))
        }
    }
}
