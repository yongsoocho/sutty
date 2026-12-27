import CLibssh2
import Darwin
import Foundation

/// One SSH connection. It is used on its owner's thread only and never blocks by itself: every
/// step that has to wait goes through `wait`, where the owner watches for cancellation.
final class SSHLink {
    // libssh2_init mutates process-wide state and must never run concurrently.
    private static let initialization = libssh2_init(0)
    private let endpoint: Endpoint
    private let user: String
    private let wake: Wake
    private let cancelled: () -> Bool
    private var agentDeadline = Date.distantPast
    private var agentFailure: ConnectionFailure?
    let socket: Int32
    let session: OpaquePointer
    private let wait: (SSHLink, Date) throws -> Void
    private let ask: (String, [SignInPrompt]) -> [String]?
    private var interactivePassword = ""
    private var interactiveCancelled = false
    private var hasAnswered = false

    /// Takes over the socket.
    init(
        login: SSHLogin, socket: Int32, wake: Wake, cancelled: @escaping () -> Bool,
        wait: @escaping (SSHLink, Date) throws -> Void, ask: @escaping (String, [SignInPrompt]) -> [String]?
    ) throws {
        self.endpoint = login.endpoint
        self.user = login.user
        self.wake = wake
        self.cancelled = cancelled
        self.socket = socket
        self.wait = wait
        self.ask = ask
        guard Self.initialization == 0, let created = libssh2_session_init_ex(nil, nil, nil, nil) else {
            Darwin.close(socket)
            throw ConnectionFailure.ssh("libssh2")
        }
        session = created
        libssh2_session_abstract(session).pointee = Unmanaged.passUnretained(self).toOpaque()
        libssh2_session_set_blocking(session, 0)
    }

    /// Runs one libssh2 call until it no longer has to wait.
    @discardableResult
    func finish(by deadline: Date, _ step: () -> Int32) throws -> Int32 {
        while true {
            let result = step()
            guard result == LIBSSH2_ERROR_EAGAIN else { return result }
            try wait(self, deadline)
        }
    }

    func failure() -> ConnectionFailure {
        var message: UnsafeMutablePointer<CChar>?
        let code = libssh2_session_last_error(session, &message, nil, 0)
        if [LIBSSH2_ERROR_SOCKET_DISCONNECT, LIBSSH2_ERROR_SOCKET_RECV, LIBSSH2_ERROR_SOCKET_SEND].contains(code) { return .lost }
        return .ssh(message.map { String(cString: $0) } ?? "\(code)")
    }

    /// Agrees on keys and checks who the server is, before anything about the user is sent.
    func open(by deadline: Date, knownHosts: KnownHosts, trust: (HostKey, Endpoint) -> HostKeyDecision) throws {
        let saved: HostKey?
        do { saved = try knownHosts.key(for: endpoint) } catch {
            throw ConnectionFailure.knownHosts(error.localizedDescription)
        }
        if let saved { prefer(saved.type) }
        guard try finish(by: deadline, { libssh2_session_handshake(session, socket) }) == 0 else { throw failure() }

        var length = 0
        var type: Int32 = 0
        guard let bytes = libssh2_session_hostkey(session, &length, &type), length > 0 else { throw failure() }
        let key = HostKey(data: Data(bytes: bytes, count: length))
        if let saved {
            guard saved == key else {
                throw ConnectionFailure.hostKeyChanged(
                    endpoint: endpoint.description, saved: saved.fingerprint, presented: key.fingerprint)
            }
            return
        }
        switch trust(key, endpoint) {
        case .cancel: throw ConnectionFailure.hostKeyRefused
        case .once: break
        case .save:
            do { try knownHosts.trust(key, for: endpoint) } catch {
                throw ConnectionFailure.knownHosts(error.localizedDescription)
            }
        }
    }

    /// A server has several keys. Ask for the kind that was saved, or a server that merely
    /// prefers another kind now would look like a changed one.
    private func prefer(_ type: String) {
        var names: UnsafeMutablePointer<UnsafePointer<CChar>?>?
        let count = libssh2_session_supported_algs(session, LIBSSH2_METHOD_HOSTKEY, &names)
        guard count > 0, let names else { return }
        defer { libssh2_free(session, names) }
        let supported = (0..<Int(count)).compactMap { names[$0].map { String(cString: $0) } }
        let wanted = type == "ssh-rsa" ? ["rsa-sha2-512", "rsa-sha2-256", "ssh-rsa"] : [type]
        let first = supported.filter { wanted.contains($0) }
        guard !first.isEmpty else { return }
        libssh2_session_method_pref(session, LIBSSH2_METHOD_HOSTKEY,
                                    (first + supported.filter { !wanted.contains($0) }).joined(separator: ","))
    }

