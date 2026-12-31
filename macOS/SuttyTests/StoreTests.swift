import Foundation
import Testing
@testable import Sutty

/// A database of its own for each test.
private final class Store {
    let folder = FileManager.default.temporaryDirectory.appendingPathComponent("sutty-store-\(UUID().uuidString)")
    let database: Database
    let hosts: HostStore
    init() throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        database = Database(file: folder.appendingPathComponent("test.db"))
        hosts = HostStore(database: database)
    }
    deinit { try? FileManager.default.removeItem(at: folder) }

    static func host(_ name: String = "Web", _ change: (inout HostProfile) -> Void = { _ in }) -> HostProfile {
        var host = HostProfile()
        (host.displayName, host.host, host.username) = (name, "\(name.lowercased()).example.test", "demo")
        change(&host)
        return host
    }
}

struct HostStoreTests {
    @Test func savesFindsAndOrganizes() throws {
        let store = try Store()
        let web = try store.hosts.save(Store.host("Web") { $0.tags = ["Prod", "prod", "edge"]; $0.groupName = "Seoul"; $0.environment = .production })
        let database = try store.hosts.save(Store.host("DB_1") { $0.port = 2222; $0.isFavorite = true })
        #expect(try store.hosts.host(web.id)?.tags == ["Prod", "edge"], "Tags differ by more than case")
        #expect(try store.hosts.all().map(\.id) == [database.id, web.id], "Favorites come first")
        #expect(try store.hosts.all("seoul").map(\.id) == [web.id])
        #expect(try store.hosts.all("DB_").map(\.id) == [database.id])
        #expect(try store.hosts.all("D__1").isEmpty, "Wildcards of the database are plain text")

        #expect(try store.hosts.organize(web, name: "Front", group: "Busan", tags: ["a"], environment: .staging))
        #expect(try !store.hosts.organize(web, name: "Late", group: "", tags: [], environment: .staging), "It was read before the last change")
        let changed = try #require(try store.hosts.host(web.id))
        #expect(changed.displayName == "Front" && changed.groupName == "Busan" && changed.host == web.host)

        var secret = changed
        secret.credentialID = "a1"
        try store.hosts.save(secret, id: web.id)
        let copy = try store.hosts.duplicate(web.id, name: "Copy")
        #expect(copy.id != web.id && copy.credentialID == nil, "A copy does not share the saved password")
        #expect(try store.hosts.delete(copy.id) && !store.hosts.delete(copy.id))
        #expect(try store.hosts.save(Store.host("Odd") { $0.port = 0 }).port == 22)
        #expect(throws: (any Error).self) { try store.hosts.save(Store.host("Bad") { $0.host = "" }) }
    }

    /// A saved password for a proxy or a bastion stays with it. Nothing typed keeps what is stored, but not for another way there.
    @Test func aRoutePasswordStaysWithItsServer() throws {
        let store = try Store(), vault = CredentialVault(service: "sutty.test.\(UUID().uuidString)")
        defer { try? vault.deleteAll() }
        var host = Store.host("Behind") { $0.route = HostRoute(.socks5); ($0.route.host, $0.route.port, $0.route.username) = ("proxy", 1080, "me") }
        var saved = try store.hosts.save(host, id: nil, secret: CredentialSecret(password: "main", routePassword: "route"), in: vault)
        host.displayName = "Renamed"
        saved = try store.hosts.save(host, id: saved.id, secret: CredentialSecret(), in: vault)
        #expect(try saved.credentialID.flatMap(vault.read)?.routePassword == "route")
        host.route.host = "other"
        saved = try store.hosts.save(host, id: saved.id, secret: CredentialSecret(), in: vault)
        #expect(try saved.credentialID.flatMap(vault.read) == CredentialSecret(password: "main"))
        #expect(try vault.ids().count == 1)
    }

    @Test func aTelnetHostHasNoSignIn() throws {
        let store = try Store()
        let saved = try store.hosts.save(Store.host("Switch") {
            ($0.launchKind, $0.port, $0.authMethod, $0.privateKeyPath, $0.credentialID) = (HostProfile.telnetKind, 2323, .key, "/k", "a1")
            $0.tunnels = [HostTunnel(.dynamic, bindPort: 1080)]
        })
        #expect(saved.isTelnet && !saved.isCommand && saved.port == 2323 && saved.credentialID == nil && saved.privateKeyPath.isEmpty && saved.tunnels.isEmpty)
        #expect(!saved.canBeBastion)
        #expect(try store.hosts.organize(saved, name: "Core", group: "", tags: ["prod"], environment: .production))
        #expect(throws: (any Error).self) { try Sharing.export(hosts: [saved], commands: []) }
    }

    @Test func personalRoutes() throws {
        let store = try Store()
        let gateway = try store.hosts.save(Store.host("Gate")), web = try store.hosts.save(Store.host("Web"))
        #expect(try store.hosts.personalRoute(web.id) == .profile)
        try store.hosts.setPersonalRoute(.bastion(gateway.id), for: web)
        #expect(try store.hosts.personalRoute(web.id) == .bastion(gateway.id))
        try store.hosts.setPersonalRoute(.direct, for: web)
        #expect(try store.hosts.personalRoute(web.id) == .direct)
        #expect(throws: (any Error).self) { try store.hosts.setPersonalRoute(.bastion(web.id), for: web) }
        let strict = try store.hosts.save(Store.host("Strict") { $0.route = HostRoute(.socks5); $0.route.host = "proxy"; $0.route.port = 1080; $0.route.disableDirect = true })
        #expect(throws: (any Error).self) { try store.hosts.setPersonalRoute(.direct, for: strict) }
        try store.hosts.setPersonalRoute(.profile, for: web)
        #expect(try store.hosts.personalRoute(web.id) == .profile)
    }

