import Foundation
import Testing
@testable import Sutty

/// The cases of Sutty for Windows. Every name and address is reserved for documentation.
struct LaunchRequestTests {
    private func parse(_ arguments: String...) -> LaunchRequest.Action { LaunchRequest.parse(arguments, folder: "/tmp/work").action }
    private func parse(line: String) -> LaunchRequest.Action { LaunchRequest.parse(line.split(separator: " ").map(String.init), folder: "/tmp/work").action }
    private func server(_ action: LaunchRequest.Action) -> LaunchRequest.Server? { if case .server(let server) = action { server } else { nil } }
    private func isInvalid(_ action: LaunchRequest.Action) -> Bool { if case .invalid = action { true } else { false } }
    private func endpoint(_ host: String, _ port: Int) -> Endpoint { Endpoint(host: host, port: port)! }

    @Test func general() {
        #expect(parse() == .standard)
        #expect(parse("--version") == .version && parse("-V") == .version)
        #expect(parse("--help") == .help && parse("-h") == .help)
        #expect(parse("--host", "saved-host-42") == .savedHost("saved-host-42"))
        #expect(parse("--host=Production API") == .savedHost("Production API"))
        #expect(parse("--host", "telnet://console.example/") == .savedHost("telnet://console.example/"))
        #expect(parse("--host", " ") == .invalid("INVALID_HOST_REFERENCE", 0))
        #expect(isInvalid(parse("--host", "server", "--password", "secret")))
    }

