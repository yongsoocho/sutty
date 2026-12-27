import Foundation
import Testing
@testable import Sutty

@Suite(.serialized) struct ConnectionPolicyTests {
    @Test func oneServerHasOneIdentity() {
        func text(_ host: String, _ port: Int = 22) -> String? { Endpoint(host: host, port: port)?.description }
        #expect(text(" Server.Example. ") == "server.example:22")
        #expect(text("[2001:DB8:0::1]", 2222) == "[2001:db8::1]:2222")
        #expect(text("10.0.0.1") == "10.0.0.1:22")
        #expect(text("한글.example") == "xn--bj0bj06e.example:22")
        for host in ["", " ", "a b", "user@host", "host/path", "-option", "127.1", "2130706433", "a:b", "x\ny", "host%25"] {
            #expect(text(host) == nil, "\(host)")
        }
        #expect(text("a", 0) == nil)
        #expect(text("a", 65536) == nil)
    }

    @Test func knownHostsNeverReplaceAKey() throws {
        let hosts = KnownHosts(file: FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json"))
        let endpoint = Endpoint(host: "server.example", port: 22)!
        let one = HostKey(data: Data([0, 0, 0, 11]) + Data("ssh-ed25519".utf8) + Data([1]))
        let two = HostKey(data: Data([0, 0, 0, 11]) + Data("ssh-ed25519".utf8) + Data([2]))
        #expect(one.type == "ssh-ed25519")
        #expect(try hosts.key(for: endpoint) == nil)
        try hosts.trust(one, for: endpoint)
        try hosts.trust(one, for: endpoint)
        #expect(throws: (any Error).self) { try hosts.trust(two, for: endpoint) }
        #expect(try hosts.key(for: endpoint) == one)
        #expect(try hosts.key(for: Endpoint(host: "server.example", port: 23)!) == nil)
        try hosts.remove(endpoint)
        try hosts.trust(two, for: endpoint)
        #expect(try hosts.entries().map(\.key) == [two])
    }

    @Test func telnetFramingForEverySplit() {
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
            #expect(data == [65, 255, 13, 66, 67], "\(size)")
            #expect(answers == replies, "\(size)")
        }
    }

    @Test func telnetNeverLoopsAndBoundsWhatItKeeps() {
        var telnet = TelnetProtocol(size: TerminalSize(columns: 80, rows: 25))
        #expect(telnet.resize(to: TerminalSize(columns: 81, rows: 25)) == [], "Not asked for")
        #expect(telnet.receive([255, 251, 1]).replies == [255, 253, 1])
        #expect(telnet.receive([255, 251, 1]).replies == [], "The same state is answered once")
        _ = telnet.receive([255, 253, 31])
        #expect(telnet.resize(to: TerminalSize(columns: 255, rows: 25)) == [255, 250, 31, 0, 255, 255, 0, 25, 255, 240])
        #expect(telnet.resize(to: TerminalSize(columns: 255, rows: 25)) == [])
        let long = telnet.receive([255, 250, 24] + [UInt8](repeating: 1, count: 100_000) + [255, 240, 65])
        #expect(long.data == [65])
        #expect(long.replies == [])
        #expect(TelnetProtocol.encode([65, 255, 13, 13, 10]) == [65, 255, 255, 13, 0, 13, 10])
    }
}
