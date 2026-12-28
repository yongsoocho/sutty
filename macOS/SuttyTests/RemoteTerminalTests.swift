import Foundation
import Testing
@testable import Sutty

/// A day of work on a server, the same over SSH and over Telnet: one command after another,
/// output that has to be stopped, and programs that take the whole screen.
@Suite(.serialized, .timeLimit(.minutes(5)))
struct RemoteTerminalTests {
    private let size = TerminalSize(columns: 100, rows: 30)

    @Test func ssh() async throws {
        // New keys after every megabyte, as a strict server wants them on a connection that stays open for days.
        let server = try SSHServer(extra: "RekeyLimit 1M"), output = Collected(limit: 64 * 1024)
        let connection = try await connect(SSHTarget(login: server.login(), keepAliveSeconds: 1), Answers().make())
        connection.watch { _ in }
        let shell = SSHShell(connection, size: size, onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.isOpen }
        shell.write(Array("exec /bin/bash --noprofile --norc\r".utf8))
        // Other commands and their output share the connection meanwhile.
        let others = Task {
            var count = 0
            while !Task.isCancelled {
                guard let result = try? await connection.execute("head -c 1500000 /dev/zero | tr '\\0' x") else { break }
                #expect(result.output.count == 1_500_000)
                count += 1
            }
            return count
        }
        try await work(in: shell, output)
        others.cancel()
        #expect(await others.value > 0)
        #expect(connection.isOpen)
        shell.write(Array("exit 7\r".utf8))
        try await output.wait { $0.end == .exited(7) }
        await connection.close()
    }

    @Test func telnet() async throws {
        let servers = try ScriptedServers(), output = Collected(limit: 64 * 1024)
        defer { servers.stop() }
        let connection = TelnetConnection(Endpoint(host: "127.0.0.1", port: servers.ports.shell)!, size: size,
                                          onOutput: { output.add($0) }, onEvent: { output.event($0) })
        try await output.wait { $0.isOpen }
        try await work(in: connection, output)
        connection.write(Array("exit\r".utf8))
        try await output.wait { $0.end == .exited(nil) }
        await connection.close()
    }

    private func work(in terminal: TerminalBackend, _ output: Collected) async throws {
        // Commands compute what is expected, because the terminal also shows the command.
        func run(_ command: String, _ expected: String) async throws {
            output.forget()
            terminal.write(Array((command + "\r").utf8))
            try await output.wait { $0.text.contains(expected) }
        }
        try await run("echo up-$((10+1)); stty size", "30 100")
        for number in 1...300 { try await run("echo n-$((\(number)*3))-한글", "n-\(number * 3)-한글") }

        terminal.write(Array("yes\r".utf8))
        try await Task.sleep(for: .seconds(1))
        terminal.write([0x03])
        try await run("echo stopped-$((6*6))", "stopped-36")

        terminal.resize(to: TerminalSize(columns: 120, rows: 40))
        try await run("stty size", "40 120")
        for program in FullScreenProgram.installed(tmux: "sutty-remote-\(UUID().uuidString.prefix(8))") {
            try await run(program.command, program.shown)
            try await Task.sleep(for: .milliseconds(500))
            terminal.write(Array(program.quit.utf8))
            try await Task.sleep(for: .milliseconds(1000)) // A leaving program discards early input.
            try await run("echo back-$((4*4))", "back-16")
            print("TESTED: \(type(of: terminal)) \(program.command)")
        }
    }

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