    @MainActor @Test func cardsShowTheServerInPlainText() throws {
        let store = try Store()
        let web = try store.hosts.save(Store.host("Web") { $0.port = 2222 })
        let history = HistoryStore(database: store.database)
        try history.append(HistoryEntry(alias: "Web", host: "web.example.test", username: "demo", port: 2222, outcome: .success))
        let list = HostList(hosts: store.hosts, history: history, launcher: LauncherStore(database: store.database))
        #expect(list.saved.map(\.label) == ["web.example.test"] && list.recent.map(\.label) == ["web.example.test"])
        #expect(list.recent.first?.host?.id == web.id && list.saved.first?.matches("DEMO") == true)
        #expect(web.bastionTitle == "Web (demo@web.example.test:2222)")
        #expect(HostCard.age(.now.addingTimeInterval(-20 * 86_400)) == T("20일 전", "20d ago"))
        #expect(HostCard.age(Date(timeIntervalSince1970: 1_700_000_000)).hasPrefix("2023-11-1"))
    }

    /// The list view adds the account and the port, and the group and the environment after the last connection (R26).
    @MainActor @Test func linesShowTheAccountThePortAndTheGroup() throws {
        let store = try Store()
        let web = try store.hosts.save(Store.host("Web") { $0.port = 2222; $0.tags = ["edge"]; $0.groupName = "Seoul"; $0.environment = .production })
        _ = try store.hosts.save(Store.host("Plain"))
        _ = try store.hosts.save(Store.host("Old") { ($0.launchKind, $0.port) = (HostProfile.telnetKind, 2323) })
        let history = HistoryStore(database: store.database)
        try history.append(HistoryEntry(alias: "Web", host: "web.example.test", username: "demo", port: 2222, tags: ["edge"], outcome: .success))
        let list = HostList(hosts: store.hosts, history: history, launcher: LauncherStore(database: store.database))
        func saved(_ name: String) throws -> HostList.Item { try #require(list.saved.first { $0.alias == name }) }

        let card = try saved("Web"), place = "Seoul · " + HostEnvironment.production.title
        #expect(card.label == "web.example.test" && card.fullLabel == "demo@web.example.test:2222" && card.shownTags == ["edge"])
        #expect(card.detail() == HostCard.age(card.lastConnected) + " · " + place)
        #expect(try !saved("Plain").detail().contains("·"), "Nothing stands for a group or an environment that is not set")
        #expect(try saved("Old").fullLabel == saved("Old").label, "Telnet has no account")

        let visit = try #require(list.recent.first)
        #expect(visit.host?.id == web.id && visit.fullLabel == "demo@web.example.test:2222" && visit.detail().hasSuffix(place))
        #expect(visit.shownTags.isEmpty, "Only saved hosts show tags, so a section of visits keeps no line for them")
    }

    /// A password that the Keychain no longer has is asked for in the form, not sent as empty.
    @MainActor @Test func aMissingPasswordIsNoticed() throws {
        let store = try Store()
        let web = try store.hosts.save(Store.host("Web") { $0.credentialID = "gone" }), plain = try store.hosts.save(Store.host("Plain"))
        let vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        #expect(try web.request(route: .profile, hosts: store.hosts, vault: vault).isSecretMissing)
        #expect(try !plain.request(route: .profile, hosts: store.hosts, vault: vault).isSecretMissing)
    }

    /// After an update macOS asks before it gives a secret. The terminals must not wait for the answer.
    @MainActor @Test func secretsAreReadOffTheMainThread() async throws {
        let store = try Store()
        let web = try store.hosts.save(Store.host("Web") { $0.credentialID = "w" }), gate = try store.hosts.save(Store.host("Gate") { $0.credentialID = "g" })
        let request = try await web.request(route: .bastion(gate.id), hosts: store.hosts, read: { id in
            #expect(!Thread.isMainThread)
            return CredentialSecret(password: "secret of \(id)")
        })
        #expect(request.target.login.method == .password("secret of w") && !request.isSecretMissing)
        guard case .jump(let login) = request.target.route else { Issue.record("The bastion is missing"); return }
        #expect(login.method == .password("secret of g"))
    }

    /// The user refused, or an earlier version stored it. What is typed instead is for this connection. The stored one is
    /// neither replaced nor forgotten until the user chooses to save.
    @MainActor @Test func aRefusedSecretIsReplacedOnlyWhenAsked() async throws {
        let store = try Store(), web = try store.hosts.save(Store.host("Web") { $0.credentialID = "old" })
        let request = try await web.request(route: .profile, hosts: store.hosts, read: { _ in throw VaultError(status: -25_293) })
        #expect(request.isSecretMissing)
        let form = ConnectionForm(hosts: store.hosts, settings: SettingsStore(file: store.folder.appendingPathComponent("settings.json")))
        form.fill(request)
        #expect(form.savesHost && !form.remembersSecrets, "Saving is not chosen for the user")
        form.password = "typed again"
        let typed = try form.request()
        #expect(typed.isSecretMissing && !typed.remembersSecrets && typed.credentialID == "old")
        form.remembersSecrets = true
        #expect(try form.request().remembersSecrets, "The user chose to save what was typed")
    }

    /// Two accounts of one server, and one account with two ways there, are never taken for each other.
    @MainActor @Test func aVisitOpensTheRightHost() throws {
        let store = try Store(), history = HistoryStore(database: store.database)
        let dev = try store.hosts.save(Store.host("Web") { $0.username = "dev"; $0.isFavorite = true })
        func recent(_ entry: HistoryEntry) throws -> HostProfile? {
            try history.clear()
            try history.append(entry)
            return HostList(hosts: store.hosts, history: history, launcher: LauncherStore(database: store.database)).recent.first?.host
        }
        func visit(_ user: String, _ id: String? = nil, _ route: HostRoute.Kind? = .direct, required: Bool = false) -> HistoryEntry {
            HistoryEntry(alias: "Web", host: "WEB.example.test", username: user, hostID: id, route: route, requiresRoute: required)
        }
        #expect(try recent(visit("dev"))?.id == dev.id)
        #expect(try recent(visit("Dev")) == nil)
        #expect(try recent(visit("dev", nil, .jump, required: true)) == nil, "The saved host would go straight to the server")
        let second = try store.hosts.save(Store.host("Web") { $0.username = "dev" })
        #expect(try recent(visit("dev")) == nil, "Either could be meant")
        #expect(try recent(visit("dev", second.id))?.id == second.id)
    }

    @Test func anOlderHistoryIsKept() throws {
        let store = try Store(), file = store.folder.appendingPathComponent("old.db")
        do {
            let old = Database(file: file)
            for column in ["host_id", "route_type", "requires_route"] { try old.execute("ALTER TABLE connection_log DROP COLUMN \(column)") }
            try old.run("INSERT INTO connection_log (alias, hostname, connected_at) VALUES ('Old', 'old.example', ?)", [.text(Database.text(.now))])
        }
        let entry = try #require(try HistoryStore(database: Database(file: file)).recent().first)
        #expect(entry.alias == "Old" && entry.route == nil && !entry.requiresRoute)
    }

    @MainActor @Test func theFormKeepsWhatItDoesNotShow() throws {
        let store = try Store()
        let host = try store.hosts.save(Store.host("Web") {
            $0.route = HostRoute(.socks5)
            ($0.route.host, $0.route.port, $0.route.proxyDns, $0.route.disableDirect) = ("proxy", 1080, false, true)
            $0.tags = (1...12).map { "tag\($0)" }
            $0.tunnels = [HostTunnel(.local, bindPort: 8080, destinationHost: "db", destinationPort: 5432), HostTunnel(.dynamic, bindPort: 1081)]
        })
        let vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        let form = ConnectionForm(hosts: store.hosts, vault: vault, settings: SettingsStore(file: store.folder.appendingPathComponent("settings.json")))
        form.fill(try host.request(route: .profile, hosts: store.hosts, vault: vault))
        form.password = host.displayName
        let saved = try store.hosts.save(form.request().profile, id: host.id)
        #expect(saved.tunnels == host.tunnels && saved.tags == host.tags && saved.route == host.route)
        #expect(try form.request().hostID == host.id)
        form.route = .http
        form.removeOtherTunnels()
        let changed = try form.request().profile
        #expect(changed.tunnels.count == 1 && changed.route.proxyDns, "Another route starts with its own defaults")
    }

    /// The form shows a saved host. What is typed over its address, port or user is another server.
    @MainActor @Test(arguments: [\ConnectionForm.host, \.port, \.user])
    func anotherServerGetsNothingOfTheSavedHost(_ field: ReferenceWritableKeyPath<ConnectionForm, String>) throws {
        let store = try Store(), vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        var secret = CredentialSecret()
        secret.password = UUID().uuidString
        let credential = try vault.store(secret)
        defer { try? vault.delete(credential) }
        let host = try store.hosts.save(Store.host("Web") {
            ($0.credentialID, $0.tags) = (credential, ["prod"])
            $0.tunnels = [HostTunnel(.local, bindPort: 8080, destinationHost: "db", destinationPort: 5432), HostTunnel(.dynamic, bindPort: 1081)]
        })
        let form = ConnectionForm(hosts: store.hosts, vault: vault, settings: SettingsStore(file: store.folder.appendingPathComponent("settings.json")))
        form.fill(try host.request(route: .profile, hosts: store.hosts, vault: vault))
        #expect(form.password == secret.password && form.hostID == host.id)
        form[keyPath: field] = field == \ConnectionForm.host ? "other.example" : "2200"
        let request = try form.request()
        #expect(request.hostID == nil && request.credentialID == nil && !request.savesHost && request.tags.isEmpty && request.displayName.isEmpty)
        #expect(request.target.login.method == .password("") && request.target.tunnels.isEmpty)
        #expect(try store.hosts.host(host.id)?.host == host.host)
    }

    /// An imported host can lack its user. Filling that in is no other server.
    @MainActor @Test func aMissingUserIsAddedToTheHost() throws {
        let store = try Store(), vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        let host = try store.hosts.save(Store.host("Web") { $0.username = "" })
        let form = ConnectionForm(hosts: store.hosts, vault: vault, settings: SettingsStore(file: store.folder.appendingPathComponent("settings.json")))
        form.fill(try host.request(route: .profile, hosts: store.hosts, vault: vault))
        for text in ["d", "de", "demo"] { form.user = text }
        #expect(try form.request().hostID == host.id)
    }

    /// A sign-in goes only with the last host that uses it.
    @Test func aSharedCredentialStaysWithItsHosts() throws {
        let store = try Store(), vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        defer { try? vault.deleteAll() }
        var secret = CredentialSecret()
        secret.password = UUID().uuidString
        let used = try vault.store(secret), unused = try vault.store(secret)
        let hosts = try ["One", "Two"].map { name in try store.hosts.save(Store.host(name) { $0.credentialID = used }) }
        for id in try vault.ids() { try store.hosts.discardCredential(id, in: vault) }
        #expect(try vault.ids() == [used] && vault.read(unused) == nil)
        try store.hosts.delete(hosts[0].id)
        try store.hosts.discardCredential(used, in: vault)
        #expect(try vault.read(used) == secret)
        try store.hosts.delete(hosts[1].id)
        try store.hosts.discardCredential(used, in: vault)
        #expect(try vault.ids().isEmpty)
    }

    /// Two windows share one file and one Keychain. While one saves a host, the other cannot take its sign-in for an unused one.
    @Test func aCredentialInUseIsNotDiscardedByAnotherWindow() throws {
        let store = try Store(), other = HostStore(database: Database(file: store.database.file))
        let vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        defer { try? vault.deleteAll() }
        var secret = CredentialSecret()
        secret.password = UUID().uuidString
        #expect(try other.all().isEmpty)
        let isDone = DispatchSemaphore(value: 0)
        let id = try store.database.transaction { () -> String in
            let id = try vault.store(secret)
            // As the reset does with everything that it finds in the Keychain.
            DispatchQueue.global().async {
                try? other.discardCredential(id, in: vault)
                isDone.signal()
            }
            #expect(isDone.wait(timeout: .now() + 0.5) == .timedOut, "It waits for the host")
            try store.hosts.save(Store.host { $0.credentialID = id })
            return id
        }
        #expect(isDone.wait(timeout: .now() + 5) == .success)
        #expect(try vault.read(id) == secret)
    }

    /// Every window replaces or forgets the password of one host, and clears the Keychain as the reset does.
    @Test func windowsThatChangeASignInAtOnceKeepTheLastOne() throws {
        let store = try Store(), file = store.database.file, host = try store.hosts.save(Store.host())
        let vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        defer { try? vault.deleteAll() }
        let isWhole = Collector<Bool>()
        DispatchQueue.concurrentPerform(iterations: 4) { window in
            let hosts = HostStore(database: Database(file: file))
            for round in 0..<8 {
                var secret = CredentialSecret()
                secret.password = UUID().uuidString
                _ = try? hosts.save(host, id: host.id, secret: (window + round) % 4 == 0 ? nil : secret, in: vault)
                for id in (try? vault.ids()) ?? [] { try? hosts.discardCredential(id, in: vault) }
                // What the host refers to can still be read, whatever the others do.
                if let answer = try? hosts.database.transaction({ try hosts.host(host.id)?.credentialID.map { try vault.read($0) != nil } ?? true }) { isWhole.add(answer) }
            }
        }
        #expect(!isWhole.values.isEmpty && !isWhole.values.contains(false))
        for id in try vault.ids() { try store.hosts.discardCredential(id, in: vault) }
        #expect(try vault.ids() == [store.hosts.host(host.id)?.credentialID].compactMap { $0 })
    }

    @Test func aHostIsSavedWithItsSignIn() throws {
        let store = try Store(), vault = CredentialVault(service: "io.github.yongsoocho.sutty.test.\(UUID().uuidString)")
        defer { try? vault.deleteAll() }
        var secret = CredentialSecret()
        secret.password = UUID().uuidString
        let first = try store.hosts.save(Store.host(), id: nil, secret: secret, in: vault)
        #expect(try vault.read(#require(first.credentialID)) == secret)
        // Nothing new was typed.
        #expect(try store.hosts.save(first, id: first.id, secret: CredentialSecret(), in: vault).credentialID == first.credentialID)
        secret.password = UUID().uuidString
        let second = try store.hosts.save(first, id: first.id, secret: secret, in: vault)
        #expect(try vault.ids() == [#require(second.credentialID)] && second.credentialID != first.credentialID)
        // A host that cannot be saved leaves no sign-in behind and keeps the old one.
        #expect(throws: (any Error).self) { try store.hosts.save(Store.host { $0.host = "" }, id: first.id, secret: secret, in: vault) }
        #expect(try vault.ids() == [#require(second.credentialID)] && store.hosts.host(first.id)?.credentialID == second.credentialID)
        #expect(try store.hosts.save(second, id: first.id, secret: nil, in: vault).credentialID == nil && vault.ids().isEmpty)
    }

    @MainActor @Test func aHostSavedLaterCanBeReconnected() throws {
        let store = try Store()
        let session = SSHSession(try store.hosts.save(Store.host()).request(route: .profile, hosts: store.hosts, vault: .hosts))
        let saved = try store.hosts.save(Store.host() { $0.credentialID = "new" })
        session.saved(as: saved)
        func now() throws -> SSHRequest { try #require(try store.hosts.host(saved.id)).request(route: .profile, hosts: store.hosts, vault: .hosts) }
        #expect(session.request.isSameTarget(try now()))
        var other = saved
        other.credentialID = "changed-elsewhere"
        try store.hosts.save(other, id: saved.id)
        #expect(!session.request.isSameTarget(try now()))
    }

    @MainActor @Test func aTabKeepsNoSecrets() throws {
        let endpoint = try #require(Endpoint(host: "web.example.test", port: 22))
        let (first, second) = (UUID().uuidString, UUID().uuidString)
        let login = SSHLogin(endpoint: endpoint, user: "demo", method: .password(first))
        for route in [SSHRoute.jump(SSHLogin(endpoint: endpoint, user: "gate", method: .key(path: "/k", passphrase: second))),
                      .http(ProxyServer(host: "proxy", port: 8080, user: "p", password: second))] {
            let session = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: login, route: route))))
            #expect(!"\(session.kind)".contains(first) && !"\(session.kind)".contains(second))
            #expect("\(session.ssh!.request)".contains(first) && "\(session.ssh!.request)".contains(second), "The sign-in still needs them")
        }
    }

    @Test func aTestHostHasItsOwnFolder() {
        let user = AppFolder.location([:]).path
        #expect(user.hasSuffix("/Application Support/Sutty"))
        #expect(!AppFolder.location(["XCTestConfigurationFilePath": ""]).path.hasPrefix(user))
        #expect(AppFolder.location(["XCTestBundlePath": "x", "SUTTY_DATA": "/tmp/own"]).path == "/tmp/own")
        #expect(!AppFolder.url.path.hasPrefix(user), "These tests must not touch the user's files")
    }

    @Test func historyHoldsNoSurprises() throws {
        let history = HistoryStore(database: try Store().database)
        try history.append(HistoryEntry(alias: "Web", host: " web.example ", username: "demo", authMethod: .password, privateKeyPath: "/k", outcome: .failed, errorCode: "secret here!"))
        try history.append(HistoryEntry(alias: "Old", host: "old.example", date: .now.addingTimeInterval(-40 * 86_400), outcome: .success, milliseconds: 12))
        var entries = try history.recent()
        #expect(entries.map(\.alias) == ["Web", "Old"])
        #expect(entries[0].errorCode == "SSH.CONNECT.FAILED" && entries[0].privateKeyPath.isEmpty && entries[0].host == "web.example")
        try history.purge(olderThanDays: 30)
        entries = try history.recent()
        #expect(entries.map(\.alias) == ["Web"])
        try history.clear()
        #expect(try history.recent().isEmpty)
    }

    @Test func oneLineCommands() throws {
        let command = try LaunchCommand("ssh  -p 2222 demo@web.example.test")
        #expect(command.kind == .ssh && command.text == "ssh -p 2222 demo@web.example.test")
        for bad in ["ssh a; rm -rf x", "ls | cat", "echo $(id)", "a > b", "sh \"unfinished", "ssh web.example.test id", "multipass connect", ""] {
            #expect(throws: (any Error).self, "\(bad)") { try LaunchCommand(bad) }
        }
        let store = try Store()
        let first = try store.hosts.saveFavorite(command), again = try store.hosts.saveFavorite(command, name: "Jump")
        #expect(first.id == again.id && again.displayName == "Jump" && again.isCommand && again.isFavorite)
        let recent = LauncherStore(database: store.database)
        for _ in 0..<2 { try recent.record(command) }
        #expect(try recent.recent().map(\.command) == [command.text, command.text], "Every start is one line of the history")
    }
}

