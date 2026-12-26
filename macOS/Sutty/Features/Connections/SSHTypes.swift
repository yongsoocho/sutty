import Foundation

enum SSHMethod: Equatable, Sendable {
    case password(String)
    case key(path: String, passphrase: String)
    case agent
    case interactive
}

struct SSHLogin: Equatable, Sendable {
    var endpoint: Endpoint
    var user: String
    var method: SSHMethod
}

struct SSHTarget: Equatable, Sendable {
    var login: SSHLogin
    /// The server the connection goes through. It has its own host key check and sign-in.
    var jump: SSHLogin?
}

enum HostKeyDecision: Sendable { case cancel, once, save }

struct SignInPrompt: Equatable, Sendable {
    let text: String
    let isSecret: Bool
}

/// Decisions only the user can make while a connection is being set up.
struct SSHQuestions: Sendable {
    var trust: @Sendable (HostKey, Endpoint) async -> HostKeyDecision
    /// Nil cancels the sign-in.
    var answer: @Sendable (_ title: String, _ prompts: [SignInPrompt]) async -> [String]?
}
