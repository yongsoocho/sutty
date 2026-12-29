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
}