struct SharingTests {
    @Test func aRoundTripKeepsDefinitionsAndDropsSecrets() throws {
        let source = try Store()
        let host = try source.hosts.save(Store.host("Web") {
            $0.authMethod = .key; $0.privateKeyPath = "/Users/demo/secret-key"; $0.credentialID = "c1"; $0.isFavorite = true; $0.tags = ["edge"]
            $0.tunnels = [HostTunnel(.local, bindPort: 8080, destinationHost: "db", destinationPort: 5432)]
        })
        let library = CommandLibrary(database: source.database)
        try library.add(name: "Disk", text: "df -h $1")
        let json = try Sharing.export(hosts: [host], commands: library.saved())
        for hidden in ["secret-key", "c1\"", "avorite", "privateKey", "credential"] { #expect(!json.contains(hidden), "\(hidden)") }

        let target = try Store()
        let sharing = Sharing(hosts: target.hosts, commands: CommandLibrary(database: target.database))
        var preview = try sharing.preview(json: Data(json.utf8))
        #expect(preview.hosts.map(\.kind) == [.add] && preview.commands.map(\.kind) == [.add])
        #expect(sharing.apply(preview) == .init(skipped: 2), "Nothing is written without a choice")
        preview.hosts[0].choice = .add
        preview.commands[0].choice = .add
        #expect(sharing.apply(preview) == .init(added: 2))
        let saved = try #require(try target.hosts.all().first)
        #expect(saved.displayName == "Web" && saved.tunnels == host.tunnels && saved.privateKeyPath.isEmpty && !saved.isFavorite && saved.tags == ["edge"])
        #expect(try sharing.preview(json: Data(json.utf8)).commands.map(\.kind) == [.duplicate])
    }

    /// An OpenSSH file says nothing about the environment, so an update must not take the production mark away.
    @Test func anUpdateFromAnotherProgramKeepsHowAHostIsFiled() throws {
        let store = try Store(), sharing = Sharing(hosts: store.hosts, commands: CommandLibrary(database: store.database))
        let host = try store.hosts.save(Store.host("Web") { $0.environment = .production; $0.tags = ["edge"]; $0.groupName = "Seoul" })
        var preview = try sharing.preview(HostImport(hosts: [Store.host("Web") { $0.authMethod = .agent; $0.tags = ["imported"]; $0.groupName = "OpenSSH import" }]))
        preview.hosts[0].choice = .update
        #expect(sharing.apply(preview) == .init(updated: 1))
        let updated = try #require(try store.hosts.host(host.id))
        #expect(updated.authMethod == .agent && updated.environment == .production && updated.tags == ["edge"] && updated.groupName == "Seoul")
    }

    /// The key path stays at home, so the form has to ask for the one of this Mac.
    @MainActor @Test func aSharedHostAsksForTheKeyOfThisMac() throws {
        let source = try Store(), target = try Store()
        let json = try Sharing.export(hosts: [source.hosts.save(Store.host { $0.authMethod = .key; $0.privateKeyPath = "/k" })], commands: [])
        let sharing = Sharing(hosts: target.hosts, commands: CommandLibrary(database: target.database))
        var preview = try sharing.preview(json: Data(json.utf8))
        preview.hosts[0].choice = .add
        _ = sharing.apply(preview)
        let host = try #require(try target.hosts.all().first)
        let request = try host.request(route: .profile, hosts: target.hosts, vault: .hosts)
        #expect(request.isLoginIncomplete && !request.isSecretMissing)
        let form = ConnectionForm(hosts: target.hosts, settings: SettingsStore(file: target.folder.appendingPathComponent("settings.json")))
        form.fill(request)
        #expect(form.focus == .keyPath)
        #expect(throws: ConnectionForm.Problem.self) { try form.request() }
        form.keyPath = "/Users/me/key"
        let saved = try target.hosts.save(form.request().profile, id: host.id)
        #expect(try !saved.request(route: .profile, hosts: target.hosts, vault: .hosts).isLoginIncomplete)
    }

    @Test func refusesWhatItCannotShow() throws {
        let store = try Store()
        let sharing = Sharing(hosts: store.hosts, commands: CommandLibrary(database: store.database))
        for json in [#"{"schemaVersion":2,"hosts":[],"commands":[]}"#, #"{"schemaVersion":1,"hosts":[],"commands":[],"x":1}"#,
                     #"{"schemaVersion":1,"hosts":[{"id":"a","host":"h","password":"x"}],"commands":[]}"#, "[]", "{"] {
            #expect(throws: (any Error).self, "\(json)") { try sharing.preview(json: Data(json.utf8)) }
        }
        let odd = try sharing.preview(json: Data(#"{"schemaVersion":1,"hosts":[{"id":"a","displayName":"A","host":"h","username":"u","authMethod":"Magic","route":{"type":"Direct"},"tunnels":[]}],"commands":[]}"#.utf8))
        #expect(odd.hosts.map(\.kind) == [.invalid])
    }

    @Test func openSSHFiles() {
        let batch = HostImport.openSSH("""
        Host web db
            HostName %h.example.test
            User demo
        Host db
            Port 2222
            ProxyJump gate@jump.example.test:2200
        Host inner
            ProxyJump db
        Host *.lab
            User lab
        Match user root
            Port 1
        Host *
            LocalForward 8080 localhost:80
            ForwardAgent yes
        """)
        #expect(batch.hosts.map(\.displayName) == ["web", "db", "inner"])
        #expect(batch.hosts.map(\.port) == [22, 2222, 22])
        #expect(batch.hosts.map(\.host) == ["web.example.test", "db.example.test", "inner"])
        #expect(batch.hosts.map(\.username) == ["demo", "demo", NSUserName()], "As ssh does without a user")
        let jump = batch.hosts[2].route
        #expect(jump.host == "db.example.test" && jump.port == 2222 && jump.username == "demo", "The bastion is a Host of the same file")
        #expect(batch.hosts[1].route.kind == .jump && batch.hosts[1].route.host == "jump.example.test" && batch.hosts[1].route.port == 2200)
        #expect(batch.hosts[0].tunnels.count == 1)
        #expect(batch.warnings.contains { $0.contains("Match") } && batch.warnings.contains { $0.contains("ForwardAgent") } && batch.warnings.contains { $0.contains("*.lab") })
    }
}

@MainActor
struct SettingsTests {
    @Test func survivesOddFiles() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        defer { try? FileManager.default.removeItem(at: file) }
        try Data(#"{"Theme":"Nord","DefaultSshPort":99999,"TerminalConfirmLongPaste":"yes","Unknown":1}"#.utf8).write(to: file)
        let store = SettingsStore(file: file)
        #expect(store.current.theme == "Glacier Blue")
        #expect((1...65_535).contains(store.current.defaultSshPort) && store.current.terminalConfirmLongPaste)
        store.change { $0.defaultSshPort = 2222 }
        #expect(store.status == .saving)
        #expect(store.save() && store.status == .saved)
        #expect(SettingsStore(file: file).current.defaultSshPort == 2222)
        #expect(store.reset() && SettingsStore(file: file).current == AppSettings().normalized)
        #expect(try FileManager.default.attributesOfItem(atPath: file.path)[.posixPermissions] as? Int == 0o600)
        try Data("{ damaged".utf8).write(to: file)
        #expect(SettingsStore(file: file).current == AppSettings().normalized)
        let blocked = SettingsStore(file: URL(fileURLWithPath: "/System/x/settings.json"))
        #expect(!blocked.save())
    }

    /// Two Sutty processes share the file. Each one writes what it changed and keeps what the other saved.
    @Test func keepsWhatAnotherSuttySaved() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        defer { for path in [file.path, file.path + ".lock"] { try? FileManager.default.removeItem(atPath: path) } }
        let first = SettingsStore(file: file), second = SettingsStore(file: file)
        first.change { $0.terminalFontSize = 20 }
        #expect(first.save())
        second.change { $0.defaultSshPort = 2222 }
        #expect(second.save())
        #expect(second.current.terminalFontSize == 20, "It shows what the file now holds")
        let saved = SettingsStore(file: file).current
        #expect(saved.terminalFontSize == 20 && saved.defaultSshPort == 2222)

        // Both changed the same value: the later save stays.
        first.change { $0.defaultSshPort = 2200 }
        #expect(first.save() && SettingsStore(file: file).current.defaultSshPort == 2200)
        // A save without a change of its own, as at quit, brings nothing back.
        #expect(second.save() && SettingsStore(file: file).current.defaultSshPort == 2200)
        #expect(second.current.defaultSshPort == 2200 && second.current.terminalFontSize == 20)
    }

    /// Another process that holds the lock and is stuck must not stop the window or the quitting of this one.
    @Test func doesNotWaitForALockThatStays() async throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        defer { for path in [file.path, file.path + ".lock"] { try? FileManager.default.removeItem(atPath: path) } }
        let store = SettingsStore(file: file)
        store.change { $0.defaultSshPort = 2222 }
        #expect(store.save())
        let original = try Data(contentsOf: file)

        let holder = try LockHolder(file)
        store.change { $0.terminalFontSize = 20 }
        let began = ContinuousClock.now
        #expect(!store.save() && store.status == .failed(isDenied: false))
        #expect(ContinuousClock.now - began < .seconds(1))
        #expect(try Data(contentsOf: file) == original)
        #expect(store.current.terminalFontSize == 20, "The change is kept until it can be saved")

        // The other one saves and lets go. The change here then follows without anyone asking.
        try Data(#"{"DefaultSshPort":2200}"#.utf8).write(to: file, options: .atomic)
        holder.release()
        for _ in 0..<100 where store.status != .saved { try await Task.sleep(for: .milliseconds(50)) }
        let saved = SettingsStore(file: file).current
        #expect(saved.terminalFontSize == 20 && saved.defaultSshPort == 2200)
    }

    /// A settings file that cannot be read may be sound, so the defaults never replace it.
    @Test func leavesAFileItCouldNotRead() throws {
        // The superuser reads every file.
        guard getuid() != 0 else { return }
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        defer { for path in [file.path, file.path + ".lock"] { try? FileManager.default.removeItem(atPath: path) } }
        let text = #"{"DefaultSshPort":2222}"#
        try Data(text.utf8).write(to: file)
        try FileManager.default.setAttributes([.posixPermissions: 0o000], ofItemAtPath: file.path)
        let store = SettingsStore(file: file)
        #expect(store.isUnread && store.current == AppSettings().normalized)
        #expect(store.status == .failed(isDenied: true), "The settings page says so at once")
        store.change { $0.terminalFontSize = 20 }
        #expect(store.status == .failed(isDenied: true), "The failure stays on show until the changes are saved (R27 P03)")
        #expect(!store.save() && store.status == .failed(isDenied: true))
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        #expect(try String(contentsOf: file, encoding: .utf8) == text)

        // Once it can be read, the next save takes it in and adds only what was changed here.
        #expect(store.save() && !store.isUnread && store.status == .saved)
        #expect(store.current.defaultSshPort == 2222 && store.current.terminalFontSize == 20)
        let saved = SettingsStore(file: file).current
        #expect(saved.defaultSshPort == 2222 && saved.terminalFontSize == 20)

        // Resetting is the user's own decision to replace a file that still cannot be read.
        try FileManager.default.setAttributes([.posixPermissions: 0o000], ofItemAtPath: file.path)
        let other = SettingsStore(file: file)
        #expect(other.isUnread && other.reset() && !other.isUnread)
        #expect(SettingsStore(file: file).current == AppSettings().normalized)
        // A file that is not there is not one that could not be read.
        try FileManager.default.removeItem(at: file)
        let fresh = SettingsStore(file: file)
        #expect(!fresh.isUnread && fresh.save())
    }

    /// A damaged file gives the defaults. The next change replaces it, but what it held is kept beside it.
    @Test func keepsWhatADamagedFileHeld() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString), file = folder.appendingPathComponent("settings.json")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: false)
        defer { try? FileManager.default.removeItem(at: folder) }
        let broken = Data(#"{"DefaultSshPort":2222,"Them"#.utf8)
        try broken.write(to: file)
        let store = SettingsStore(file: file)
        #expect(store.current == AppSettings().normalized && store.damaged == nil)
        store.change { $0.terminalFontSize = 20 }
        #expect(try store.save() && Data(contentsOf: #require(store.damaged)) == broken)
        #expect(SettingsStore(file: file).current.terminalFontSize == 20)
    }

