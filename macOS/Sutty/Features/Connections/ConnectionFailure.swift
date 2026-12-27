import Foundation

/// The steps of a connection, in order. A report names the step that failed.
enum ConnectionStage: String, CaseIterable, Codable, Sendable {
    case input = "InputValidation", network = "DnsAndTcp", route = "ProxyOrJumpRoute", handshake = "SshHandshake", hostKey = "HostKey",
         signIn = "Authentication", terminal = "Pty", sftp = "SftpSubsystem", tunnels = "PortForwarding"

    @MainActor var title: String {
        switch self {
        case .input: T("입력값 검증", "Input validation")
        case .network: T("DNS·TCP", "DNS and TCP")
        case .route: T("Proxy·Jump 경로", "Proxy or jump route")
        case .handshake: T("SSH 핸드셰이크", "SSH handshake")
        case .hostKey: T("호스트 키", "Host key")
        case .signIn: T("인증", "Authentication")
        case .terminal: "PTY"
        case .sftp: "SFTP subsystem"
        case .tunnels: T("포트 포워딩", "Port forwarding")
        }
    }
}

enum StageStatus: Equatable, Sendable {
    case notStarted, running, succeeded, cancelled, skipped
    /// With the error code.
    case failed(String)

    @MainActor var title: String {
        switch self {
        case .notStarted: T("미실행", "Not run")
        case .running: T("진행 중", "Running")
        case .succeeded: T("성공", "Succeeded")
        case .cancelled: T("취소", "Cancelled")
        case .skipped: T("건너뜀", "Skipped")
        case .failed(let code): "\(T("실패", "Failed")) · \(code)"
        }
    }

    var symbol: String {
        switch self {
        case .notStarted: "○"
        case .running: "…"
        case .succeeded: "✓"
        case .cancelled: "!"
        case .skipped: "—"
        case .failed: "×"
        }
    }

    var color: Palette.Role {
        switch self {
        case .notStarted, .skipped: .textFaint
        case .running: .accentTeal
        case .succeeded: .statusGreen
        case .cancelled: .statusAmber
        case .failed: .statusRed
        }
    }
}