    @Test func servers() {
        #expect(parse(line: "-ssh admin@[2001:db8::1] -P 2222 -t -agent") == .server(.init(endpoint: endpoint("2001:db8::1", 2222), user: "admin", method: .agent)))
        #expect(parse("server") == .server(.init(endpoint: endpoint("server", 22))))
        #expect(parse(line: "-ssh admin@server 2222") == .server(.init(endpoint: endpoint("server", 2222), user: "admin")))
        #expect(parse(line: "server 2222 -l admin") == parse(line: "-ssh admin@server 2222"))
        #expect(parse(line: "-ssh -2 -a -x -C admin@server -P 2222") == parse(line: "-ssh admin@server 2222"))
        #expect(parse(line: "-i /tmp/test.ppk server -l admin -noagent") == .server(.init(endpoint: endpoint("server", 22), user: "admin", method: .key, keyPath: "/tmp/test.ppk")))
        #expect(server(parse("server", "-i", "한 글/test.ppk"))?.keyPath == "/tmp/work/한 글/test.ppk")
        #expect(server(parse("-ssh", "user@server", "-T", "-m", "/tmp/run.sh"))?.commandFile == "/tmp/run.sh")
        #expect(server(parse("server", "23"))?.endpoint.port == 23)
        let pin = "SHA256:" + Data(count: 32).base64EncodedString().dropLast()
        #expect(server(parse("server", "-hostkey", pin))?.requiredHostKey == pin)
        let tunnels = server(parse(line: "-L 8080:web:80 server -R 2022:localhost:22 -D 1080"))?.tunnels
        #expect(tunnels == [HostTunnel(.local, bindPort: 8080, destinationHost: "web", destinationPort: 80),
                            HostTunnel(.remote, bindPort: 2022, destinationHost: "localhost", destinationPort: 22), HostTunnel(.dynamic, bindPort: 1080)])
        #expect(tunnels?.allSatisfy { $0.bindHost == "127.0.0.1" } == true)
    }

    @Test func problems() {
        #expect(parse("server", "-pw", "x") == .invalid("PASSWORD_OPTION", 2))
        #expect(parse("-P", "65536", "server") == .invalid("INVALID_PORT", 2))
        #expect(parse("-P") == .invalid("OPTION_VALUE", 1))
        #expect(parse("-other") == .invalid("UNKNOWN_OPTION", 1))
        #expect(parse("server", "0") == .invalid("INVALID_PORT", 2))
        #expect(parse("-ssh", "server", "65536") == .invalid("INVALID_PORT", 3))
        #expect(parse("server", "port") == .invalid("INVALID_PORT", 2))
        #expect(parse("server", "22", "-P", "2222") == .invalid("DUPLICATE_OPTION", 3))
        #expect(parse("server", "-P", "22", "2222") == .invalid("DUPLICATE_OPTION", 4))
        #expect(parse("server", "22", "2222") == .invalid("DUPLICATE_OPTION", 3))
        #expect(parse("server", "22", "other") == .invalid("EXTRA_ARGUMENT", 3))
        #expect(parse("console.example", "-L", "-telnet") == .invalid("FORWARD", 0))
    }

    @Test(arguments: ["-pw secret server", "-pwfile secret server", "server -P 0", "server -P 65536", "server -P 22 -P 2222", "user@host -l admin",
                      "-ssh -ssh server", "host other", "user:secret@host", "a@b@c", "server -agent -noagent", "server -i //host/key", "-load test other",
                      "-load a @b", "@test -m file", "-load host -P 0", "host -hostkey abc", "host -T", "server -t -m file", "host 22 2222", "host 22 -P 22",
                      "host -P 22 22", "host 0", "host 65536", "host 2222x", "-load test 22", "@test server -P 22", "host -1", "host -A", "host -X",
                      "host -2 -2", "host -N", "host -v", "-D 0 host", "host -L 0.0.0.0:8080:web:80", "host -L 8080:web:80 -D 8080", "host -R 22:host:0",
                      "[foo]", "host:22", "127.1", "-ssh sftp://demo@192.0.2.10", "ftp://host"])
    func rejected(_ line: String) { #expect(isInvalid(parse(line: line))) }

    @Test func profiles() {
        #expect(parse("@Test", "Server") == .profile("Test Server", nil))
        #expect(parse("-load", "Test Server") == .profile("Test Server", nil))
        #expect(parse("@Test", "-P", "2222") == .profile("Test", .init(port: 2222)))
        for option in ["-2", "-a", "-x", "-C"] {
            #expect(isInvalid(parse("@Production", option)) && isInvalid(parse("@Production", "-P", "2222", option)))
            #expect(parse("@Production " + option) == .profile("Production " + option, nil))
            #expect(parse("-load", "Production", option) == .profile("Production", nil))
        }
        #expect(parse("-load", "sftp://name") == .profile("sftp://name", nil))
        for name in ["telnet://console.example", "TELNET://console.example:2323/"] {
            #expect(parse("-load", name) == .profile(name, nil))
            #expect(parse("-load", name, "-P", "2222") == .profile(name, .init(port: 2222)))
            #expect(parse("@Lab", name) == .profile("Lab " + name, nil))
        }
    }

    @Test func files() {
        #expect(parse("sftp://demo@server:2222/한 글%20%ED%95%9C+/") == .server(.init(endpoint: endpoint("server", 2222), user: "demo", mode: .filesOnly, path: "/한 글 한+/")))
        #expect(parse("sftp://[::1]") == .server(.init(endpoint: endpoint("::1", 22), mode: .filesOnly)))
        #expect(server(parse("SFTP://192.0.2.10/var/log/"))?.path == "/var/log/")
        #expect(parse("sftp://u:secret@server") == .invalid("SFTP_LOGIN", 0))
        #expect(parse("sftp://server:0") == .invalid("INVALID_PORT", 0))
        #expect(parse("sftp://192.0.2.10", "-P", "22") == .invalid("SFTP_FORMAT", 0))
        for address in ["u%3Asecret@server", "@host", "host:", "host:65536", "host/%00", "host/%ff", "host/%2e%2e", "host/%", "host/?secret", "2001:db8::1/"] {
            #expect(isInvalid(parse("sftp://" + address)), "\(address)")
        }
    }

    @Test func sshAddresses() {
        #expect(parse("ssh://demo@server:2222/") == .server(.init(endpoint: endpoint("server", 2222), user: "demo")))
        #expect(parse("SSH://server") == .server(.init(endpoint: endpoint("server", 22))))
        for address in ["u:secret@server", "server/path", "server?x", "server#x", "", "-server", "server:0"] { #expect(isInvalid(parse("ssh://" + address)), "\(address)") }
    }

    @Test func telnet() {
        let cases: [(Endpoint, [String])] = [
            (endpoint("console.example", 23), ["-telnet console.example", "telnet://console.example", "TELNET://console.example/", "-telnet telnet://console.example/",
                                              "-telnet console.example 23", "telnet://console.example:23", "-telnet demo@console.example", "-l demo telnet://console.example/"]),
            (endpoint("console.example", 2323), ["-telnet console.example 2323", "-telnet -P 2323 console.example", "-P 2323 -telnet console.example", "console.example -telnet 2323",
                                                "Telnet://console.example:2323", "telnet://console.example -P 2323", "-P 2323 telnet://console.example/"]),
            (endpoint("2001:db8::1", 2323), ["-telnet [2001:db8::1] 2323", "-telnet 2001:db8::1 -P 2323", "telnet://[2001:db8::1]:2323/", "-telnet demo@[2001:db8::1] 2323"]),
        ]
        for (endpoint, lines) in cases { for line in lines { #expect(parse(line: line) == .telnet(endpoint), "\(line)") } }
    }

    @Test(arguments: [
        ("INVALID_PORT", 3, "-telnet console.example 0"), ("INVALID_PORT", 3, "-telnet console.example 23x"), ("INVALID_PORT", 3, "-telnet -P -1 console.example"),
        ("INVALID_PORT", 1, "telnet://console.example:0/"), ("INVALID_PORT", 1, "telnet://console.example:/"), ("INVALID_PORT", 1, "telnet://[2001:db8::1]:/"),
        ("UNKNOWN_OPTION", 3, "-telnet console.example -1"), ("OPTION_VALUE", 2, "-telnet -P"), ("OPTION_VALUE", 3, "-telnet console.example -l"),
        ("OPTION_VALUE", 2, "-telnet -l -P console.example"), ("DUPLICATE_OPTION", 4, "-telnet console.example 23 2323"),
        ("DUPLICATE_OPTION", 5, "-telnet console.example -P 23 2323"), ("DUPLICATE_OPTION", 2, "telnet://console.example:23/ -P 2323"),
        ("DUPLICATE_OPTION", 3, "-P 2323 telnet://console.example:23/"), ("DUPLICATE_OPTION", 2, "-telnet -telnet console.example"),
        ("DUPLICATE_USER", 4, "-telnet -l demo demo@console.example"), ("EXTRA_ARGUMENT", 4, "-telnet console.example 23 other"),
        ("EXTRA_ARGUMENT", 2, "telnet://console.example/ 2323"), ("MISSING_HOST", 0, "-telnet"), ("TELNET_URI", 1, "telnet://demo@console.example/"),
        ("TELNET_URI", 1, "telnet://console.example/path"), ("TELNET_URI", 1, "telnet://console.example//"), ("TELNET_URI", 1, "telnet://console.example?x"),
        ("TELNET_URI", 1, "telnet://console.example:23:23"), ("TELNET_URI", 1, "telnet://2001:db8::1/"), ("TELNET_URI", 1, "telnet://[2001:db8::1]23"),
        ("TELNET_URI", 1, "telnet://console%2Eexample/"), ("INVALID_HOST", 1, "telnet://"), ("INVALID_HOST", 1, "telnet://:23"), ("INVALID_HOST", 1, "telnet://[console.example]"),
        ("INVALID_HOST", 1, "telnet://192.0.2.010/"), ("INVALID_HOST", 1, "telnet://-console.example/"), ("INVALID_HOST", 2, "-telnet console.example:2323"),
        ("INVALID_LOGIN", 0, "-telnet demo:x@console.example"), ("INVALID_HOST", 2, "-telnet a@b@console.example"), ("PASSWORD_OPTION", 3, "-telnet console.example -pw x"),
        ("TELNET_PROFILE", 2, "-telnet -load x"), ("TELNET_PROFILE", 1, "-load x -telnet"), ("TELNET_PROFILE", 1, "@x -telnet"),
        ("UNKNOWN_OPTION", 2, "-telnet -ssh console.example"), ("UNKNOWN_OPTION", 2, "telnet://console.example/ -agent"),
    ] as [(String, Int, String)])
    func rejectedTelnet(_ code: String, _ number: Int, _ line: String) { #expect(parse(line: line) == .invalid(code, number)) }

    @Test func forwarding() {
        #expect(LaunchRequest.parse(["server"]).canForward && LaunchRequest.parse(["--host", "x"]).canForward && LaunchRequest.parse(["telnet://server"]).canForward)
        #expect(!LaunchRequest.parse([]).canForward && !LaunchRequest.parse(["--help"]).canForward && !LaunchRequest.parse(["-x-"]).canForward)
        #expect(!LaunchRequest.parse(["server", "-m", "/tmp/x"]).canForward)
        #expect(LaunchRequest.ownArguments(["-psn_0_1", "-NSDocumentRevisionsDebugMode", "YES", "server", "-ApplePersistenceIgnoreState", "YES", "-P", "22"]) == ["server", "-P", "22"])
    }
}

struct PuttySessionTests {
    private let plain = ["Protocol": "ssh", "HostName": "server.example", "PortNumber": "2222", "UserName": "demo", "ProxyMethod": "0", "TryAgent": "0"]
    private func read(_ changes: [String: String], _ launch: LaunchRequest.Changes? = nil) throws -> PuttySession {
        try PuttySession.read("Lab", plain.merging(changes) { $1 }, launch)
    }

    @Test func values() throws {
        let session = try read([:])
        #expect(session.profile.host == "server.example" && session.profile.port == 2222 && session.profile.username == "demo" && session.profile.authMethod == .password)
        #expect(!session.triesAgentFirst)
        #expect(try read(["TryAgent": "1"]).triesAgentFirst)
        let key = try read(["PublicKeyFile": "/Users/demo/key.ppk", "TryAgent": "1"])
        #expect(key.profile.authMethod == .key && !key.triesAgentFirst)
        let changed = try read(["PublicKeyFile": "/Users/demo/key.ppk"], .init(user: "admin", port: 22, usesAgent: true))
        #expect(changed.profile.authMethod == .agent && changed.profile.username == "admin" && changed.profile.port == 22 && changed.profile.privateKeyPath.isEmpty)
        let proxy = try read(["ProxyMethod": "2", "ProxyHost": "proxy.example", "ProxyPort": "1080", "ProxyDNS": "2"]).profile.route
        #expect(proxy.kind == .socks5 && proxy.host == "proxy.example" && proxy.disableDirect && proxy.proxyDns)
        #expect(try read(["PortForwardings": "L8080=web:80,R2022=localhost:22,D1080="]).profile.tunnels.count == 3)
    }

    @Test(arguments: [["Protocol": "telnet"], ["NoPTY": "1"], ["AgentFwd": "1"], ["X11Forward": "1"], ["RemoteCommand": "id"], ["SSHManualHostKeys": "x"], ["LogHost": "x"],
                      ["LocalPortAcceptAll": "1"], ["ProxyMethod": "5"], ["ProxyMethod": "2", "ProxyHost": "p", "ProxyPort": "1", "ProxyUsername": "x"], ["HostName": ""],
                      ["PortNumber": "0"], ["PortForwardings": "4L80=web:80"], ["PortForwardings": "L80=web:80,D80="], ["UserName": "", "UserNameFromEnvironment": "1"],
                      ["ProxyMethod": "1", "ProxyHost": "p", "ProxyPort": "1080"], ["PublicKeyFile": "key.ppk"]])
    func unsupported(_ values: [String: String]) { #expect(throws: PuttySession.Unsupported.self) { try read(values) } }

    @Test func names() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        try plain.map { "\($0)=\($1)" }.joined(separator: "\n").write(to: folder.appendingPathComponent("My%20Lab"), atomically: true, encoding: .utf8)
        #expect(try PuttySession.find("my lab", nil, folder: folder)?.profile.host == "server.example")
        #expect(try PuttySession.find("My%20Lab", nil, folder: folder) == nil)
        #expect(try PuttySession.find("x", nil, folder: folder.appendingPathComponent("none")) == nil)
    }
}

/// Two processes are two hosts and clients in one process here.
struct LaunchForwardingTests {
    private func withFolder(_ body: (URL) async throws -> Void) async throws {
        let folder = URL(fileURLWithPath: "/tmp/sutty-\(UUID().uuidString.prefix(8))")
        defer { try? FileManager.default.removeItem(at: folder) }
        try await body(folder)
    }

    private func forward(_ arguments: [String], _ folder: URL, _ startHost: @escaping @Sendable () -> Bool = { false }) async -> Int32? {
        await withCheckedContinuation { answer in
            Thread.detachNewThread { answer.resume(returning: LaunchHost.forward(arguments, folder: folder, startHost: startHost)) }
        }
    }

    @Test func result() async throws {
        try await withFolder { folder in
            let host = try #require(LaunchHost(folder: folder))
            #expect(LaunchHost(folder: folder) == nil, "There is one host.")
            #expect(LaunchHost.exists(in: folder))
            host.listen { message, accept in
                #expect(message.folder == FileManager.default.currentDirectoryPath)
                if message.arguments == ["no"] { return (.refused, 0) }
                guard accept() else { return (.refused, 0) }
                try? await Task.sleep(for: .milliseconds(50))
                return (.accepted, Int32(message.arguments.count) + 5)
            }
            #expect(await forward(["server", "한글"], folder) == 7)
            #expect(await forward(["no"], folder) == nil)
            #expect(await forward([String](repeating: "x", count: 65), folder) == nil)
            async let first = forward(["a"], folder), second = forward(["a", "b", "c"], folder)
            #expect(await (first, second) == (6, 8))
            let mode = try FileManager.default.attributesOfItem(atPath: LaunchHost.socketPath(folder))[.posixPermissions] as? Int
            #expect(mode == 0o600)
            host.stop()
            #expect(!LaunchHost.exists(in: folder))
            #expect(await forward(["server"], folder) == nil, "Nobody can start a window.")
        }
    }

    /// The window is closing: the request waits and goes to the next one.
    @Test func closing() async throws {
        try await withFolder { folder in
            let host = try #require(LaunchHost(folder: folder))
            host.listen { _, _ in (.closing, 0) }
            let next = Holder()
            async let code = forward(["server"], folder) {
                guard let host = LaunchHost(folder: folder) else { return false }
                host.listen { _, accept in accept() ? (.accepted, 3) : (.refused, 0) }
                next.host = host
                return true
            }
            try await Task.sleep(for: .milliseconds(300))
            host.stop()
            #expect(await code == 3)
            next.host?.stop()
        }
    }

    private final class Holder: @unchecked Sendable { var host: LaunchHost? }
}

@MainActor
struct LaunchRunTests {
    @Test func lifetime() async {
        let run = LaunchRun()
        #expect(run.exit == .cancelled)
        run.finish(.connection)
        async let result = run.result
        await Task.yield()
        run.complete()
        #expect(await result == .connection)
        #expect(await run.result == .connection)
        #expect(LaunchRun.processExit == .success, "Another process's result is not this one's.")
    }

    @Test func commandFiles() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString).path
        defer { try? FileManager.default.removeItem(atPath: file) }
        func read(_ data: Data) -> String? { FileManager.default.createFile(atPath: file, contents: data); return AppModel.command(in: file) }
        #expect(read(Data("\u{FEFF}echo 한글\r\n\tid\n".utf8)) == "echo 한글\r\n\tid\n")
        #expect(read(Data("  \n".utf8)) == nil && read(Data([0xFF, 0x41])) == nil && read(Data("a\u{1B}b".utf8)) == nil && read(Data("a\u{202E}b".utf8)) == nil)
        #expect(read(Data(repeating: 65, count: 65_536)) != nil && read(Data(repeating: 65, count: 65_537)) == nil)
        #expect(AppModel.command(in: file + ".none") == nil)
    }

    @Test func texts() {
        let (text, exit) = LaunchText.answer(.parse(["server", "0"]))!
        #expect(exit == .invalid && text.hasPrefix("INVALID_PORT") && !text.contains("server 0"))
        #expect(LaunchText.answer(.parse(["--version"]))?.exit == .success && LaunchText.answer(.parse(["server"])) == nil)
    }

    @Test func savedNames() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).db")
        defer { for suffix in ["", "-wal", "-shm"] { try? FileManager.default.removeItem(atPath: file.path + suffix) } }
        let store = HostStore(database: Database(file: file))
        var ids: [String] = []
        for name in ["Web", "API", "api"] {
            var host = HostProfile()
            (host.displayName, host.host, host.username) = (name, "server.example", "demo")
            ids.append(try store.save(host).id)
        }
        #expect(try AppModel.find("web", isNameOnly: true, in: store).host?.displayName == "Web")
        #expect(try AppModel.find(ids[1], isNameOnly: false, in: store).host?.displayName == "API")
        #expect(try AppModel.find(ids[1], isNameOnly: true, in: store).host == nil)
        let twice = try AppModel.find("API", isNameOnly: false, in: store)
        #expect(twice.host == nil && twice.isAmbiguous)
    }
}
