import Foundation
import Testing
@testable import Sutty

/// What the terminal of a server has to be told when a shell is asked for.
@Suite(.serialized, .timeLimit(.minutes(1)))
struct RemoteTerminalTests {
    private let size = TerminalSize(columns: 100, rows: 30)

    /// At a plain prompt, as of `read` or a database client, the terminal of the server erases. It has to know
    /// which key does that, and that a syllable is one character.
    @Test(arguments: [0x7F, 0x08] as [UInt8]) func backspaceErasesAWholeSyllableAtAPlainPrompt(_ erase: UInt8) async throws {
        let server = try SSHServer(), output = Collected()
        let connection = try await connect(SSHTarget(login: server.login()), Answers().make())
        connection.watch { _ in }
        let shell = SSHShell(connection, size: size, erase: erase, onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.isOpen }
        shell.write(Array("/bin/sh -c 'echo ready-$((1+1)); read -r line; printf \"got=%s=\\n\" \"$line\"'\r".utf8))
        try await output.wait { $0.text.contains("ready-2") }
        shell.write(Array("가나".utf8) + [erase] + Array("다\r".utf8))
        try await output.wait { $0.text.contains("got=가") }
        try await Task.sleep(for: .milliseconds(200))
        #expect(output.text.contains("got=가다="))
        await connection.close()
    }

    /// A tab of another encoding must not say that its text is UTF-8: the bytes of 가나다 in EUC-KR then count as the rest of
    /// one character, and the second Backspace erases the whole line. Without it each one erases a byte, two of them a syllable.
    @MainActor @Test func backspaceLeavesTheOtherSyllablesOfAnEucKrTab() async throws {
        let server = try SSHServer(), workspace = Workspace()
        let session = workspace.add(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
        session.encoding = .eucKR
        try await session.connect(Answers().make())
        func wait(for text: String) async throws {
            for _ in 0..<200 where !session.view.visibleText.contains(text) { try await Task.sleep(for: .milliseconds(50)) }
        }
        session.type("/bin/sh -c 'echo ready-$((1+1)); head -n 1 | xxd -p; echo over-$((1+1))'\r")
        try await wait(for: "ready-2")
        session.type("가나다\u{7F}\u{7F}\r")
        try await wait(for: "over-2")
        #expect(session.view.visibleText.contains("b0a1b3aa0a"), "가나 is left: \(session.view.visibleText)")
        await workspace.closeAll()
    }
}
