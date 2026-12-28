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
    /// Bytes that came from the server. A change means that other users of the connection may go on.
    private(set) var received = 0
    /// The network connection itself is gone. libssh2 reports the end of a single channel with the same errors.
    private(set) var hasEnded = false
    private let wait: (SSHLink, Date) throws -> Void
    private let ask: (String, [SignInPrompt]) -> [String]?
    private var interactivePassword = ""
    private var interactiveCancelled = false
    private var hasAnswered = false
    private(set) var hostKey: HostKey?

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
        // libssh2 uses the same callbacks for the server and for the agent's socket.
        _ = sutty_agent_callbacks(session, { fd, buffer, count, flags, context in
            guard let owner = context?.pointee else { return -Int(EINVAL) }
            let link = Unmanaged<SSHLink>.fromOpaque(owner).takeUnretainedValue()
            return link.transfer(fd, event: Int16(POLLIN)) { recv(fd, buffer, count, flags) }
        }, { fd, buffer, count, flags, context in
            guard let owner = context?.pointee else { return -Int(EINVAL) }
            let link = Unmanaged<SSHLink>.fromOpaque(owner).takeUnretainedValue()
            return link.transfer(fd, event: Int16(POLLOUT)) { send(fd, buffer, count, flags) }
        })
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

    /// What is known about the server's key before connecting, and who decides about a new one.
    struct Trust {
        var saved: HostKey?
        /// Trusted for this connection only.
        var once: HostKey?
        /// The fingerprint given on the command line.
        var required: String?
        /// Called when the key is not one of these. It returns if the connection may go on.
        var decide: (HostKey) throws -> Void
    }

    /// Agrees on keys and checks who the server is, before anything about the user is sent.
    func open(by deadline: Date, trust: Trust) throws {
        if let known = trust.saved ?? trust.once { prefer(known.type) }
        guard try finish(by: deadline, { libssh2_session_handshake(session, socket) }) == 0 else { throw failure() }

        var length = 0
        var type: Int32 = 0
        guard let bytes = libssh2_session_hostkey(session, &length, &type), length > 0 else { throw failure() }
        let key = HostKey(data: Data(bytes: bytes, count: length))
        hostKey = key
        if let required = trust.required, required != key.fingerprint { throw ConnectionFailure.hostKeyMismatch(presented: key.fingerprint) }
        if key == trust.saved || (trust.saved == nil && key == trust.once) { return }
        try trust.decide(key)
    }

    var agreement: SSHAgreement {
        func method(_ kind: Int32) -> String { libssh2_session_methods(session, kind).map { String(cString: $0) } ?? "" }
        return SSHAgreement(serverVersion: libssh2_session_banner_get(session).map { String(cString: $0) } ?? "", clientVersion: "SSH-2.0-libssh2_\(LIBSSH2_VERSION)",
                            keyExchange: method(LIBSSH2_METHOD_KEX),
                            hostKeyAlgorithm: method(LIBSSH2_METHOD_HOSTKEY), hostKeyFingerprint: hostKey?.fingerprint ?? "",
                            cipherOut: method(LIBSSH2_METHOD_CRYPT_CS), cipherIn: method(LIBSSH2_METHOD_CRYPT_SC),
                            macOut: method(LIBSSH2_METHOD_MAC_CS), macIn: method(LIBSSH2_METHOD_MAC_SC),
                            compressionOut: method(LIBSSH2_METHOD_COMP_CS), compressionIn: method(LIBSSH2_METHOD_COMP_SC))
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
    func signIn(_ login: SSHLogin, by deadline: () -> Date) throws {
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

        if login.triesAgentFirst, methods.contains("publickey") {
            do { return try signInWithAgent(by: deadline) } catch ConnectionFailure.agentUnavailable, ConnectionFailure.agentEmpty,
                                                                 ConnectionFailure.rejected {}
        }

        switch login.method {
        case .password(var password):
            if password.isEmpty, methods.contains("password") {
                guard let answer = ask("\(user)@\(endpoint)", [SignInPrompt(text: "SSH password / 비밀번호", isSecret: true)])?.first else {
                    throw ConnectionFailure.cancelled
                }
                password = answer
            }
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
            let result = try PrivateKey.read(path, passphrase: passphrase) {
                ask("\(user)@\(endpoint)", [SignInPrompt(text: "Key passphrase", isSecret: true)])?.first
            }.use { key, passphrase in
                try finish(by: deadline()) {
                    libssh2_userauth_publickey_frommemory(session, user, Int(length), nil, 0, key.baseAddress, key.count, passphrase)
                }
            }
            switch result {
            case 0: return
            case LIBSSH2_ERROR_AUTHENTICATION_FAILED, LIBSSH2_ERROR_PUBLICKEY_UNVERIFIED: throw ConnectionFailure.rejected
            case LIBSSH2_ERROR_FILE, LIBSSH2_ERROR_KEYFILE_AUTH_FAILED: throw ConnectionFailure.passphrase
            default: throw failure()
            }

        case .agent:
            guard methods.contains("publickey") else { throw ConnectionFailure.methodUnavailable(offered) }
            try signInWithAgent(by: deadline)
        }
    }

    // The Unix agent code of libssh2 loops over partial transfers and cannot resume them on EAGAIN.
    // Wait here only for the agent, leaving the SSH transport nonblocking as usual.
    private func transfer(_ fd: Int32, event: Int16, operation: () -> Int) -> Int {
        if fd == socket {
            let result = operation()
            let code = result < 0 ? errno == EINTR ? EAGAIN : errno : 0
            if event == Int16(POLLIN), result > 0 { received &+= result }
            if event == Int16(POLLIN) && result == 0 || code != 0 && code != EAGAIN { hasEnded = true }
            return result < 0 ? -Int(code) : result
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
        agentFailure = nil
        agentDeadline = deadline()
        guard libssh2_agent_connect(agent) == 0, libssh2_agent_list_identities(agent) == 0 else {
            throw agentFailure ?? ConnectionFailure.agentUnavailable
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
        throw previous == nil ? ConnectionFailure.agentEmpty : .rejected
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
        if questions.count == 1, questions[0].isSecret, questions[0].text.lowercased().contains("password"), !link.interactivePassword.isEmpty {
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

/// A private key file, read into memory. PPK files are converted, so libssh2 sees one format.
struct PrivateKey {
    private let data: Data
    private let passphrase: String

    static func read(_ path: String, passphrase: String, ask: () -> String?) throws -> PrivateKey {
        let file = (path as NSString).expandingTildeInPath
        guard FileManager.default.fileExists(atPath: file) else { throw ConnectionFailure.keyFileMissing(path) }
        guard let handle = FileHandle(forReadingAtPath: file) else { throw ConnectionFailure.keyFileDenied(path) }
        defer { try? handle.close() }
        guard let data = try? handle.read(upToCount: 1024 * 1024), !data.isEmpty else { throw ConnectionFailure.keyFile((path as NSString).lastPathComponent) }
        var passphrase = passphrase
        if passphrase.isEmpty, isEncrypted(data) {
            guard let answer = ask() else { throw ConnectionFailure.cancelled }
            passphrase = answer
        }
        if PuttyKey.isPuttyKey(data) { return PrivateKey(data: try PuttyKey.openSSH(data, passphrase: passphrase), passphrase: "") }
        return PrivateKey(data: data, passphrase: passphrase)
    }

    /// Whether a passphrase has to be asked for. A file that cannot be read says so when it is used.
    static func isEncrypted(file: String) -> Bool {
        guard let handle = FileHandle(forReadingAtPath: (file as NSString).expandingTildeInPath) else { return false }
        defer { try? handle.close() }
        return (try? handle.read(upToCount: 1024 * 1024)).map(isEncrypted) ?? false
    }

    static func isEncrypted(_ data: Data) -> Bool {
        let text = String(decoding: data, as: UTF8.self)
        if PuttyKey.isPuttyKey(data) { return !text.contains("Encryption: none") }
        guard text.contains("BEGIN OPENSSH PRIVATE KEY") else { return text.contains("ENCRYPTED") }
        let body = text.split(whereSeparator: \.isNewline).filter { !$0.hasPrefix("-") }.joined()
        guard let bytes = Data(base64Encoded: body, options: .ignoreUnknownCharacters) else { return false }
        // The name of the cipher follows the 15 bytes of the format's name.
        return !bytes.dropFirst(15).starts(with: Data([0, 0, 0, 4]) + Data("none".utf8))
    }

    func use<Result>(_ body: (UnsafeBufferPointer<CChar>, String) throws -> Result) rethrows -> Result {
        try data.withUnsafeBytes { try body($0.bindMemory(to: CChar.self), passphrase) }
    }
}
