import Darwin
import Foundation
import Testing
@testable import Sutty

/// A server on loopback that takes one connection after the other, sends a line and ends when it is told to.
final class PlainServer: @unchecked Sendable {
    let port: Int
    private let listener: Int32
    private let lock = NSLock()
    private var clients: [Int32] = []

    init(greeting: String = "ready\r\n") throws {
        port = try SSHServer.freePort()
        listener = try NetworkSocket.listen(host: "127.0.0.1", port: port)
        _ = fcntl(listener, F_SETFL, fcntl(listener, F_GETFL) & ~O_NONBLOCK)
        Thread.detachNewThread { [listener, weak self] in
            while case let client = accept(listener, nil, nil), client >= 0 {
                _ = Array(greeting.utf8).withUnsafeBytes { Darwin.write(client, $0.baseAddress!, $0.count) }
                self?.lock.withLock { self?.clients.append(client) }
            }
        }
    }

    deinit { close(listener); hangUp() }

    var endpoint: Endpoint { Endpoint(host: "127.0.0.1", port: port)! }
    var count: Int { lock.withLock { clients.count } }

    /// Ends every connection as a server does, without a reason.
    func hangUp() {
        for client in lock.withLock({ defer { clients = [] }; return clients }) { shutdown(client, SHUT_RDWR); close(client) }
    }
}

/// Which end of a remote shell closes its tab, and what commands send to a server that does not write UTF-8.
@MainActor
@Suite(.serialized, .timeLimit(.minutes(1)))
struct SessionEndTests {
    private func eventually(_ what: String, _ condition: () -> Bool) async throws {
        for _ in 0..<500 where !condition() { try await Task.sleep(for: .milliseconds(10)) }
        try #require(condition(), "\(what)")
    }

    private func isDisconnected(_ session: TerminalSession) -> Bool { if case .disconnected = session.state { true } else { false } }

    private func shell(_ server: SSHServer, _ encoding: TerminalEncoding = .utf8, mode: SSHRequest.Mode = .integrated) async throws -> (TerminalSession, Workspace) {
        let workspace = Workspace(), session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()), mode: mode)))
        session.encoding = encoding
        try await session.connect(Answers().make())
        return (session, workspace)
    }

    /// Nothing tells a logout from a server that ends the shell, neither status 0 nor what was typed last. So the tab always stays
    /// with its output. Whoever waits for the shell is told all the same.
    @Test func noEndOfAnSSHShellClosesItsTab() async throws {
        let server = try SSHServer()
        for typed in ["exit 0\r", "\u{4}", "exit 3\r", "kill -9 $$\r"] {
            let (session, workspace) = try await shell(server)
            try await eventually("the shell is ready") { !session.view.visibleText.isEmpty }
            try await expectStays(session, typed) { session.type(typed) }
            await workspace.closeAll()
        }
    }

    /// As with TMOUT, on its own or a moment after Return: the shell ends in good order, with status 0.
    @Test(arguments: [false, true]) func aShellThatTheServerEndsStays(_ hasTyped: Bool) async throws {
        // The command would take the place of SFTP too and wait there for a line.
        let command = (hasTyped ? "read line; " : "") + "echo last-words; sleep 1; exit 0"
        let (session, workspace) = try await shell(SSHServer(extra: "ForceCommand \(command)"), mode: .terminalOnly)
        try await expectStays(session, command) { if hasTyped { session.type("ls\r") } }
        #expect(session.view.visibleText.contains("last-words"))
        await workspace.closeAll()
    }

    /// Telnet has no way to say how a session ended.
    @Test func noEndOfTelnetClosesItsTab() async throws {
        let server = try PlainServer()
        for typed in ["exit\r", "\u{4}", "exit", ""] {
            let session = TerminalSession(.telnet(server.endpoint))
            session.start()
            try await eventually("the connection opens") { session.state == .open && server.count == 1 && session.view.visibleText.contains("ready") }
            try await expectStays(session, typed, mayBreak: !typed.isEmpty) {
                session.type(typed)
                server.hangUp()
            }
            // With input that the server has not read, its end arrives as a broken connection. A caller then waits for a reconnect.
            #expect(session.view.visibleText.contains("ready"))
            await session.close()
        }
        // One that never opened has failed.
        let refused = TerminalSession(.telnet(try #require(Endpoint(host: "127.0.0.1", port: SSHServer.freePort()))))
        refused.start()
        try await eventually("the connection is refused") { if case .failed = refused.state { true } else { false } }
    }

    private func expectStays(_ session: TerminalSession, _ what: String, mayBreak: Bool = false, when end: () -> Void) async throws {
        var mayClose = false, ends = 0
        (session.onEnded, session.onRemoteEnd) = ({ mayClose = true }, { ends += 1 })
        end()
        try await eventually("the shell ends") { session.state != .open && session.ssh?.state ?? .disconnected == .disconnected }
        try await Task.sleep(for: .milliseconds(100))
        #expect(isDisconnected(session) && !mayClose && (ends == 1 || mayBreak && ends == 0), "\(what)")
    }

    // MARK: Commands

    /// What the server gets and what it answers are both in its encoding. Characters are not cut, wherever a piece ends.
    @Test func aCommandSpeaksTheEncodingOfItsTab() async throws {
        let (session, workspace) = try await shell(SSHServer(), .eucKR), runner = try #require(session.runner)
        #expect(await runner.run("printf '가나' | xxd -p").output.trimmed == "b0a1b3aa")
        let read = await runner.run("printf '\\307\\321'; sleep 0.1; printf '\\261'; sleep 0.1; printf '\\333'; printf '\\260\\241' >&2")
        #expect(read.output == "한글" && read.error == "가")
        let refused = await runner.run("touch /tmp/sutty-😀")
        #expect(refused.status == nil && refused.error.contains("EUC-KR"))
        await workspace.closeAll()
    }

    /// Each target gets the command as it reads it. One that cannot is told apart, and the others still get it.
    @Test func eachTargetOfABroadcastHasItsOwnEncoding() async throws {
        let workspace = Workspace(), multi = MultiCommand(workspace)
        // A server for each tab: tabs of one account on one server run a broadcast once, whatever their encodings.
        let encodings = [TerminalEncoding.utf8, .eucKR, .latin1], servers = try encodings.map { _ in try SSHServer() }
        var sessions: [TerminalSession] = []
        for (encoding, server) in zip(encodings, servers) {
            let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
            session.encoding = encoding
            try await session.connect(Answers().make())
            sessions.append(session)
        }
        multi.selectPage()
        let changed = sessions[1]
        let answers = Task {
            while !Task.isCancelled {
                if DialogCenter.shared.current != nil {
                    // The user has read about the target as it was. A change from here on is for the next command.
                    changed.encoding = .utf8
                    DialogCenter.shared.reply(.primary)
                }
                try? await Task.sleep(for: .milliseconds(20))
            }
        }
        #expect(await multi.run("printf '가' | xxd -p; printf 가"))
        answers.cancel()
        let results = sessions.map { multi.results[$0.id] }
        #expect(results[0]?.output.hasSuffix("eab080\n가") == true && results[1]?.output.hasSuffix("b0a1\n가") == true)
        #expect(results[2]?.text == T("미실행", "not started") && results[2]?.output.contains("ISO-8859-1") == true)
        await workspace.closeAll()
    }
}
