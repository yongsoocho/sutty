import Foundation

/// Everything the user chose for one SSH connection.
struct SSHRequest: Equatable {
    enum Mode: String { case integrated = "Integrated", terminalOnly = "TerminalOnly", filesOnly = "SftpOnly" }

    var target: SSHTarget
    var mode = Mode.integrated
    var displayName = ""
    var tags: [String] = []
    var group = ""
    var environment = HostEnvironment.unclassified
    var isFavorite = false
    var savesHost = false
    var remembersSecrets = false
    var hostID: String?
    var credentialID: String?
    /// The host names saved credentials that the Keychain did not give.
    var isSecretMissing = false
    /// Goes through a bastion for this time only. Never saved.
    var isOneTimeBastion = false
    /// The folder that the file browser shows first.
    var initialPath = "/"
    /// What the tab had that this one takes over from. Nil for the one of the settings. Kept in memory only.
    var encoding: TerminalEncoding?

    var identity: String { "\(target.login.user)@\(target.login.endpoint)" }
    /// What the user calls it, or user@server.
    var title: String { displayName.trimmed.isEmpty ? "\(target.login.user)@\(target.login.endpoint.host)" : displayName.trimmed }

    var withoutSecrets: SSHRequest {
        var request = self
        request.target = target.withoutSecrets
        return request
    }
}

/// What the user chose for one Telnet connection.
struct TelnetRequest: Equatable {
    var endpoint: Endpoint
    var displayName = ""
    var tags: [String] = []
    var group = ""
    var environment = HostEnvironment.unclassified
    var isFavorite = false
    var savesHost = false
    var hostID: String?
    /// As in `SSHRequest`.
    var encoding: TerminalEncoding?

    /// What is kept when it is saved as a host.
    var profile: HostProfile {
        var host = HostProfile()
        (host.launchKind, host.host, host.port, host.displayName) = (HostProfile.telnetKind, endpoint.host, endpoint.port, displayName)
        (host.tags, host.groupName, host.environment, host.isFavorite) = (tags, group, environment, isFavorite)
        return host
    }
}

extension HostProfile {
    /// Nil if the address cannot be one.
    var telnetRequest: TelnetRequest? {
        Endpoint(host: host, port: port).map {
            TelnetRequest(endpoint: $0, displayName: displayName, tags: tags, group: groupName, environment: environment, isFavorite: isFavorite, hostID: id)
        }
    }
}

/// One SSH connection of a tab: its state, its tunnels and the steps it took.
@MainActor
final class SSHSession: ObservableObject {
    enum State { case disconnected, connecting, connected, disconnecting, failed }
    enum Files { case notConnected, connecting, ready, unavailable }

    let id = UUID()
    let correlation = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
    /// Without secrets once the connection has been tried.
    @Published private(set) var request: SSHRequest
    @Published private(set) var state = State.disconnected
    @Published private(set) var files = Files.notConnected
    @Published private(set) var filesError: Bilingual?
    @Published private(set) var tunnels: [Tunnel]
    @Published private(set) var stages: [ConnectionStage: StageStatus] = [:]
    @Published private(set) var failure: ConnectionFailure?
    /// When the sign-in succeeded.
    private(set) var connected: Date?
    private(set) var agreement: SSHAgreement?
    private(set) var connection: SSHConnection?
    /// Called once when an open connection breaks.
    var onLost: (ConnectionFailure) -> Void = { _ in }

    private var job: SSHJob?
    private var runner: TunnelRunner?
    let log: SessionLog

    init(_ request: SSHRequest) {
        self.request = request
        tunnels = request.target.tunnels.map { Tunnel(id: UUID(), rule: $0) }
        log = SessionLog(session: id, title: request.title, endpoint: request.target.login.endpoint.description)
    }

    var isConnected: Bool { state == .connected }

    /// The host was saved after the connection was made.
    func saved(as host: HostProfile) {
        (request.hostID, request.credentialID, request.savesHost) = (host.id, host.credentialID, true)
        organized(as: host)
    }

    /// The saved host is filed differently. Remote edits show the environment, and a reconnection compares it.
    func organized(as host: HostProfile) { (request.environment, request.tags, request.group) = (host.environment, host.tags, host.groupName) }