    /// The window stays when its last tab closes, unless the user chose otherwise and no tab is on its way.
    @Test func quittingWithTheLastTabIsAChoice() throws {
        #expect(!AppSettings().closeApplicationWithLastSession)
        #expect(AppSettings.read(Data("{}".utf8))?.closeApplicationWithLastSession == false, "A file from before the setting")
        var settings = AppSettings()
        settings.closeApplicationWithLastSession = true
        let data = try AppSettings.encoder.encode(settings)
        let saved = try JSONSerialization.jsonObject(with: data) as? [String: Any]
        #expect(saved?["CloseApplicationWithLastSession"] as? Bool == true, "The name Sutty for Windows writes")
        #expect(AppSettings.read(data)?.closeApplicationWithLastSession == true)
        #expect(AppModel.quitsWithLastTab(isEnabled: true, incoming: 0))
        #expect(!AppModel.quitsWithLastTab(isEnabled: false, incoming: 0))
        #expect(!AppModel.quitsWithLastTab(isEnabled: true, incoming: 1))
    }

    /// Cards or lines on the hosts page is a choice that stays (R26). Cards are the default, also for a file from before the choice.
    @Test func theViewOfTheHostsIsKept() throws {
        #expect(!AppSettings().hostListAsRows)
        #expect(AppSettings.read(Data("{}".utf8))?.hostListAsRows == false, "A file from before the setting")
        var settings = AppSettings()
        settings.hostListAsRows = true
        let data = try AppSettings.encoder.encode(settings)
        let saved = try JSONSerialization.jsonObject(with: data) as? [String: Any]
        #expect(saved?["HostListAsRows"] as? Bool == true, "The name Sutty for Windows writes")
        #expect(AppSettings.read(data)?.hostListAsRows == true)
    }

