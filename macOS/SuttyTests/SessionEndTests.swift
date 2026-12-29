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

    private func shell(_ server: SSHServer, _ encoding: TerminalEncoding = .utf8) async throws -> (TerminalSession, Workspace) {
        let workspace = Workspace(), session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
        session.encoding = encoding
        try await session.connect(Answers().make())
        return (session, workspace)
    }

    /// A tab that the user left closes. One whose shell was killed stays, also right after Return.
    @Test func onlyALogoutEndsAnSSHTab() async throws {
        let server = try SSHServer()
        for (typed, isLogout) in [("exit 3\r", true), ("kill -9 $$\r", false)] {
            let (session, workspace) = try await shell(server)
            var hasEnded = false
            session.onEnded = { hasEnded = true }
            session.type(typed)
            try await eventually("the shell ends") { session.state != .open && session.ssh?.state == .disconnected }
            #expect(isDisconnected(session) != isLogout && (session.state == .closed) == isLogout, "\(typed)")
            try await Task.sleep(for: .milliseconds(100))
            #expect(hasEnded == isLogout, "\(typed)")
            await workspace.closeAll()
        }
    }

    /// As with TMOUT: the shell ends in good order, and nobody typed anything.
    @Test(arguments: [false, true]) func aShellThatEndsByItselfStaysUnlessSomeoneWaits(_ hasCaller: Bool) async throws {
        let (session, workspace) = try await shell(SSHServer(extra: "ForceCommand echo last-words; sleep 0.3"))
        var hasEnded = false
        session.onEnded = { hasEnded = true }
        session.hasCaller = hasCaller
        try await eventually("the shell ends") { session.state != .open && session.ssh?.state == .disconnected }
        try await Task.sleep(for: .milliseconds(100))
        #expect(isDisconnected(session) != hasCaller && hasEnded == hasCaller)
        #expect(session.view.visibleText.contains("last-words"))
        await workspace.closeAll()
    }

    @Test func onlyALogoutEndsATelnetTab() async throws {
        let server = try PlainServer()
        for typed in ["exit\r", "exit", ""] {
            let session = TerminalSession(.telnet(server.endpoint))
            var hasEnded = false
            session.onEnded = { hasEnded = true }
            session.start()
            try await eventually("the connection opens") { session.state == .open && server.count == 1 && session.view.visibleText.contains("ready") }
            session.type(typed)
            server.hangUp()
            try await eventually("the connection ends") { session.state != .open }
            try await Task.sleep(for: .milliseconds(100))
            #expect(hasEnded == typed.hasSuffix("\r") && isDisconnected(session) != hasEnded, "\(typed)")
            #expect(session.view.visibleText.contains("ready"))
            await session.close()
        }
        // One that never opened has failed.
        let refused = TerminalSession(.telnet(try #require(Endpoint(host: "127.0.0.1", port: SSHServer.freePort()))))
        refused.start()
        try await eventually("the connection is refused") { if case .failed = refused.state { true } else { false } }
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
        let server = try SSHServer(), workspace = Workspace(), multi = MultiCommand(workspace)
        var sessions: [TerminalSession] = []
        for encoding in [TerminalEncoding.utf8, .eucKR, .latin1] {
            let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
            session.encoding = encoding
            try await session.connect(Answers().make())
            sessions.append(session)
        }
        multi.selectPage()
        let answers = Task {
            while !Task.isCancelled {
                if DialogCenter.shared.current != nil { DialogCenter.shared.reply(.primary) }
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