indirect enum ConnectionFailure: LocalizedError, Equatable, Sendable {
    case invalidInput(String)
    case unknownHost(String)
    case refused
    case unreachable(String)
    case timedOut
    case lost
    case cancelled
    case directBlocked
    case hostKeyChanged(endpoint: String, saved: String, presented: String)
    case hostKeyRefused
    case hostKeyMismatch(presented: String)
    case knownHosts(String)
    case keyFileMissing(String)
    case keyFileDenied(String)
    case keyFile(String)
    case passphrase
    case agentUnavailable
    case agentEmpty
    case rejected
    case methodUnavailable(String)
    case shell
    case sftp(String)
    case tunnel(String)
    case proxy(String)
    case proxyRejected
    /// Something in the route failed, before the server itself was reached.
    case route(HostRoute.Kind, ConnectionFailure)
    case ssh(String)

    var stage: ConnectionStage {
        switch self {
        case .invalidInput: .input
        case .unknownHost, .refused, .unreachable, .timedOut: .network
        case .directBlocked, .proxy, .proxyRejected, .route: .route
        case .lost, .cancelled, .ssh: .handshake
        case .hostKeyChanged, .hostKeyRefused, .hostKeyMismatch, .knownHosts: .hostKey
        case .keyFileMissing, .keyFileDenied, .keyFile, .passphrase, .agentUnavailable, .agentEmpty, .rejected, .methodUnavailable: .signIn
        case .shell: .terminal
        case .sftp: .sftp
        case .tunnel: .tunnels
        }
    }

    /// The code Sutty for Windows shows for the same problem.
    var code: String {
        switch self {
        case .invalidInput: "INPUT_INVALID"
        case .unknownHost: "DNS_LOOKUP_FAILED"
        case .refused: "TCP_CONNECTION_REFUSED"
        case .unreachable: "TCP_UNREACHABLE"
        case .timedOut: "TCP_TIMED_OUT"
        case .lost, .ssh: "SSH_HANDSHAKE_FAILED"
        case .cancelled: "CONNECTION_CANCELLED"
        case .directBlocked: "ROUTE_POLICY_BLOCKED"
        case .hostKeyChanged: "HOST_KEY_CHANGED"
        case .hostKeyRefused, .hostKeyMismatch, .knownHosts: "HOST_KEY_REJECTED"
        case .keyFileMissing: "AUTH_KEY_FILE_MISSING"
        case .keyFileDenied: "AUTH_KEY_FILE_ACCESS_DENIED"
        case .keyFile, .passphrase, .agentUnavailable, .agentEmpty, .rejected, .methodUnavailable: "AUTHENTICATION_FAILED"
        case .shell: "PTY_REQUEST_FAILED"
        case .sftp: "SFTP_SUBSYSTEM_UNAVAILABLE"
        case .tunnel: "PORT_FORWARDING_FAILED"
        case .proxy: "ROUTE_FAILED"
        case .proxyRejected: "ROUTE_AUTHENTICATION_FAILED"
        case .route(let kind, let failure):
            switch failure {
            case .refused: kind == .socks5 ? "ROUTE_SOCKS5_REFUSED" : kind == .jump ? "ROUTE_JUMP_REFUSED" : "ROUTE_PROXY_REFUSED"
            case .timedOut: "ROUTE_TIMED_OUT"
            case .cancelled, .hostKeyChanged, .hostKeyRefused, .hostKeyMismatch, .knownHosts, .proxyRejected: failure.code
            case _ where failure.stage == .signIn: "ROUTE_AUTHENTICATION_FAILED"
            default: "ROUTE_FAILED"
            }
        }
    }

    var isCancelled: Bool {
        if case .route(_, let failure) = self { return failure.isCancelled }
        return self == .cancelled
    }

    /// What happened.
    var reason: Bilingual {
        switch self {
        case .invalidInput(let text): Bilingual(text)
        case .unknownHost(let host): Bilingual("호스트 이름을 찾지 못했습니다: \(host)", "The host name could not be resolved: \(host)")
        case .refused: Bilingual("서버가 연결을 거부했습니다.", "The server refused the connection.")
        case .unreachable(let text): Bilingual("서버에 도달할 수 없습니다: \(text)", "The server could not be reached: \(text)")
        case .timedOut: Bilingual("서버가 제한 시간 안에 응답하지 않았습니다.", "The server did not answer in time.")
        case .lost: Bilingual("연결이 끊어졌습니다.", "The connection was lost.")
        case .cancelled: Bilingual("연결을 취소했습니다.", "The connection was cancelled.")
        case .directBlocked: Bilingual("Direct 연결이 정책으로 차단되었습니다.", "Direct connections are disabled by the active connection policy.")
        case .hostKeyChanged(let endpoint, let saved, let presented):
            Bilingual("\(endpoint)의 호스트 키가 변경되어 연결을 차단했습니다. 저장된 키: \(saved) 새 키: \(presented)",
                      "The host key of \(endpoint) has changed, so the connection was blocked. Saved: \(saved) Presented: \(presented)")
        case .hostKeyRefused: Bilingual("서버 호스트 키를 신뢰하지 않아 연결을 취소했습니다.",
                                        "The connection was cancelled because the server host key was not trusted.")
        case .hostKeyMismatch(let presented): Bilingual("서버 키가 지정한 -hostkey 지문과 다릅니다: \(presented)",
                                                        "The server key does not match the given -hostkey fingerprint: \(presented)")
        case .knownHosts(let text): Bilingual("저장된 호스트 키를 사용할 수 없습니다: \(text)", "The saved host keys could not be used: \(text)")
        case .keyFileMissing(let path): Bilingual("키 파일을 찾을 수 없습니다: \(path)", "The key file was not found: \(path)")
        case .keyFileDenied(let path): Bilingual("키 파일을 읽을 권한이 없습니다: \(path)", "Permission was denied while reading the key file: \(path)")
        case .keyFile(let text): Bilingual("키 파일을 읽을 수 없습니다: \(text)", "The private key could not be read: \(text)")
        case .passphrase: Bilingual("이 키는 passphrase가 필요하거나 입력한 passphrase가 맞지 않습니다.",
                                    "The key needs a passphrase, or the passphrase is wrong.")
        case .agentUnavailable: Bilingual("SSH Agent에 연결할 수 없습니다. ssh-add로 키를 등록하세요.",
                                          "The SSH agent is not available. Add a key with ssh-add.")
        case .agentEmpty: Bilingual("SSH Agent에 사용할 수 있는 키가 없습니다. ssh-add로 키를 추가하세요.",
                                    "The SSH agent has no usable key. Add one with ssh-add.")
        case .rejected: Bilingual("SSH 인증에 실패했습니다.", "SSH authentication failed.")
        case .methodUnavailable(let offered): Bilingual("서버가 이 인증 방법을 허용하지 않습니다. 허용: \(offered)",
                                                        "The server does not accept this sign-in method. It offers: \(offered)")
        case .shell: Bilingual("서버가 터미널을 열지 않았습니다.", "The server did not open a terminal.")
        case .sftp(let text): Bilingual("SFTP를 열 수 없습니다: \(text)", "SFTP could not be opened: \(text)")
        case .tunnel(let text): Bilingual("터널을 시작하지 못했습니다: \(text)", "The tunnel could not be started: \(text)")
        case .proxy(let text): Bilingual("프록시 연결에 실패했습니다: \(text)", "The proxy connection failed: \(text)")
        case .proxyRejected: Bilingual("프록시 인증에 실패했습니다.", "The proxy rejected the sign-in.")
        case .route(let kind, let failure):
            Bilingual("\(kind.rawValue) 경로: \(failure.reason.korean)", "\(kind.rawValue) route: \(failure.reason.english)")
        case .ssh(let text): Bilingual("SSH 연결에 실패했습니다: \(text)", "The SSH connection failed: \(text)")
        }
    }

    /// What the user can do about it.
    var advice: Bilingual {
        switch code {
        case "INPUT_INVALID": Bilingual("호스트, 포트, 사용자 이름과 선택한 인증 설정을 확인하세요.",
                                        "Check the host, port, username, and selected authentication settings.")
        case "DNS_LOOKUP_FAILED": Bilingual("주소와 DNS 설정을 확인하세요.", "Check the address and DNS settings.")
        case "TCP_CONNECTION_REFUSED": Bilingual("SSH 서비스가 실행 중인지와 포트·방화벽 설정을 확인하세요.",
                                                 "Check that the SSH service is running and verify the port and firewall.")
        case "TCP_TIMED_OUT", "TCP_UNREACHABLE": Bilingual("네트워크, VPN, 방화벽과 대상 서버 상태를 확인하세요.",
                                                          "Check the network, VPN, firewall, and target server status.")
        case "ROUTE_POLICY_BLOCKED": Bilingual("선택한 Proxy·Jump 경로와 Direct 연결 금지 정책을 확인하세요.",
                                               "Check the selected proxy or jump route and the direct-connection policy.")
        case "ROUTE_SOCKS5_REFUSED", "ROUTE_PROXY_REFUSED", "ROUTE_JUMP_REFUSED":
            Bilingual("Proxy·Jump 주소, 포트, 서비스 상태와 인증 정보를 확인하세요.",
                      "Check the proxy or jump address, port, service status, and authentication.")
        case "ROUTE_AUTHENTICATION_FAILED": Bilingual("Proxy 또는 Jump Host 인증 정보를 확인하세요.",
                                                      "Check the proxy or jump-host authentication settings.")
        case "ROUTE_TIMED_OUT", "ROUTE_FAILED": Bilingual("Proxy·Jump 경로 설정과 중간 서버 상태를 확인하세요.",
                                                         "Check the proxy or jump route and the intermediate server.")
        case "SSH_HANDSHAKE_FAILED": Bilingual("서버의 SSH 버전, 암호화 정책과 연결 제한을 확인하세요.",
                                              "Check the server SSH version, cryptographic policy, and connection limits.")
        case "HOST_KEY_CHANGED": Bilingual("자동 교체하지 말고 관리자에게 새 지문을 별도 경로로 확인하세요.",
                                          "Do not replace the key automatically; verify the new fingerprint out of band.")
        case "HOST_KEY_REJECTED": Bilingual("표시된 호스트 키 지문을 별도 경로로 확인한 뒤 신뢰 여부를 결정하세요.",
                                           "Verify the displayed host-key fingerprint out of band before trusting it.")
        case "AUTH_KEY_FILE_MISSING": Bilingual("개인키 파일 위치를 다시 선택하세요.", "Select the private-key file again.")
        case "AUTH_KEY_FILE_ACCESS_DENIED": Bilingual("개인키 파일 읽기 권한을 확인하세요.", "Check read permission for the private-key file.")
        case "AUTHENTICATION_FAILED": Bilingual("사용자 이름, 비밀번호, 개인키, Agent 및 OTP 설정을 확인하세요.",
                                               "Check the username, password, private key, Agent, and OTP settings.")
        case "PTY_REQUEST_FAILED": Bilingual("서버 계정의 PTY 허용 정책과 셸 설정을 확인하세요.",
                                            "Check the server account PTY policy and shell configuration.")
        case "SFTP_SUBSYSTEM_UNAVAILABLE": Bilingual("서버의 SFTP subsystem 설정과 계정 권한을 확인하세요.",
                                                    "Check the server SFTP subsystem configuration and account permissions.")
        case "PORT_FORWARDING_FAILED": Bilingual("Bind 주소·포트 충돌과 서버 forwarding 정책을 확인하세요.",
                                                "Check bind-address or port conflicts and the server forwarding policy.")
        case "CONNECTION_CANCELLED": Bilingual("취소가 의도된 것인지 확인한 뒤 필요하면 다시 시도하세요.",
                                              "Confirm that cancellation was intentional, then retry if needed.")
        default: Bilingual("연결 설정을 확인한 뒤 다시 시도하세요.", "Review the connection settings and retry.")
        }
    }

    var errorDescription: String? {
        if Thread.isMainThread { return MainActor.assumeIsolated { reason.text } }
        return reason.english
    }

    /// The failure as a step of the given route, unless the route is a direct connection.
    func inside(_ route: SSHRoute) -> ConnectionFailure {
        if case .route = self { return self }
        return route == .direct || isCancelled ? self : .route(route.kind, self)
    }
}