    /// Uses only the method the user chose. A refused key never turns into a password sign-in.
    func signIn(_ method: SSHMethod, by deadline: () -> Date) throws {
        let length = UInt32(user.utf8.count)
        var offered = ""
        while true {
            if let list = libssh2_userauth_list(session, user, length) {
                offered = String(cString: list)
                break
            }
            if libssh2_userauth_authenticated(session) != 0 { return }
            guard libssh2_session_last_errno(session) == LIBSSH2_ERROR_EAGAIN else { throw failure() }
            try wait(self, deadline())
        }
        let methods = offered.split(separator: ",").map(String.init)

        switch method {
        case .password(let password):
            if methods.contains("password") {
                let result = try finish(by: deadline()) {
                    libssh2_userauth_password_ex(session, user, length, password, UInt32(password.utf8.count), nil)
                }
                if result == 0 { return }
                guard result == LIBSSH2_ERROR_AUTHENTICATION_FAILED else { throw failure() }
            }
            // Many servers ask for the same password this way instead, or for a code after it.
            guard methods.contains("keyboard-interactive") else {
                throw methods.contains("password") ? ConnectionFailure.rejected : .methodUnavailable(offered)
            }
            try signInInteractively(password: password, by: deadline)

        case .interactive:
            guard methods.contains("keyboard-interactive") else { throw ConnectionFailure.methodUnavailable(offered) }
            try signInInteractively(password: "", by: deadline)

        case .key(let path, let passphrase):
            guard methods.contains("publickey") else { throw ConnectionFailure.methodUnavailable(offered) }
            let file = (path as NSString).expandingTildeInPath
            guard let start = FileHandle(forReadingAtPath: file)?.readData(ofLength: 20) else { throw ConnectionFailure.keyFile }
            if start.starts(with: Data("PuTTY-User-Key-File".utf8)) { throw ConnectionFailure.puttyKey }
            let result = try finish(by: deadline()) {
                libssh2_userauth_publickey_fromfile_ex(session, user, length, nil, file, passphrase)
            }
            switch result {
            case 0: return
            case LIBSSH2_ERROR_AUTHENTICATION_FAILED, LIBSSH2_ERROR_PUBLICKEY_UNVERIFIED: throw ConnectionFailure.rejected
            case LIBSSH2_ERROR_FILE: throw ConnectionFailure.keyFile
            default: throw failure()
            }

        case .agent:
            guard methods.contains("publickey") else { throw ConnectionFailure.methodUnavailable(offered) }
            try signInWithAgent(by: deadline)
        }
    }

    // libssh2 uses the same callbacks for two sockets. Its Unix agent code loops
    // over partial transfers and cannot resume them on EAGAIN. Wait here only
    // for the agent, leaving the SSH transport nonblocking as usual.
    private func transfer(_ fd: Int32, event: Int16, operation: () -> Int) -> Int {
        if fd == socket {
            let result = operation()
            return result < 0 ? -Int(errno == EINTR ? EAGAIN : errno) : result
        }
        NetworkSocket.configure(fd)
        while !cancelled(), agentDeadline > Date() {
            var descriptors = [pollfd(fd: fd, events: event, revents: 0),
                               pollfd(fd: wake.reader, events: Int16(POLLIN), revents: 0)]
            if poll(&descriptors, 2, NetworkSocket.milliseconds(until: agentDeadline)) < 0 {
                if errno == EINTR { continue }
                return -Int(errno)
            }
            if descriptors[1].revents != 0 { wake.drain() }
            guard !cancelled(), descriptors[0].revents != 0 else { continue }
            let result = operation()
            if result >= 0 { return result }
            if errno != EINTR, errno != EAGAIN { return -Int(errno) }
        }
        agentFailure = cancelled() ? .cancelled : .timedOut
        return -Int(ECANCELED)
    }

