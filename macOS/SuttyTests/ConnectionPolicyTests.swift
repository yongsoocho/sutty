import XCTest
@testable import Sutty

final class ConnectionPolicyTests: XCTestCase {
    func testOneServerHasOneIdentity() {
        func text(_ host: String, _ port: Int = 22) -> String? { Endpoint(host: host, port: port)?.description }
        XCTAssertEqual(text(" Server.Example. "), "server.example:22")
        XCTAssertEqual(text("[2001:DB8:0::1]", 2222), "[2001:db8::1]:2222")
        XCTAssertEqual(text("10.0.0.1"), "10.0.0.1:22")
        XCTAssertEqual(text("한글.example"), "xn--bj0bj06e.example:22")
        for host in ["", " ", "a b", "user@host", "host/path", "-option", "127.1", "2130706433", "a:b", "x\ny", "host%25"] {
            XCTAssertNil(text(host), host)
        }
        XCTAssertNil(text("a", 0))
        XCTAssertNil(text("a", 65536))
    }

    func testLinksOnlyFillInTheForm() throws {
        func link(_ text: String) -> ConnectionLink? { URL(string: text).flatMap(ConnectionLink.init) }
        let ssh = try XCTUnwrap(link("ssh://demo@Server.example:2222/"))
        XCTAssertEqual(ssh.endpoint.description, "server.example:2222")
        XCTAssertEqual(ssh.user, "demo")
        XCTAssertEqual(link("telnet://console.example")?.endpoint.port, 23)
        XCTAssertEqual(link("ssh://[::1]")?.endpoint.description, "[::1]:22")
        for text in ["ssh://demo:secret@server.example", "ssh://server.example/etc/passwd", "ssh://server.example?x=1",
                     "ssh://-oProxyCommand=x@server.example", "ssh://demo@-server", "https://server.example", "ssh://"] {
            XCTAssertNil(link(text), text)
        }
    }

    func testTheFormAcceptsPastedAddresses() {
        var login = ConnectionDraft.Login()
        login.host = "demo@server.example:2200"
        login.splitHost()
        XCTAssertEqual([login.user, login.host, login.port], ["demo", "server.example", "2200"])
        login.host = "2001:db8::1"
        login.splitHost()
        XCTAssertEqual(login.host, "2001:db8::1")
        XCTAssertEqual(login.login?.endpoint.description, "[2001:db8::1]:2200")
        login.method = .key
        XCTAssertNil(login.login, "A key needs a file")
    }

    func testPastedTelnetPortIsUsedForTheConnection() {
        var draft = ConnectionDraft()
        draft.service = .telnet
        draft.target.host = "console.example:2323"
        XCTAssertEqual(draft.submittedKind, .telnet(Endpoint(host: "console.example", port: 2323)!))
        draft.target.host = "[::1]:65536"
        XCTAssertNil(draft.submittedKind)
        draft.target.host = "::1"
        draft.telnetPort = "2023"
        XCTAssertEqual(draft.submittedKind, .telnet(Endpoint(host: "::1", port: 2023)!))
    }

    func testSecretsAreDroppedAfterAnAttempt() {
        let endpoint = Endpoint(host: "server.example", port: 22)!
        let target = SSHTarget(login: SSHLogin(endpoint: endpoint, user: "a", method: .password("one")),
                               jump: SSHLogin(endpoint: endpoint, user: "b", method: .key(path: "/k", passphrase: "two")))
        XCTAssertEqual(target.withoutSecrets.login.method, .password(""))
        XCTAssertEqual(target.withoutSecrets.jump?.method, .key(path: "/k", passphrase: ""))
        XCTAssertFalse("\(target.withoutSecrets)".contains("one") || "\(target.withoutSecrets)".contains("two"))
    }

    func testKnownHostsNeverReplaceAKey() throws {
        let hosts = temporaryHosts()
        let endpoint = Endpoint(host: "server.example", port: 22)!
        let one = HostKey(data: Data([0, 0, 0, 11]) + Data("ssh-ed25519".utf8) + Data([1]))
        let two = HostKey(data: Data([0, 0, 0, 11]) + Data("ssh-ed25519".utf8) + Data([2]))
        XCTAssertEqual(one.type, "ssh-ed25519")
        XCTAssertNil(try hosts.key(for: endpoint))
        try hosts.trust(one, for: endpoint)
        try hosts.trust(one, for: endpoint)
        XCTAssertThrowsError(try hosts.trust(two, for: endpoint))
        XCTAssertEqual(try hosts.key(for: endpoint), one)
        XCTAssertNil(try hosts.key(for: Endpoint(host: "server.example", port: 23)!))
        try hosts.remove(endpoint)
        try hosts.trust(two, for: endpoint)
        XCTAssertEqual(try hosts.entries().map(\.key), [two])
    }

    func testTelnetFramingForEverySplit() {
        // Text, a doubled command byte, a zero after a return, options, and a type request.
        let wire: [UInt8] = [65, 255, 255, 13, 0, 66, 255, 251, 1, 255, 253, 24, 255, 253, 31, 255, 251, 99,
                             255, 250, 24, 1, 255, 240, 67]
        let replies: [UInt8] = [255, 253, 1, 255, 251, 24, 255, 251, 31, 255, 250, 31, 0, 80, 0, 25, 255, 240, 255, 254, 99,
                                255, 250, 24, 0] + Array("xterm-256color".utf8) + [255, 240]
        for size in 1...wire.count {
            var telnet = TelnetProtocol(size: TerminalSize(columns: 80, rows: 25))
            var data: [UInt8] = []
            var answers: [UInt8] = []
            for start in stride(from: 0, to: wire.count, by: size) {
                let part = telnet.receive(wire[start..<min(start + size, wire.count)])
                data += part.data
                answers += part.replies
            }
            XCTAssertEqual(data, [65, 255, 13, 66, 67], "\(size)")
            XCTAssertEqual(answers, replies, "\(size)")
        }
    }

    func testTelnetNeverLoopsAndBoundsWhatItKeeps() {
        var telnet = TelnetProtocol(size: TerminalSize(columns: 80, rows: 25))
        XCTAssertEqual(telnet.resize(to: TerminalSize(columns: 81, rows: 25)), [], "Not asked for")
        XCTAssertEqual(telnet.receive([255, 251, 1]).replies, [255, 253, 1])
        XCTAssertEqual(telnet.receive([255, 251, 1]).replies, [], "The same state is answered once")
        _ = telnet.receive([255, 253, 31])
        XCTAssertEqual(telnet.resize(to: TerminalSize(columns: 255, rows: 25)), [255, 250, 31, 0, 255, 255, 0, 25, 255, 240])
        XCTAssertEqual(telnet.resize(to: TerminalSize(columns: 255, rows: 25)), [])
        let long = telnet.receive([255, 250, 24] + [UInt8](repeating: 1, count: 100_000) + [255, 240, 65])
        XCTAssertEqual(long.data, [65])
        XCTAssertEqual(long.replies, [])
        XCTAssertEqual(TelnetProtocol.encode([65, 255, 13, 13, 10]), [65, 255, 255, 13, 0, 13, 10])
    }
}