    @Test func paneShortcuts() {
        #expect(PaneShortcut("Cmd+Shift+D")?.description == "Cmd+Shift+D" && PaneShortcut.display("Cmd+Option+J") == "⌥⌘J")
        for text in ["D", "Ctrl+D", "Cmd+C", "Cmd+Q", "Cmd+", "Cmd+Cmd+D", "Cmd+DD", "Cmd+1", ""] { #expect(PaneShortcut(text) == nil, "\(text)") }
        for text in [PaneShortcut.defaultSplit, PaneShortcut.defaultSplitDown, PaneShortcut.defaultMerge] { #expect(PaneShortcut(text) != nil) }
    }
}

struct SupportTests {
    /// macOS knows only the number of a test build. Sutty says all of its name.
    @Test func aTestBuildSaysSo() {
        #expect(AppInfo.name("1.0.0", prerelease: "pre.1") == "1.0.0-pre.1" && AppInfo.name("1.0.0", prerelease: "") == "1.0.0")
        let number = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? ""
        #expect(number.wholeMatch(of: #/\d+\.\d+\.\d+/#) != nil && AppInfo.version.hasPrefix(number) && !AppInfo.version.contains("$"))
    }

    /// The license and the notices open without a network.
    @Test func theAppContainsItsLicenseAndNotices() throws {
        let license = try String(contentsOf: #require(ShippedDocument.license.file), encoding: .utf8)
        let notices = try String(contentsOf: #require(ShippedDocument.notices.file), encoding: .utf8)
        #expect(license.hasPrefix("MIT License") && license.contains("yongsoocho") && notices.contains(license.trimmed))
        #expect(notices.contains("SwiftTerm") && notices.contains("libssh2") && notices.contains("OpenSSL"))
    }

    @Test func eventsKeepTheLastStateOfEachStep() {
        let events = ConnectionEvents(limit: 4)
        let start = Date(timeIntervalSince1970: 1_000)
        events.append("a", .network, .running, at: start)
        events.append("a", .network, .succeeded, at: start.addingTimeInterval(0.25))
        for _ in 0..<6 { events.append("b", .signIn, .running, at: start) }
        #expect(events.events("a").last?.status == .succeeded && events.events("a").last?.milliseconds == 250)
        #expect(events.events("a").count + events.events("b").count == 4)
        events.append("b", .signIn, .failed("SSH.AUTH.REJECTED"), at: start)
        #expect(SupportTarget.failure(in: events.events("b"))?.stage == .signIn)
        events.append("b", .signIn, .succeeded, at: start)
        #expect(SupportTarget.failure(in: events.events("b")) == nil)
    }

    /// The bytes that Sutty 0.7.1 writes for these files.
    @Test func theArchiveKeepsItsBytes() {
        let archive = ZipArchive.data([("report.json", Data("{\"version\":1}\n".utf8)), ("한글.txt", Data("내용".utf8)), ("empty", Data())])
        #expect(archive.count == 322)
        #expect(SupportBundle.hash(archive) == "c97bfaf9d2f7bccd439da9f01bcf5625bbeb7af220afad4cadb95c47099972b2")
    }

    /// The system's own unzip reads the file, and nothing that names a person or a server is in it.
    @Test func theBundleIsAPlainZipWithoutNames() throws {
        let events = ConnectionEvents()
        events.append("c1", .network, .failed("NET.REFUSED"))
        let target = SupportTarget(id: "c1", label: "secret-label", title: "secret-title", endpoint: "secret.example", status: "x", code: "NET.REFUSED",
                                   route: "Direct", method: "Password", events: events.events("c1"))
        let data = try SupportBundle.data(target)
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("bundle.zip")
        try data.write(to: file)
        #expect(try SSHServer.run("/usr/bin/unzip", ["-t", file.path]).contains("No errors detected"))
        let text = try SSHServer.run("/usr/bin/unzip", ["-p", file.path])
        #expect(text.contains("NET.REFUSED") && text.contains("sutty-support-bundle") && text.contains("macOSBuild"))
        #expect(!text.contains("secret") && !text.contains(NSUserName()) && !text.contains(ProcessInfo.processInfo.hostName))
    }
}

/// Another process that holds the lock of a file until it is told to let go.
final class LockHolder {
    private let process = Process()

    init(_ file: URL) throws {
        let ready = Pipe()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/perl")
        process.arguments = ["-e", "use Fcntl ':flock'; $| = 1; open(F, '>>', $ARGV[0]) or die; flock(F, LOCK_EX) or die; print 'x'; sleep 60", file.path + ".lock"]
        process.standardOutput = ready
        try process.run()
        guard try ready.fileHandleForReading.read(upToCount: 1)?.count == 1 else { throw CocoaError(.fileLocking) }
    }

    deinit { release() }

    func release() {
        guard process.isRunning else { return }
        process.terminate()
        process.waitUntilExit()
    }
}