    func note(_ stage: ConnectionStage, _ status: StageStatus) {
        stages[stage] = status
        ConnectionEvents.shared.append(correlation, stage, status)
    }

    /// Signs in. Throws a `ConnectionFailure`; then the session stays failed and cannot be used again.
    func connect(_ questions: SSHQuestions, knownHosts: KnownHosts = .shared) async throws {
        guard state == .disconnected else { return }
        state = .connecting
        let job = SSHJob()
        self.job = job
        var connector = SSHConnector(target: request.target, job: job, knownHosts: knownHosts, questions: questions, log: log)
        connector.report = { [weak self] stage, status in DispatchQueue.main.async { self?.note(stage, status) } }
        let result: Result<SSHConnection, Error> = await withCheckedContinuation { continuation in
            let thread = Thread { [connector] in
                let result = Result { try connector.connect() }
                job.wake.finish()
                continuation.resume(returning: result)
            }
            thread.name = "Sutty SSH sign-in"
            thread.stackSize = 1024 * 1024
            thread.start()
        }
        request = request.withoutSecrets
        self.job = nil
        switch result {
        case .success(let connection):
            guard state == .connecting else {
                await connection.close()
                throw ConnectionFailure.cancelled
            }
            self.connection = connection
            agreement = connection.agreement
            connected = .now
            connection.watch { [weak self] in self?.lost($0) }
            state = .connected
            runner = TunnelRunner(connection, log: log) { [weak self] id, state, error in self?.change(id, state, error) }
            if request.target.startsTunnels {
                for tunnel in tunnels { runner?.start(tunnel) }
                if tunnels.isEmpty { note(.tunnels, .skipped) }
            } else { note(.tunnels, .skipped) }
        case .failure(let error):
            let failure = error as? ConnectionFailure ?? .ssh(error.localizedDescription)
            fail(failure)
            throw failure
        }
    }

    func fail(_ failure: ConnectionFailure) {
        self.failure = failure
        log("SSH", failure)
        state = failure.isCancelled ? .disconnected : .failed
        files = .notConnected
    }

    func setFiles(_ files: Files, error: Bilingual? = nil) { (self.files, filesError) = (files, error) }

    private func lost(_ failure: ConnectionFailure) {
        guard state == .connected else { return }
        fail(failure)
        let old = connection
        connection = nil
        runner = nil
        tunnels = tunnels.map { Tunnel(id: $0.id, rule: $0.rule) }
        Task { await old?.close() }
        onLost(failure)
    }

    func close() async {
        job?.cancel()
        guard state == .connecting || state == .connected else { return }
        let wasConnected = state == .connected
        state = .disconnecting
        await connection?.close()
        connection = nil
        runner = nil
        files = .notConnected
        tunnels = tunnels.map { Tunnel(id: $0.id, rule: $0.rule) }
        state = .disconnected
        if wasConnected { log(.information, "SSH", "SSH 연결을 종료했습니다.", "The SSH connection was closed.") }
    }

    // MARK: Tunnels

    static let maximumTunnels = 32

    func addTunnel(_ rule: HostTunnel) {
        guard tunnels.count < Self.maximumTunnels else { return }
        tunnels.append(Tunnel(id: UUID(), rule: rule))
    }

    func startTunnel(_ id: UUID) {
        guard let tunnel = tunnels.first(where: { $0.id == id }), tunnel.state == .stopped || tunnel.state == .failed else { return }
        runner?.start(tunnel)
    }

    func stopTunnel(_ id: UUID) {
        guard let index = tunnels.firstIndex(where: { $0.id == id }), [.running, .starting].contains(tunnels[index].state) else { return }
        tunnels[index].state = .stopping
        runner?.stop(id)
    }

    private func change(_ id: UUID, _ state: Tunnel.State, _ error: Tunnel.Problem?) {
        guard let index = tunnels.firstIndex(where: { $0.id == id }) else { return }
        tunnels[index].state = state
        tunnels[index].error = error
        switch state {
        case .starting where stages[.tunnels] == nil || stages[.tunnels] == .skipped: note(.tunnels, .running)
        case .running where stages[.tunnels] == .running: note(.tunnels, .succeeded)
        case .failed: note(.tunnels, .failed("PORT_FORWARDING_FAILED"))
        default: break
        }
    }
}