    private func signInWithAgent(by deadline: () -> Date) throws {
        guard let agent = libssh2_agent_init(session) else { throw failure() }
        defer { libssh2_agent_free(agent) }
        let original = sutty_agent_callbacks(session, { fd, buffer, count, flags, context in
            guard let owner = context?.pointee else { return -Int(EINVAL) }
            let link = Unmanaged<SSHLink>.fromOpaque(owner).takeUnretainedValue()
            return link.transfer(fd, event: Int16(POLLIN)) { recv(fd, buffer, count, flags) }
        }, { fd, buffer, count, flags, context in
            guard let owner = context?.pointee else { return -Int(EINVAL) }
            let link = Unmanaged<SSHLink>.fromOpaque(owner).takeUnretainedValue()
            return link.transfer(fd, event: Int16(POLLOUT)) { send(fd, buffer, count, flags) }
        })
        defer { sutty_restore_callbacks(session, original) }
        agentDeadline = deadline()
        guard libssh2_agent_connect(agent) == 0, libssh2_agent_list_identities(agent) == 0 else {
            throw agentFailure ?? ConnectionFailure.agent
        }
        var identity: UnsafeMutablePointer<libssh2_agent_publickey>?
        var previous: UnsafeMutablePointer<libssh2_agent_publickey>?
        while libssh2_agent_get_identity(agent, &identity, previous) == 0 {
            agentDeadline = deadline()
            let result = try finish(by: agentDeadline) { libssh2_agent_userauth(agent, user, identity) }
            if let agentFailure { throw agentFailure }
            if result == 0 { return }
            previous = identity
        }
        throw previous == nil ? ConnectionFailure.agent : .rejected
    }

    private func signInInteractively(password: String, by deadline: () -> Date) throws {
        interactivePassword = password
        interactiveCancelled = false
        defer { interactivePassword = "" }
        var limit = deadline()
        var result: Int32
        while true {
            hasAnswered = false
            result = libssh2_userauth_keyboard_interactive_ex(session, user, UInt32(user.utf8.count), Self.respond)
            guard result == LIBSSH2_ERROR_EAGAIN else { break }
            // The time the user takes to answer does not count against the server.
            if hasAnswered { limit = deadline() }
            try wait(self, limit)
        }
        if interactiveCancelled { throw ConnectionFailure.cancelled }
        switch result {
        case 0: return
        case LIBSSH2_ERROR_AUTHENTICATION_FAILED, LIBSSH2_ERROR_PUBLICKEY_UNVERIFIED: throw ConnectionFailure.rejected
        default: throw failure()
        }
    }

    // libssh2 frees each answer, so it has to come from malloc.
    private static let respond: @convention(c) (
        UnsafePointer<CChar>?, Int32, UnsafePointer<CChar>?, Int32, Int32,
        UnsafePointer<LIBSSH2_USERAUTH_KBDINT_PROMPT>?, UnsafeMutablePointer<LIBSSH2_USERAUTH_KBDINT_RESPONSE>?,
        UnsafeMutablePointer<UnsafeMutableRawPointer?>?
    ) -> Void = { _, _, instruction, instructionLength, count, prompts, responses, abstract in
        guard count > 0, let prompts, let responses, let owner = abstract?.pointee else { return }
        let link = Unmanaged<SSHLink>.fromOpaque(owner).takeUnretainedValue()
        let questions = (0..<Int(count)).map { index in
            SignInPrompt(text: prompts[index].text.map {
                String(decoding: UnsafeBufferPointer(start: $0, count: prompts[index].length), as: UTF8.self)
            } ?? "", isSecret: prompts[index].echo == 0)
        }
        link.hasAnswered = true
        var answers: [String]?
        if questions.count == 1, questions[0].isSecret, !link.interactivePassword.isEmpty {
            answers = [link.interactivePassword]
            link.interactivePassword = ""
        } else if !link.interactiveCancelled {
            let title = instruction.map {
                String(decoding: UnsafeRawBufferPointer(start: $0, count: Int(instructionLength)), as: UTF8.self)
            } ?? ""
            answers = link.ask(title, questions)
            link.interactiveCancelled = answers == nil
        }
        for index in 0..<Int(count) {
            let text = answers.flatMap { index < $0.count ? $0[index] : nil } ?? ""
            responses[index].text = strdup(text)
            responses[index].length = UInt32(text.utf8.count)
        }
    }

    func openChannel(_ deadline: Date, _ open: () -> OpaquePointer?) throws -> OpaquePointer {
        while true {
            if let channel = open() { return channel }
            guard libssh2_session_last_errno(session) == LIBSSH2_ERROR_EAGAIN else { throw failure() }
            try wait(self, deadline)
        }
    }

    /// What the connection needs from its socket before it can go on.
    var events: Int16 {
        let needsWrite = libssh2_session_block_directions(session) & LIBSSH2_SESSION_BLOCK_OUTBOUND != 0
        return Int16(POLLIN) | (needsWrite ? Int16(POLLOUT) : 0)
    }

    /// Says goodbye if that is possible at once, then frees everything.
    func close(polite: Bool) {
        if polite { libssh2_session_disconnect_ex(session, 11, "", "") }
        shutdown(socket, SHUT_RDWR)
        for _ in 0..<100 {
            if libssh2_session_free(session) != LIBSSH2_ERROR_EAGAIN { break }
        }
        Darwin.close(socket)
    }
}
