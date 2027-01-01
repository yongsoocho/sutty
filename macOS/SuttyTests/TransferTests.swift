import Foundation
import Testing
@testable import Sutty

@Suite(.timeLimit(.minutes(1)))
struct TransferTests {
    let server: SSHServer
    let remote: String
    let local: URL
    private let files = FileManager.default

    init() throws {
        server = try SSHServer()
        remote = server.folder.appendingPathComponent("remote").path
        local = server.folder.appendingPathComponent("local")
        try files.createDirectory(atPath: remote, withIntermediateDirectories: true)
        try files.createDirectory(at: local, withIntermediateDirectories: true)
    }

    private func engine() async throws -> TransferEngine {
        let connection = try await connect(SSHTarget(login: server.login()), Answers().make())
        connection.watch { _ in }
        return TransferEngine(connection: connection, scope: UUID().uuidString)
    }

    /// Blocks that all differ, so that a part in the wrong place is noticed.
    private func data(_ size: Int, _ seed: UInt8 = 7) -> Data {
        var data = Data(capacity: size + 4_096)
        var block = [UInt8]((0..<4_096).map { UInt8(truncatingIfNeeded: $0 &* 131) &+ seed })
        for number in 0...(size / 4_096) {
            withUnsafeBytes(of: UInt64(number)) { block.replaceSubrange(0..<8, with: $0) }
            data.append(contentsOf: block)
        }
        return data.prefix(size)
    }
    private func write(_ data: Data, _ path: String, modified: Double = 1_600_000_000) throws {
        try data.write(to: URL(fileURLWithPath: path))
        try files.setAttributes([.modificationDate: Date(timeIntervalSince1970: modified)], ofItemAtPath: path)
    }
    private func leftovers(_ folder: String) throws -> [String] { try files.contentsOfDirectory(atPath: folder).filter { $0.contains(".sutty-") } }

    @Test func copiesAFileBothWaysWithItsTimeAndHash() async throws {
        let engine = try await engine()
        let content = data(5_000_000)
        try write(content, local.path + "/한글 파일.bin")
        let up = try await engine.upload(local.path + "/한글 파일.bin", to: remote + "/new folder/한글 파일.bin", options: TransferOptions(), report: { _ in })
        #expect(up.files == 1 && up.bytes == 5_000_000 && up.sha256?.count == 64)
        #expect(try Data(contentsOf: URL(fileURLWithPath: remote + "/new folder/한글 파일.bin")) == content)
        let phases = Collector<TransferPhase>()
        let down = try await engine.download(remote + "/new folder/한글 파일.bin", to: local.path + "/back.bin", options: TransferOptions()) { phases.add($0.phase) }
        #expect(down.sha256 == up.sha256)
        #expect(try Data(contentsOf: local.appendingPathComponent("back.bin")) == content)
        #expect(try TransferEngine.stamp(local.appendingPathComponent("back.bin")).modified == Date(timeIntervalSince1970: 1_600_000_000))
        #expect(phases.values.last == .completed && phases.values.contains(.verifying) && phases.values.contains(.promoting))
        #expect(try leftovers(remote + "/new folder").isEmpty && leftovers(local.path).isEmpty)
    }

    @Test(arguments: [TransferDirection.upload, .download])
    func followsTheConflictPolicy(_ direction: TransferDirection) async throws {
        let engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        func run(_ policy: ConflictPolicy) async throws -> TransferResult {
            direction == .upload
                ? try await engine.upload(from + "/a.txt", to: to + "/a.txt", options: TransferOptions(policy: policy, retries: 0), report: { _ in })
                : try await engine.download(from + "/a.txt", to: to + "/a.txt", options: TransferOptions(policy: policy, retries: 0), report: { _ in })
        }
        func target(_ name: String = "a.txt") -> String? { try? String(contentsOfFile: to + "/" + name, encoding: .utf8) }
        try write(Data("new".utf8), from + "/a.txt", modified: 1_600_000_000)
        try write(Data("old one".utf8), to + "/a.txt", modified: 1_500_000_000)
        try files.setAttributes([.posixPermissions: 0o640], ofItemAtPath: to + "/a.txt")

        let failure = await #expect(throws: TransferError.self) { try await run(.ask) }
        #expect(failure?.kind == .conflict)
        #expect(try await run(.skip).skipped == 1)
        #expect(target() == "old one")
        #expect(try await run(.rename).destination.hasSuffix("/a (1).txt"))
        #expect(target("a (1).txt") == "new" && target() == "old one")
        #expect(try await run(.newerOnly).files == 1)
        #expect(target() == "new")
        if direction == .upload {
            #expect(try files.attributesOfItem(atPath: to + "/a.txt")[.posixPermissions] as? Int == 0o640)
        }
        try write(Data("newest here".utf8), to + "/a.txt", modified: 1_700_000_000)
        #expect(try await run(.newerOnly).skipped == 1)
        #expect(try await run(.overwrite).files == 1)
        #expect(target() == "new")
        // The same file again is only compared.
        #expect(try await run(.overwrite).resumed == 3)
        #expect(try leftovers(to).isEmpty)
    }

    @Test(arguments: [TransferDirection.upload, .download])
    func goesOnWhereACancelledTransferStopped(_ direction: TransferDirection) async throws {
        let engine = try await engine()
        let content = data(60_000_000)
        let (from, to) = direction == .upload ? (local.path + "/big", remote + "/big") : (remote + "/big", local.path + "/big")
        try write(content, from)
        try files.setAttributes([.posixPermissions: 0o750], ofItemAtPath: from)
        let run: @Sendable (@escaping TransferEngine.Report) async throws -> TransferResult = { report in
            direction == .upload ? try await engine.upload(from, to: to, options: TransferOptions(), report: report)
                : try await engine.download(from, to: to, options: TransferOptions(), report: report)
        }
        // The SFTP thread can finish before a polling task gets scheduled on a busy runner.
        // Hold it at the first checkpoint until cancellation reaches the transfer.
        let (checkpoints, checkpoint) = AsyncStream<Void>.makeStream()
        let resume = DispatchSemaphore(value: 0)
        let first = Task {
            defer { checkpoint.finish() }
            return try await run { progress in
                guard progress.phase == .transferring, progress.bytes >= 8_000_000 else { return }
                if case .enqueued = checkpoint.yield(()) {
                    checkpoint.finish()
                    _ = resume.wait(timeout: .now() + 30)
                }
            }
        }
        for await _ in checkpoints { break }
        first.cancel()
        resume.signal()
        await #expect(throws: (any Error).self) { try await first.value }
        #expect(!files.fileExists(atPath: to))
        #expect(try leftovers((to as NSString).deletingLastPathComponent).count == 1)
        let result = try await run { _ in }
        #expect(result.resumed >= 4_000_000 && result.resumed < 60_000_000)
        #expect(try files.attributesOfItem(atPath: to)[.posixPermissions] as? Int == 0o750)
        #expect(try Data(contentsOf: URL(fileURLWithPath: to)) == content)
        #expect(try leftovers((to as NSString).deletingLastPathComponent).isEmpty)
        await engine.connection.close()
    }

    @Test func startsAgainWhenTheSourceHasChanged() async throws {
        let engine = try await engine()
        try write(data(60_000_000), local.path + "/big")
        let first = Task { try await engine.upload(local.path + "/big", to: remote + "/big", options: TransferOptions()) { _ in } }
        while try leftovers(remote).isEmpty { try await Task.sleep(for: .milliseconds(2)) }
        first.cancel()
        _ = try? await first.value
        let changed = data(1_000_000, 99)
        try write(changed, local.path + "/big", modified: 1_650_000_000)
        #expect(try await engine.upload(local.path + "/big", to: remote + "/big", options: TransferOptions(), report: { _ in }).resumed == 0)
        #expect(try Data(contentsOf: URL(fileURLWithPath: remote + "/big")) == changed)
    }

    /// The user goes on with a transfer whose source or temporary file is no longer what it was. Nothing starts again unseen.
    @Test(arguments: [TransferDirection.upload, .download])
    func goingOnWithoutProofNeedsAYes(_ direction: TransferDirection) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        func run() async throws -> TransferResult {
            direction == .upload ? try await engine.upload(from + "/big", to: to + "/big", options: TransferOptions()) { _ in }
                : try await engine.download(from + "/big", to: to + "/big", options: TransferOptions()) { _ in }
        }
        func breakOff() async throws {
            try write(data(60_000_000), from + "/big")
            let current = engine
            let first = Task {
                direction == .upload ? try await current.upload(from + "/big", to: to + "/big", options: TransferOptions()) { _ in }
                    : try await current.download(from + "/big", to: to + "/big", options: TransferOptions()) { _ in }
            }
            while try leftovers(to).isEmpty { try await Task.sleep(for: .milliseconds(2)) }
            first.cancel()
            _ = try? await first.value
        }
        let reasons = Collector<String>()
        try await breakOff()
        let part = try #require(try leftovers(to).first)
        engine.continues = true
        engine.decisions = TransferDecisions(exposure: { _ in false }, restart: { reasons.add($0.english); return false })
        try write(data(1_000_000, 99), from + "/big", modified: 1_650_000_000)
        let refused = await #expect(throws: TransferError.self) { try await run() }
        #expect(refused?.kind == .unresumable && reasons.values.count == 1 && reasons.values[0].contains("source has changed"))
        #expect(try leftovers(to) == [part] && !files.fileExists(atPath: to + "/big"), "What was copied stays until the user decides")

        // The same source again, but its temporary file is gone.
        engine.continues = false
        try files.removeItem(atPath: to + "/" + part)
        try await breakOff()
        try files.removeItem(atPath: to + "/" + part)
        engine.continues = true
        engine.decisions?.restart = { reasons.add($0.english); return true }
        #expect(try await run().resumed == 0)
        #expect(reasons.values.count == 2 && reasons.values[1].contains("temporary file is gone"))
        #expect(try Data(contentsOf: URL(fileURLWithPath: to + "/big")) == data(60_000_000) && leftovers(to).isEmpty)
    }

    /// How far a folder had come tells nothing about a file in it. Only a single file is known to have been begun.
    @Test(arguments: [TransferDirection.upload, .download])
    func aFileThatNobodyHasBegunNeedsNoYes(_ direction: TransferDirection) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try files.createDirectory(atPath: from + "/tree", withIntermediateDirectories: true)
        for name in ["tree/a", "tree/b", "single"] { try write(Data(name.utf8), from + "/" + name) }
        let reasons = Collector<String>()
        (engine.continues, engine.expectsPartial) = (true, true)
        engine.decisions = TransferDecisions(exposure: { _ in false }, restart: { reasons.add($0.english); return false })
        func run(_ name: String) async throws -> TransferResult {
            direction == .upload ? try await engine.upload(from + "/" + name, to: to + "/" + name, options: TransferOptions()) { _ in }
                : try await engine.download(from + "/" + name, to: to + "/" + name, options: TransferOptions()) { _ in }
        }
        #expect(try await run("tree").files == 2 && reasons.values.isEmpty)
        let refused = await #expect(throws: TransferError.self) { try await run("single") }
        #expect(refused?.kind == .unresumable && reasons.values.count == 1 && !files.fileExists(atPath: to + "/single"))
    }

    /// A yes for one server is none for another, also if both have the same name.
    @MainActor @Test func eachServerIsAskedAboutPrivateFiles() async {
        let asked = Collector<String>(), answer = Box(true)
        let questions = TransferQuestions(askExposure: { path, server in
            asked.add("\(server):\(path)")
            return answer.value
        })
        let one = questions.decisions(for: "web", id: "1"), two = questions.decisions(for: "web", id: "2")
        #expect(await one.exposure("/a"))
        #expect(await one.exposure("/b"), "The same server is asked about once")
        answer.value = false
        #expect(await !two.exposure("/a") && asked.values == ["web:/a", "web:/a"])
        #expect(await one.exposure("/c") && asked.values.count == 2)
    }

    /// Only a name that is really taken is asked about, and a folder gets its new name as a whole.
    @MainActor @Test(arguments: [TransferDirection.upload, .download])
    func onlyATakenNameIsAskedAbout(_ direction: TransferDirection) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try files.createDirectory(atPath: from + "/v1.2/in", withIntermediateDirectories: true)
        for name in ["a", "b", "in/c"] { try write(Data("new \(name)".utf8), from + "/v1.2/" + name) }
        let asked = Collector<String>()
        func run(_ answer: (policy: ConflictPolicy, appliesToRest: Bool)?) async throws -> TransferResult {
            let questions = TransferQuestions { path, isFolder, _ in
                asked.add((path as NSString).lastPathComponent + (isFolder ? "/" : ""))
                return answer
            }
            engine.decisions = questions.decisions(for: "server")
            return direction == .upload ? try await engine.upload(from + "/v1.2", to: to + "/v1.2", options: TransferOptions(), report: { _ in })
                : try await engine.download(from + "/v1.2", to: to + "/v1.2", options: TransferOptions(), report: { _ in })
        }
        #expect(try await run(nil).files == 3 && asked.values.isEmpty)
        for name in ["a", "in/c"] { try write(Data("old".utf8), to + "/v1.2/" + name, modified: 1_500_000_000) }

        let cancelled = await #expect(throws: TransferError.self) { try await run(nil) }
        #expect(cancelled?.kind == .declined && asked.values == ["v1.2/"])
        #expect(try await run((.skip, false)).skipped == 1)
        #expect(try await run((.rename, false)).files == 3)
        #expect(asked.values == ["v1.2/", "v1.2/", "v1.2/"], "Nothing in the new folder is taken")
        #expect(try files.subpathsOfDirectory(atPath: to + "/v1.2 (1)").sorted() == ["a", "b", "in", "in/c"])
        #expect(try String(contentsOfFile: to + "/v1.2/a", encoding: .utf8) == "old")

        // Into the same folder: each file that differs is a question of its own, or one for all.
        asked.reset()
        #expect(try await run((.overwrite, false)).files == 3)
        #expect(asked.values.sorted() == ["a", "b", "c", "v1.2/"], "Also one with the same content, as this is a new transfer")
        for name in ["a", "in/c"] { try write(Data("old".utf8), to + "/v1.2/" + name, modified: 1_500_000_000) }
        asked.reset()
        #expect(try await run((.overwrite, true)).files == 3 && asked.values == ["v1.2/"])
        #expect(try String(contentsOfFile: to + "/v1.2/in/c", encoding: .utf8) == "new in/c")
    }

    /// Without the damaged records everything goes on. They are kept as they were, and nothing in them is resumed.
    @Test func aDamagedQueueIsSetAside() throws {
        let file = local.appendingPathComponent("queue.json"), broken = Data(#"{"version":1,"jobs":[{"id":"#.utf8)
        func job(_ name: String) -> TransferJob {
            TransferJob(direction: .upload, source: name, destination: name, options: TransferOptions(), targets: [.init(id: "one", source: name, destination: name)])
        }
        try broken.write(to: file)
        let queue = TransferQueue(file)
        #expect(try queue.all().isEmpty)
        let kept = try #require(queue.damaged)
        #expect(try Data(contentsOf: kept) == broken)
        try queue.add([job("/a")])
        // Another Sutty reads what is good now and has nothing to tell.
        let other = TransferQueue(file)
        #expect(try other.all().map(\.source) == ["/a"] && other.damaged == nil)
        // Damaged once more while this one runs: what it knows stays, and the first copy too.
        try broken.write(to: file)
        try queue.add([job("/b")])
        #expect(try queue.all().map(\.source) == ["/a", "/b"] && queue.damaged != kept && Data(contentsOf: kept) == broken)
    }

    @Test func copiesFoldersAndLeavesLinksOut() async throws {
        let engine = try await engine()
        let folder = local.appendingPathComponent("tree/inner/empty")
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        for number in 0..<20 { try write(data(1_000 + number, UInt8(number)), local.path + "/tree/inner/f\(number)") }
        try files.createSymbolicLink(atPath: local.path + "/tree/link", withDestinationPath: "/etc/passwd")
        let up = try await engine.upload(local.path + "/tree", to: remote + "/tree", options: TransferOptions(), report: { _ in })
        #expect(up.files == 20 && up.links == 1)
        #expect(TransferPhase.result(transferred: up.files, skipped: 0, resumed: 0, links: up.links).english == "Completed · 1 link(s) left out")
        #expect(files.fileExists(atPath: remote + "/tree/inner/empty"))
        #expect(!files.fileExists(atPath: remote + "/tree/link"))
        try files.createSymbolicLink(atPath: remote + "/tree/link", withDestinationPath: "/etc/passwd")
        let down = try await engine.download(remote + "/tree", to: local.path + "/copy", options: TransferOptions(), report: { _ in })
        #expect(down.files == 20 && down.links == 1)
        #expect(files.contentsEqual(atPath: local.path + "/copy/inner", andPath: local.path + "/tree/inner"))
        #expect(!files.fileExists(atPath: local.path + "/copy/link"))
        await #expect(throws: TransferError.self) {
            try await engine.download(remote + "/tree/link", to: local.path + "/passwd", options: TransferOptions(retries: 0), report: { _ in })
        }
    }

    /// A chosen link is no more followed than one inside a folder.
    @Test func leavesAChosenLinkAlone() async throws {
        let engine = try await engine()
        for place in [local.path, remote] {
            try files.createDirectory(atPath: place + "/folder", withIntermediateDirectories: true)
            try write(Data("inside".utf8), place + "/folder/file")
            try files.createSymbolicLink(atPath: place + "/to-folder", withDestinationPath: place + "/folder")
            try files.createSymbolicLink(atPath: place + "/to-file", withDestinationPath: place + "/folder/file")
        }
        for name in ["to-folder", "to-file"] {
            let up = await #expect(throws: TransferError.self) { try await engine.upload(local.path + "/" + name, to: remote + "/new", options: TransferOptions(), report: { _ in }) }
            let down = await #expect(throws: TransferError.self) { try await engine.download(remote + "/" + name, to: local.path + "/new", options: TransferOptions(), report: { _ in }) }
            #expect(up?.kind == .link && down?.kind == .link)
        }
        #expect(!files.fileExists(atPath: remote + "/new") && !files.fileExists(atPath: local.path + "/new"))
    }

    @Test(arguments: [0o600, 0o755, 0o640])
    func aDownloadKeepsTheModeOfTheFileItReplaces(_ mode: Int) async throws {
        let engine = try await engine()
        try write(data(3_000_000), remote + "/a")
        try write(Data("old".utf8), local.path + "/a")
        try files.setAttributes([.posixPermissions: mode], ofItemAtPath: local.path + "/a")
        let folder = local.path, partial = Collector<Int>()
        _ = try await engine.download(remote + "/a", to: folder + "/a", options: TransferOptions(policy: .overwrite)) { progress in
            guard progress.phase == .transferring, progress.bytes > 0, let name = try? FileManager.default.contentsOfDirectory(atPath: folder).first(where: { $0.contains(".sutty-") }),
                  let mode = try? FileManager.default.attributesOfItem(atPath: folder + "/" + name)[.posixPermissions] as? Int else { return }
            partial.add(mode)
        }
        #expect(!partial.values.isEmpty && partial.values.allSatisfy { $0 == 0o600 })
        #expect(try files.attributesOfItem(atPath: folder + "/a")[.posixPermissions] as? Int == mode)
        #expect(try Data(contentsOf: URL(fileURLWithPath: folder + "/a")).count == 3_000_000)
    }

    /// As with scp and sftp, a new file is for the same people as its source.
    @Test(arguments: [TransferDirection.upload, .download])
    func aNewFileGetsTheModeOfItsSource(_ direction: TransferDirection) async throws {
        let engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try files.createDirectory(atPath: from + "/tree/private", withIntermediateDirectories: true)
        let modes = ["key": 0o600, "run.sh": 0o755, "private/note": 0o640]
        for (name, mode) in modes {
            try write(Data(name.utf8), from + "/tree/" + name)
            try files.setAttributes([.posixPermissions: mode], ofItemAtPath: from + "/tree/" + name)
        }
        try files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: from + "/tree/private")
        let result = direction == .upload
            ? try await engine.upload(from + "/tree", to: to + "/tree", options: TransferOptions(), report: { _ in })
            : try await engine.download(from + "/tree", to: to + "/tree", options: TransferOptions(), report: { _ in })
        #expect(result.files == 3)
        for (name, mode) in modes { #expect(try files.attributesOfItem(atPath: to + "/tree/" + name)[.posixPermissions] as? Int == mode, "\(name)") }
        #expect(try files.attributesOfItem(atPath: to + "/tree/private")[.posixPermissions] as? Int == 0o700)
    }

    /// The names as they are on the disk. Swift takes both ways to write Hangul for the same text.
    private func names(_ folder: String) -> [[UInt8]] {
        guard let directory = opendir(folder) else { return [] }
        defer { closedir(directory) }
        var names: [[UInt8]] = []
        while let entry = readdir(directory) {
            let name = withUnsafeBytes(of: entry.pointee.d_name) { Array($0.prefix { $0 != 0 }) }
            if name.first != UInt8(ascii: ".") { names.append(name) }
        }
        return names
    }

    /// `URL` splits every syllable, and the server then shows another name than the one it had.
    @Test func keepsHangulInOnePiece() async throws {
        let engine = try await engine()
        let whole = "한글".precomposedStringWithCanonicalMapping, split = "한글".decomposedStringWithCanonicalMapping
        func make(_ folder: String, _ name: String) {
            #expect(mkdir(folder, 0o755) == 0)
            let file = open(folder + "/" + name, O_CREAT | O_WRONLY, 0o644)
            #expect(file >= 0 && close(file) == 0)
        }
        make(remote + "/" + whole, whole)
        _ = try await engine.download(remote + "/" + whole, to: local.path + "/" + whole, options: TransferOptions(), report: { _ in })
        #expect(names(local.path) == [Array(whole.utf8)] && names(local.path + "/" + whole) == [Array(whole.utf8)])

        // What an app of this Mac has split goes up whole.
        #expect(mkdir(local.path + "/up", 0o755) == 0)
        make(local.path + "/up/" + split, split)
        _ = try await engine.upload(local.path + "/up", to: remote + "/up", options: TransferOptions(), report: { _ in })
        #expect(names(remote + "/up") == [Array(whole.utf8)] && names(remote + "/up/" + whole) == [Array(whole.utf8)])
    }

    /// A new disk of the given format, for as long as the body runs.
    private func withDisk(_ format: String, _ body: (String) async throws -> Void) async throws {
        func hdiutil(_ arguments: String...) throws {
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
            process.arguments = arguments + ["-quiet"]
            try process.run()
            process.waitUntilExit()
            try #require(process.terminationStatus == 0)
        }
        let image = server.folder.path + "/image.dmg", disk = server.folder.path + "/disk"
        try hdiutil("create", "-size", "40m", "-fs", format, "-volname", "SUTTY", image)
        try hdiutil("attach", image, "-mountpoint", disk, "-nobrowse")
        defer { try? hdiutil("detach", disk, "-force") }
        try await body(disk)
    }

    /// The server is on a disk that tells `Makefile` from `makefile`, as on Linux. The one of this Mac does not.
    @Test func namesThatDifferOnlyInCaseAreBothKept() async throws {
        let engine = try await engine(), folder = local.path + "/tree"
        try await withDisk("Case-sensitive APFS") { disk in
            try files.createDirectory(atPath: disk + "/tree", withIntermediateDirectories: true)
            for name in ["Dir", "dir"] { try files.createDirectory(atPath: disk + "/tree/" + name, withIntermediateDirectories: true) }
            let names: Set = ["Makefile", "makefile", "Dir/a", "dir/a"]
            for name in names { try write(Data(name.utf8), disk + "/tree/" + name) }
            // A second time everything finds the same place again.
            for _ in 0..<2 {
                #expect(try await engine.download(disk + "/tree", to: folder, options: TransferOptions(policy: .overwrite), report: { _ in }).files == 4)
                let copied = try files.subpathsOfDirectory(atPath: folder).filter { !LocalFiles.isFolder(folder + "/" + $0) }
                #expect(copied.count == 4)
                #expect(try Set(copied.map { try String(contentsOfFile: folder + "/" + $0, encoding: .utf8) }) == names)
            }
            await engine.connection.close()
        }
    }

    /// Some USB sticks and network disks cannot refuse a taken name while they rename.
    @Test(arguments: [true, false]) func aDiskThatCannotProtectFilesNeedsAChoice(resumes: Bool) async throws {
        var engine = try await engine()
        engine.renameToNew = { _, _ in
            errno = ENOTSUP
            return -1
        }
        let content = data(1_000_000), target = local.path + "/a.bin"
        try write(content, remote + "/a.bin")
        // Nothing gets the final name, not even in part. What was copied stays, and the message says where.
        let refused = await #expect(throws: TransferError.self) {
            try await engine.download(remote + "/a.bin", to: target, options: TransferOptions(resumes: resumes), report: { _ in })
        }
        #expect(refused?.kind == .other && !files.fileExists(atPath: target))
        let kept = try leftovers(local.path)
        #expect(kept.count == 1)
        let partial = local.path + "/" + (kept.first ?? "")
        #expect(try Data(contentsOf: URL(fileURLWithPath: partial)) == content && refused?.errorDescription?.hasSuffix(partial) == true)
        let saved = try await engine.download(remote + "/a.bin", to: target, options: TransferOptions(policy: .overwrite, resumes: resumes), report: { _ in })
        #expect(saved.files == 1 && saved.resumed == (resumes ? 1_000_000 : 0))
        #expect(try Data(contentsOf: URL(fileURLWithPath: target)) == content && leftovers(local.path).isEmpty)
    }

    /// Such a disk knows no modes.
    @Test func downloadsToAUSBStick() async throws {
        let engine = try await engine(), content = data(1_000_000)
        try write(content, remote + "/a.bin")
        try await withDisk("MS-DOS") { disk in
            #expect(!TransferEngine.hasModes(URL(fileURLWithPath: disk)) && TransferEngine.hasModes(local))
            #expect(try await engine.download(remote + "/a.bin", to: disk + "/a.bin", options: TransferOptions(policy: .overwrite), report: { _ in }).files == 1)
            #expect(try Data(contentsOf: URL(fileURLWithPath: disk + "/a.bin")) == content && leftovers(disk).filter { !$0.hasPrefix("._") }.isEmpty)
            try write(Data("other".utf8), disk + "/b.bin")
            let failure = await #expect(throws: TransferError.self) { try await engine.download(remote + "/a.bin", to: disk + "/b.bin", options: TransferOptions(), report: { _ in }) }
            #expect(failure?.kind == .conflict)
            // Something else takes the name at the last moment. It stays, and so does what was copied.
            let taken = disk + "/c.bin"
            let late = await #expect(throws: TransferError.self) {
                try await engine.download(remote + "/a.bin", to: taken, options: TransferOptions(retries: 0)) { progress in
                    if progress.phase == .promoting { FileManager.default.createFile(atPath: taken, contents: Data("other".utf8)) }
                }
            }
            #expect(late?.kind == .conflict)
            #expect(try String(contentsOfFile: taken, encoding: .utf8) == "other" && leftovers(disk).filter { !$0.hasPrefix("._") }.count == 1)
            await engine.connection.close()
        }
    }

    @Test func copiesALogThatIsBeingWritten() async throws {
        let engine = try await engine(), content = data(3_000_000), log = remote + "/log"
        try write(content, log)
        let hasGrown = Collector<Bool>()
        let result = try await engine.download(log, to: local.path + "/log", options: TransferOptions(retries: 0)) { progress in
            guard progress.bytes > 0, hasGrown.values.isEmpty, let file = FileHandle(forWritingAtPath: log) else { return }
            hasGrown.add(true)
            _ = try? file.seekToEnd()
            try? file.write(contentsOf: Data("one more line\n".utf8))
            try? file.close()
        }
        #expect(result.files == 1 && !hasGrown.values.isEmpty)
        #expect(try Data(contentsOf: local.appendingPathComponent("log")) == content)
    }

    /// Going on after a pause starts the folder from its first file. Only what the same job has copied is left out:
    /// for a new job, keeping both means both, whatever is in them.
    @Test(arguments: [TransferDirection.upload, .download])
    func keepingBothCopiesEveryFileOncePerJob(_ direction: TransferDirection) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try files.createDirectory(atPath: from + "/tree", withIntermediateDirectories: true)
        for name in ["a", "b"] { try write(Data(name.utf8), from + "/tree/" + name) }
        func run() async throws -> TransferResult {
            direction == .upload
                ? try await engine.upload(from + "/tree", to: to + "/tree", options: TransferOptions(policy: .rename), report: { _ in })
                : try await engine.download(from + "/tree", to: to + "/tree", options: TransferOptions(policy: .rename), report: { _ in })
        }
        let finished = FinishedFiles([])
        engine.finished = finished
        #expect(try await run().files == 2 && finished.files.map(\.path) == ["a", "b"])
        try write(Data("c".utf8), from + "/tree/c")
        // As after a restart, from what the queue keeps.
        (engine.continues, engine.folder) = (true, to + "/tree")
        engine.finished = FinishedFiles(try JSONDecoder().decode([FinishedFiles.File].self, from: JSONEncoder().encode(finished.files)))
        #expect(try await run().files == 3)
        #expect(try files.contentsOfDirectory(atPath: to + "/tree").sorted() == ["a", "b", "c"])
        // A new job gets a folder of its own. What is in it keeps its names.
        let places = Collector<String>()
        (engine.finished, engine.continues, engine.folder, engine.onFolder) = (nil, false, nil, { places.add($0) })
        _ = try await run()
        #expect(places.values == [to + "/tree (1)"])
        for folder in ["/tree", "/tree (1)"] { #expect(try files.contentsOfDirectory(atPath: to + folder).sorted() == ["a", "b", "c"]) }
        // It ended without notice, so that nobody knows which files were done. They are not copied under new names.
        (engine.continues, engine.folder) = (true, places.values[0])
        #expect(try await run().resumed == 3)
        #expect(try files.contentsOfDirectory(atPath: to + "/tree (1)").count == 3 && files.contentsOfDirectory(atPath: to).filter { $0.hasPrefix("tree") }.count == 2)
    }

    /// What was copied before a pause counts only while the file and its copy are still the same.
    @Test(arguments: [TransferDirection.upload, .download])
    func goingOnCopiesAgainWhatHasChanged(_ direction: TransferDirection) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try files.createDirectory(atPath: from + "/tree", withIntermediateDirectories: true)
        for name in ["changed", "gone", "same"] { try write(Data(name.utf8), from + "/tree/" + name) }
        func run(_ policy: ConflictPolicy = .rename) async throws -> TransferResult {
            direction == .upload
                ? try await engine.upload(from + "/tree", to: to + "/tree", options: TransferOptions(policy: policy), report: { _ in })
                : try await engine.download(from + "/tree", to: to + "/tree", options: TransferOptions(policy: policy), report: { _ in })
        }
        let finished = FinishedFiles([])
        engine.finished = finished
        (engine.continues, engine.folder) = (true, to + "/tree")
        _ = try await run()
        try write(Data("changed since".utf8), from + "/tree/changed", modified: 1_650_000_000)
        try files.removeItem(atPath: to + "/tree/gone")
        #expect(try await run().resumed == 4, "Only what is the same was not copied again")
        #expect(try files.contentsOfDirectory(atPath: to + "/tree").sorted() == ["changed", "changed (1)", "gone", "same"])
        #expect(try String(contentsOfFile: to + "/tree/changed (1)", encoding: .utf8) == "changed since")

        // The first line of a log is copied while the next one is written.
        let log = from + "/tree/log", hasGrown = Collector<Bool>()
        let options = TransferOptions(policy: .rename, retries: 0)
        let report: TransferEngine.Report = { progress in
            guard direction == .download, progress.phase == .promoting, hasGrown.values.isEmpty, let file = FileHandle(forWritingAtPath: log) else { return }
            hasGrown.add(true)
            _ = try? file.seekToEnd()
            try? file.write(contentsOf: Data(" two".utf8))
            try? file.close()
        }
        if direction == .download {
            try write(Data("line".utf8), log)
            _ = try await engine.download(from + "/tree", to: to + "/tree", options: options, report: report)
            #expect(hasGrown.values.count == 1)
            _ = try await run()
            #expect(try String(contentsOfFile: to + "/tree/log (1)", encoding: .utf8) == "line two")
        }

        let skipped = FinishedFiles([])
        engine.finished = skipped
        #expect(try await run(.skip).files == 0 && skipped.files.isEmpty, "What was left out has not been copied")
    }

    /// Both files can keep their size and time and have other content.
    @Test(arguments: [TransferDirection.upload, .download], [true, false])
    func goingOnComparesWhatWasCopied(_ direction: TransferDirection, _ verifies: Bool) async throws {
        var engine = try await engine()
        let (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path), options = TransferOptions(policy: .rename, verifies: verifies)
        try files.createDirectory(atPath: from + "/tree", withIntermediateDirectories: true)
        for name in ["a", "b", "c"] { try write(Data("old \(name)".utf8), from + "/tree/" + name) }
        func run() async throws -> TransferResult {
            direction == .upload
                ? try await engine.upload(from + "/tree", to: to + "/tree", options: options, report: { _ in })
                : try await engine.download(from + "/tree", to: to + "/tree", options: options, report: { _ in })
        }
        engine.finished = FinishedFiles([])
        (engine.continues, engine.folder) = (true, to + "/tree")
        _ = try await run()
        try write(Data("new a".utf8), from + "/tree/a")
        try write(Data("bad b".utf8), to + "/tree/b")
        #expect(try await run().resumed == (verifies ? 5 : 15))
        #expect(try files.contentsOfDirectory(atPath: to + "/tree").sorted() == (verifies ? ["a", "a (1)", "b", "b (1)", "c"] : ["a", "b", "c"]))
        guard verifies else { return }
        #expect(try String(contentsOfFile: to + "/tree/a (1)", encoding: .utf8) == "new a")
        #expect(try String(contentsOfFile: to + "/tree/b (1)", encoding: .utf8) == "old b")
    }

    /// The server refuses every change of a mode. A new file is uploaded all the same. A private one that others could read there
    /// is not, unless the user agrees, and what takes the place of another file never is.
    @Test func aPrivateFileThatOthersCouldReadNeedsAYes() async throws {
        let strict = try SSHServer(extra: "ForceCommand internal-sftp -P setstat,fsetstat"), folder = strict.folder.path
        let connection = try await connect(SSHTarget(login: strict.login()), Answers().make())
        connection.watch { _ in }
        var engine = TransferEngine(connection: connection, scope: UUID().uuidString)
        try write(Data("open".utf8), local.path + "/open")
        try write(Data("private".utf8), local.path + "/private")
        try files.setAttributes([.posixPermissions: 0o644], ofItemAtPath: local.path + "/open")
        try files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: local.path + "/private")
        #expect(try await engine.upload(local.path + "/open", to: folder + "/open", options: TransferOptions(retries: 0), report: { _ in }).files == 1)
        #expect(try String(contentsOfFile: folder + "/open", encoding: .utf8) == "open" && leftovers(folder).isEmpty)
        try write(Data("newer".utf8), local.path + "/open", modified: 1_650_000_000)
        await #expect(throws: (any Error).self) {
            try await engine.upload(local.path + "/open", to: folder + "/open", options: TransferOptions(policy: .overwrite, resumes: false, retries: 0), report: { _ in })
        }
        #expect(try String(contentsOfFile: folder + "/open", encoding: .utf8) == "open" && leftovers(folder).isEmpty)
        // One that is private from the start needs no change.
        #expect(try await engine.upload(local.path + "/private", to: folder + "/private", options: TransferOptions(retries: 0), report: { _ in }).files == 1)
        #expect(try files.attributesOfItem(atPath: folder + "/private")[.posixPermissions] as? Int == 0o600)
        await connection.close()
    }

    /// A server that does not tell the mode of a file may show it to all, whether it takes a new mode or refuses it.
    @Test(arguments: ["", " -P setstat,fsetstat"])
    func aFileOfUnknownModeIsNotTakenForPrivate(_ options: String) async throws {
        let script = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/sftp-without-modes.py").path
        let log = local.path + "/log"
        let silent = try SSHServer(extra: "ForceCommand /usr/bin/python3 '\(script)' '\(log)'\(options)"), folder = silent.folder.path
        let connection = try await connect(SSHTarget(login: silent.login()), Answers().make())
        connection.watch { _ in }
        var engine = TransferEngine(connection: connection, scope: UUID().uuidString)
        try write(Data("changed".utf8), local.path + "/a")
        try files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: local.path + "/a")
        try write(Data("old".utf8), folder + "/there")
        try files.setAttributes([.posixPermissions: 0o640], ofItemAtPath: folder + "/there")
        let asked = Collector<String>()
        engine.decisions = TransferDecisions(exposure: { asked.add($0); return false }, restart: { _ in false })
        for (name, kind) in [("new", TransferError.Kind.declined), ("there", .other)] {
            let failure = await #expect(throws: TransferError.self) {
                try await engine.upload(local.path + "/a", to: folder + "/" + name, options: TransferOptions(policy: .overwrite, retries: 0), report: { _ in })
            }
            #expect(failure?.kind == kind)
        }
        #expect(asked.values == [folder + "/new"], "Only about the new file")
        #expect(try String(contentsOfFile: log, encoding: .utf8).isEmpty, "No byte was sent")
        #expect(!files.fileExists(atPath: folder + "/new"))
        #expect(try String(contentsOfFile: folder + "/there", encoding: .utf8) == "old")
        #expect(try files.attributesOfItem(atPath: folder + "/there")[.posixPermissions] as? Int == 0o640)
        #expect(try leftovers(folder).isEmpty)
        // With a yes, and without a question for a file that is not private.
        engine.decisions = TransferDecisions(exposure: { asked.add($0); return true }, restart: { _ in false })
        #expect(try await engine.upload(local.path + "/a", to: folder + "/new", options: TransferOptions(retries: 0), report: { _ in }).files == 1)
        #expect(try String(contentsOfFile: folder + "/new", encoding: .utf8) == "changed" && asked.values.count == 2)
        try files.setAttributes([.posixPermissions: 0o644], ofItemAtPath: local.path + "/a")
        #expect(try await engine.upload(local.path + "/a", to: folder + "/plain", options: TransferOptions(retries: 0), report: { _ in }).files == 1)
        #expect(asked.values.count == 2 && files.fileExists(atPath: folder + "/plain"))
        // Downloads do not need it.
        #expect(try await engine.download(folder + "/there", to: local.path + "/back", options: TransferOptions(), report: { _ in }).files == 1)
        await connection.close()
    }

    /// The server takes a new file but tells nothing about it. That is no reason to refuse a file that is not private. Whether it is
    /// complete then has to be shown by its content.
    @Test func aServerThatTellsNothingAboutANewFileStillGetsIt() async throws {
        let script = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("Fixtures/sftp-without-modes.py").path
        let log = local.path + "/log"
        let silent = try SSHServer(extra: "ForceCommand /usr/bin/python3 '\(script)' '\(log)' --refuse-stat"), folder = silent.folder.path
        let connection = try await connect(SSHTarget(login: silent.login()), Answers().make())
        connection.watch { _ in }
        var engine = TransferEngine(connection: connection, scope: UUID().uuidString)
        let asked = Collector<String>()
        engine.decisions = TransferDecisions(exposure: { asked.add($0); return false }, restart: { _ in false })
        try write(Data("text".utf8), local.path + "/a")
        try write(Data("old".utf8), folder + "/there")
        try files.setAttributes([.posixPermissions: 0o600], ofItemAtPath: local.path + "/a")
        func upload(_ name: String, _ options: TransferOptions = TransferOptions(policy: .overwrite, retries: 0)) async throws -> TransferResult {
            try await engine.upload(local.path + "/a", to: folder + "/" + name, options: options, report: { _ in })
        }
        let declined = await #expect(throws: TransferError.self) { try await upload("private") }
        #expect(declined?.kind == .declined && asked.values == [folder + "/private"])
        // What takes the place of another file still needs its mode.
        await #expect(throws: TransferError.self) { try await upload("there") }
        #expect(try String(contentsOfFile: log, encoding: .utf8).isEmpty, "No byte was sent")

        try files.setAttributes([.posixPermissions: 0o644], ofItemAtPath: local.path + "/a")
        #expect(try await upload("open").files == 1 && asked.values.count == 1)
        #expect(try String(contentsOfFile: folder + "/open", encoding: .utf8) == "text")
        await #expect(throws: TransferError.self) { try await upload("unproven", TransferOptions(resumes: false, verifies: false, retries: 0)) }
        #expect(!files.fileExists(atPath: folder + "/unproven") && !files.fileExists(atPath: folder + "/private"))
        #expect(try String(contentsOfFile: folder + "/there", encoding: .utf8) == "old")
        await connection.close()
    }

    /// The mode 0000 keeps others out. A mode that the server does not tell says nothing.
    @Test func noModeIsNotTheModeZero() {
        #expect(TransferEngine.localMode(0o100000, own: 0o600, usual: 0o666) == 0o600)
        #expect(TransferEngine.localMode(0o100640, own: 0o600, usual: 0o666) == 0o640)
        #expect(TransferEngine.localMode(nil, own: 0o600, usual: 0o666) == 0o666)
        #expect(TransferEngine.localMode(0, own: 0o700, usual: 0o777) == 0o700)
    }

    @Test(arguments: [TransferDirection.upload, .download])
    func aFileIsPrivateWhileItArrives(_ direction: TransferDirection) async throws {
        let engine = try await engine(), (from, to) = direction == .upload ? (local.path, remote) : (remote, local.path)
        try write(data(3_000_000), from + "/a")
        try files.setAttributes([.posixPermissions: 0o755], ofItemAtPath: from + "/a")
        let partial = Collector<Int>()
        let report: TransferEngine.Report = { progress in
            guard progress.bytes > 0, let name = try? FileManager.default.contentsOfDirectory(atPath: to).first(where: { $0.contains(".sutty-") }),
                  let mode = try? FileManager.default.attributesOfItem(atPath: to + "/" + name)[.posixPermissions] as? Int else { return }
            partial.add(mode)
        }
        _ = direction == .upload ? try await engine.upload(from + "/a", to: to + "/a", options: TransferOptions(), report: report)
            : try await engine.download(from + "/a", to: to + "/a", options: TransferOptions(), report: report)
        #expect(!partial.values.isEmpty && partial.values.allSatisfy { $0 == 0o600 })
        #expect(try files.attributesOfItem(atPath: to + "/a")[.posixPermissions] as? Int == 0o755)
    }

    /// Neither disk of a Mac can hold all of these, but a Linux server can.
    @Test func everyEntryOfAFolderGetsItsOwnPlace() async throws {
        let engine = try await engine(), sftp = try await SFTPSession.open(on: engine.connection), folder = remote
        try write(Data(), remote + "/file")
        let (directory, file) = try await sftp.perform { (try $0.attributes(folder), try $0.attributes(folder + "/file")) }
        sftp.close()
        let whole = "한글".precomposedStringWithCanonicalMapping, split = "한글".decomposedStringWithCanonicalMapping
        var tree: [TransferEngine.Entry] = []
        for name in ["Dir", "dir", whole, split] {
            tree.append(.init(item: RemoteItem(path: "/" + name, name: name, attributes: directory), path: name))
            tree.append(.init(item: RemoteItem(path: "/\(name)/a.txt", name: "a.txt", attributes: file), path: name + "/a.txt"))
        }
        for name in ["Makefile", "makefile"] { tree.append(.init(item: RemoteItem(path: "/" + name, name: name, attributes: file), path: name)) }
        for tellsCase in [false, true] {
            let places = try TransferEngine.places(tree, in: local, tellsCase: tellsCase)
            #expect(places.count == tree.count + 1)
            let paths = places.values.map { tellsCase ? $0.path : $0.path.lowercased() }
            #expect(Set(paths).count == paths.count, "No two entries share a place")
        }
        let places = try TransferEngine.places(tree, in: local, tellsCase: false)
        #expect(places[Data("dir/a.txt".utf8)]?.path == local.path + "/dir (1)/a.txt")
        #expect(places[Data("makefile".utf8)]?.path == local.path + "/makefile (1)")
    }

    @Test func aNameOnTheServerStaysAsItIsThere() {
        let whole = "한글".precomposedStringWithCanonicalMapping, split = "한글".decomposedStringWithCanonicalMapping
        func bytes(_ names: [String]) -> [UInt8] { Array(RemoteNames.name(split, among: names).utf8) }
        #expect(bytes([]) == Array(whole.utf8) && bytes(["other"]) == Array(whole.utf8))
        #expect(bytes([split]) == Array(split.utf8))
        #expect(bytes([split, whole]) == Array(whole.utf8))
    }

    @Test func searchesPastFoldersItMayNotRead() async throws {
        // The superuser reads every folder.
        guard getuid() != 0 else { return }
        let engine = try await engine()
        for name in ["closed", "open"] { try files.createDirectory(atPath: remote + "/" + name, withIntermediateDirectories: true) }
        try write(Data(), remote + "/open/found")
        try files.setAttributes([.posixPermissions: 0], ofItemAtPath: remote + "/closed")
        defer { try? files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: remote + "/closed") }
        let sftp = try await SFTPSession.open(on: engine.connection), folder = remote
        #expect(try await sftp.perform { try TransferEngine.tree(folder, $0, skipsDenied: true).map(\.path) } == ["closed", "open", "open/found"])
        // What is deleted or downloaded has to be known in full.
        await #expect(throws: SFTPError.self) { try await sftp.perform { try TransferEngine.tree(folder, $0).count } }
        sftp.close()
    }

    @Test func deletesOnlyWhatWasShown() async throws {
        let engine = try await engine(), folder = remote + "/gone"
        try files.createDirectory(atPath: folder + "/inner", withIntermediateDirectories: true)
        try write(Data("a".utf8), folder + "/inner/a")
        let sftp = try await SFTPSession.open(on: engine.connection)
        let shown = try await sftp.perform { try TransferEngine.tree(folder, $0) }
        try write(Data("new".utf8), folder + "/inner/later")
        #expect(try await !sftp.perform { try TransferEngine.delete(folder, approved: shown, $0) })
        #expect(files.fileExists(atPath: folder + "/inner/a") && files.fileExists(atPath: folder + "/inner/later"))
        let again = try await sftp.perform { try TransferEngine.tree(folder, $0) }
        try write(Data("changed".utf8), folder + "/inner/a")
        #expect(try await !sftp.perform { try TransferEngine.delete(folder, approved: again, $0) })
        let last = try await sftp.perform { try TransferEngine.tree(folder, $0) }
        #expect(try await sftp.perform { try TransferEngine.delete(folder, approved: last, $0) })
        #expect(!files.fileExists(atPath: folder))
        sftp.close()
    }

    /// Two Sutty processes keep their resume records in one file. Saving one must not drop those of the other.
    @Test func keepsTheResumeRecordsOfAnotherSutty() throws {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).json")
        defer { for path in [file.path, file.path + ".lock"] { try? FileManager.default.removeItem(atPath: path) } }
        let first = PartialFiles(file), second = PartialFiles(file)
        let record = PartialFiles.Record(partial: "/tmp/a.part", size: 10, modified: Date(timeIntervalSince1970: 1_700_000_000))
        // The second one has looked at the file before the first writes to it.
        #expect(second.record("none") == nil)
        first.remember("first", record)
        second.remember("second", record)
        #expect(PartialFiles(file).record("first") == record && PartialFiles(file).record("second") == record)
        second.forget("second")
        #expect(PartialFiles(file).record("first") == record && PartialFiles(file).record("second") == nil)
        #expect(second.record("first") == record, "A record of the other one is found, as after a restart")

        // Another process that never lets go of the lock does not hold up a transfer or its cancellation.
        let holder = try LockHolder(file)
        let began = ContinuousClock.now
        first.remember("blocked", record)
        first.forget("blocked")
        #expect(ContinuousClock.now - began < .seconds(2))
        #expect(PartialFiles(file).record("first") == record && PartialFiles(file).record("blocked") == nil)
        holder.release()
        first.remember("free", record)
        #expect(PartialFiles(file).record("first") == record && PartialFiles(file).record("free") == record)

        // A damaged file is set aside, not overwritten.
        try Data("{ damaged".utf8).write(to: file)
        defer { try? FileManager.default.removeItem(atPath: file.path + ".damaged") }
        first.remember("first", record)
        #expect(try String(contentsOfFile: file.path + ".damaged", encoding: .utf8) == "{ damaged")
        #expect(PartialFiles(file).record("first") == record)

        // A file that cannot be read keeps its records. The superuser reads every file.
        guard getuid() != 0 else { return }
        try FileManager.default.setAttributes([.posixPermissions: 0o000], ofItemAtPath: file.path)
        first.remember("later", record)
        first.forget("first")
        #expect(first.record("later") == record && first.record("first") == nil, "This process goes on with what it knows")
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
        #expect(PartialFiles(file).record("first") == record)
    }

    /// The size of a folder is only known once it has been read.
    @MainActor @Test func theTimeLeftNeedsASizeAndProgress() async throws {
        let row = TransferRow(TransferJob(direction: .upload, source: "/a", destination: "/b", options: TransferOptions(), targets: [.init(id: "one", source: "/a", destination: "/b")]))
        let began = Date()
        row.start()
        row.report(TransferProgress(phase: .transferring), at: began)
        #expect(!row.details(at: began + 5).contains("ETA"))
        row.report(TransferProgress(phase: .transferring, bytes: 512, total: 1024), at: began + 0.65)
        #expect(row.details(at: began + 1).hasSuffix("/s · ETA 0:01"))
        row.report(TransferProgress(phase: .transferring, bytes: 1024, total: 1024), at: began + 1)
        #expect(!row.details(at: began + 2).contains("ETA"))
    }

    @MainActor private func browser(_ name: String) async throws -> FileBrowser {
        let ssh = SSHSession(SSHRequest(target: SSHTarget(login: server.login())))
        try await ssh.connect(Answers().make(), knownHosts: KnownHosts(file: server.folder.appendingPathComponent("known-\(name)")))
        let browser = FileBrowser(ssh, title: { name })
        // Keep the test inside its fixture instead of opening the user’s Downloads folder.
        await browser.local.open(local.path)
        try await browser.open(on: #require(ssh.connection))
        return browser
    }

    /// macOS can hold a folder of this Mac until the user allows it.
    @MainActor @Test func aSlowLocalFolderDoesNotHoldTheConnection() async throws {
        let ssh = SSHSession(SSHRequest(target: SSHTarget(login: server.login())))
        try await ssh.connect(Answers().make(), knownHosts: KnownHosts(file: server.folder.appendingPathComponent("known-slow")))
        let browser = FileBrowser(ssh, title: { "slow" }), allowed = DispatchSemaphore(value: 0)
        browser.local.read = { _ in
            #expect(allowed.wait(timeout: .now() + 5) == .success)
            return []
        }
        try await browser.open(on: #require(ssh.connection))
        #expect(browser.isReady && browser.local.path.isEmpty)
        allowed.signal()
        let deadline = ContinuousClock.now + .seconds(5)
        while browser.local.path.isEmpty && ContinuousClock.now < deadline { try await Task.sleep(for: .milliseconds(5)) }
        #expect(!browser.local.path.isEmpty)
        browser.close()
    }

    /// An answer that never came ends the channel for browsing, but not the connection.
    @MainActor @Test func browsingGoesOnWithANewChannel() async throws {
        let browser = try await browser("one"), old = try #require(browser.sftp)
        old.close()
        while old.isOpen { try await Task.sleep(for: .milliseconds(5)) }
        await browser.open(remote)
        #expect(browser.path == remote && browser.sftp !== old && browser.status == nil)
        browser.close()
    }

    /// The server says it has SFTP, but the program is not there. The terminal does not need it.
    @MainActor @Test func aMissingSFTPProgramLeavesTheTerminal() async throws {
        let server = try SSHServer(extra: "Subsystem sftp /not/there", offersSFTP: false)
        let session = TerminalSession(.ssh(SSHRequest(target: SSHTarget(login: server.login()))))
        try await session.connect(Answers().make())
        #expect(session.ssh?.files == .unavailable)
        #expect(try await session.ssh?.connection?.execute("echo still here").output == "still here\n")
        #expect(session.state == .open && session.ssh?.isConnected == true)
        await session.close()
    }

    @MainActor @Test func findingTheFirstFolderRunsOffTheMainThread() async {
        let files = LocalFiles()
        let folder = local.path
        files.firstFolder = {
            #expect(!Thread.isMainThread)
            return folder
        }
        await files.refresh()
        #expect(files.path == folder)
    }

    @MainActor @Test func aRestoredTransferCanBeCancelled() async throws {
        let first = try await browser("one")
        let queue = first.queue, identity = try #require(first.identity)
        let job = first.job(.upload, local.path + "/a", remote + "/a", 3, .skip)
        try queue.add([job])
        queue.update(job.id, identity, .interrupted, bytes: 2, total: 4)
        let second = try await browser("two")
        let row = try #require(second.rows.first { $0.job.id == job.id })
        #expect(row.fraction == 0.5, "It goes on from there, so it shows that")
        #expect(row.state == .interrupted && !row.canPause && row.canResume && !row.isActive)
        second.cancel(row)
        #expect(row.state == .cancelled && !second.canResumeRestored)
        #expect(try queue.job(job.id)?.state == .cancelled && !queue.unfinished().contains { $0.id == job.id })
        first.close()
        second.close()
    }

    /// What was left out used to vanish behind the news about the rest.
    @MainActor @Test func aProblemStaysOnShow() async throws {
        let browser = try await browser("one")
        SettingsStore.shared.change { $0.sftpConflictPolicy = "Skip" }
        try write(Data("a".utf8), local.path + "/a")
        await browser.upload([local.path + "/a"], to: remote)
        #expect(browser.rows.last?.state == .completed && (browser.status == nil || browser.isNotice))
        await browser.upload([local.path + "/missing", local.path + "/a"], to: remote)
        #expect(browser.status?.contains("missing") == true && !browser.isNotice)
        await browser.refresh()
        #expect(browser.status == nil)
        browser.close()
    }

    /// A filter of the queue can hide the transfer, so the status names it. The reason is on its row and in the tooltip.
    @MainActor @Test func aFailureNamesItsFile() async throws {
        let browser = try await browser("one"), closed = remote + "/closed"
        SettingsStore.shared.change { $0.sftpConflictPolicy = "Skip" }
        try files.createDirectory(atPath: closed, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o500])
        defer { try? files.setAttributes([.posixPermissions: 0o700], ofItemAtPath: closed) }
        try write(Data("a".utf8), local.path + "/report.txt")
        await browser.upload([local.path + "/report.txt"], to: closed)
        let row = try #require(browser.rows.last)
        #expect(row.state == .failed && row.details.hasPrefix(T("실패 · ", "Failed · ")))
        #expect(browser.status == T("올리기 실패", "Upload failed") + " · report.txt" && !browser.isNotice)
        #expect(!browser.statusDetail.isEmpty && row.details.hasSuffix(browser.statusDetail), "Also after the folder was read again")
        let language = SettingsStore.shared.current.language
        defer { SettingsStore.shared.change { $0.language = language } }
        SettingsStore.shared.change { $0.language = "ko" }
        #expect(browser.status == "올리기 실패 · report.txt")
        let korean = browser.statusDetail
        SettingsStore.shared.change { $0.language = "en" }
        #expect(browser.status == "Upload failed · report.txt")
        #expect(browser.statusDetail != korean && row.details == "Failed · " + browser.statusDetail)
        browser.status = "x"
        #expect(browser.statusDetail.isEmpty)
        browser.close()
    }

    /// What failed for good must not come back with every connection.
    @MainActor @Test func aFailedTransferCanBeDismissed() async throws {
        let first = try await browser("one"), identity = try #require(first.identity)
        let job = first.job(.upload, local.path + "/gone", remote + "/gone", 3, .skip)
        try first.queue.add([job])
        first.queue.update(job.id, identity, .failed, error: Bilingual("gone"))
        let second = try await browser("two"), row = try #require(second.rows.first { $0.job.id == job.id })
        #expect(row.state == .failed && row.canCancel)
        second.cancel(row)
        let third = try await browser("three")
        #expect(!third.rows.contains { $0.job.id == job.id })
        for browser in [first, second, third] { browser.close() }
    }

    /// Two tabs of one account: the button reaches the one that copies.
    @MainActor @Test func theOwnerOfATransferCancelsIt() async throws {
        let idle = try await browser("one"), busy = try await browser("two")
        try write(data(200_000_000), local.path + "/big")
        SettingsStore.shared.change { $0.sftpConflictPolicy = "Skip" }
        let upload = Task { await busy.upload([local.path + "/big"], to: remote) }
        while busy.rows.first?.state != .running { try await Task.sleep(for: .milliseconds(5)) }
        let job = busy.rows[0].job, target = job.targets[0]
        #expect(idle.identity == busy.identity && !idle.can(.cancel, job, target) && busy.can(.cancel, job, target))
        #expect(await idle.run(.cancel, job, target) != nil)
        _ = await TransferCenter.shared.run(.cancel, job.id)
        await upload.value
        #expect(busy.rows.first?.state == .cancelled)
        #expect(try busy.queue.job(job.id)?.state == .cancelled)
        #expect(!files.fileExists(atPath: remote + "/big"))
        idle.close()
        busy.close()
    }

    /// The note for a recovery is written beside the copy and must not become its content.
    @MainActor @Test(arguments: ["RECOVER.txt", "recover.txt"])
    func editsAFileNamedLikeTheNote(_ name: String) async throws {
        try write(Data("original".utf8), remote + "/" + name)
        let browser = try await browser("one")
        let edit = RemoteEdit(remote: remote + "/" + name, server: "s", environment: "e", version: browser.version)
        try await browser.fetch(edit)
        let file = try #require(edit.file)
        #expect(try String(contentsOf: file, encoding: .utf8) == "original")
        #expect(!edit.hasChanges && files.fileExists(atPath: edit.folder.path + "/RECOVER.txt"))
        browser.close()
    }

    @MainActor @Test func aMultiUploadWaitsForTheSameFile() async throws {
        let gate = TransferGate.shared
        let single = TransferJob(direction: .upload, source: "/l/a", destination: "/r/a", options: TransferOptions(), targets: [])
        var multi = TransferJob(mode: .fanOut, direction: .upload, source: "/l/a", destination: "/r", options: TransferOptions(), targets: [])
        multi.destination = MultiTransfers.destination(multi, folder: "web")
        #expect(multi.destination == "/r/a")
        #expect(MultiTransfers.destination(TransferJob(mode: .fanIn, direction: .download, source: "/r/a", destination: "/l", options: TransferOptions(), targets: []), folder: "web") == "/l/web/a")
        SettingsStore.shared.change { $0.sftpTransferWorkers = 4 }
        let first = try await gate.enter(single)
        var isIn = false
        let second = Task { let pass = try await gate.enter(multi); isIn = true; return pass }
        try await Task.sleep(for: .milliseconds(100))
        #expect(!isIn)
        gate.leave(first)
        gate.leave(try await second.value)
        #expect(isIn)
        // One job reaches several servers with the same path at the same time.
        #expect(!TransferGate.Pass(multi).conflicts(with: TransferGate.Pass(multi)))
    }

    @Test func neverReplacesALink() async throws {
        let engine = try await engine()
        try write(Data("secret".utf8), remote + "/real")
        try files.createSymbolicLink(atPath: remote + "/link", withDestinationPath: remote + "/real")
        try write(Data("x".utf8), local.path + "/x")
        let failure = await #expect(throws: TransferError.self) {
            try await engine.upload(local.path + "/x", to: remote + "/link", options: TransferOptions(policy: .overwrite, retries: 0), report: { _ in })
        }
        #expect(failure?.kind == .link)
        #expect(try String(contentsOfFile: remote + "/real", encoding: .utf8) == "secret")
    }

    @Test func keepsTheQueueOnDisk() throws {
        let file = local.appendingPathComponent("queue.json")
        let job = TransferJob(direction: .upload, source: "/a/b", destination: "/c/b", options: TransferOptions(), targets: [
            .init(id: "one", source: "/a/b", destination: "/c/b"), .init(id: "two", source: "/a/b", destination: "/c/b"),
        ])
        let next = TransferQueue(file)
        do {
            let queue = TransferQueue(file)
            try queue.add([job])
            #expect(queue.claim(job.id, "one") && !queue.claim(job.id, "one"))
            queue.update(job.id, "one", .running, bytes: 5, total: 10)
            #expect(try queue.job(job.id)?.state == .running)
            // Another Sutty that runs at the same time leaves alone what this one copies or has waiting.
            #expect(try next.unfinished().isEmpty && !next.claim(job.id, "one") && !next.claim(job.id, "two"))
            #expect(try next.job(job.id)?.targets.map(\.state) == [.running, .pending])
            #expect(queue.isClaimed(job.id, "one"))
        }
        // After that one has ended nobody works on it.
        #expect(try next.unfinished().first?.targets.map(\.state) == [.interrupted, .pending])
        next.update(job.id, "one", .completed, result: TransferResult(files: 1))
        next.update(job.id, "one", .running, bytes: 1, phase: .transferring)
        #expect(try next.job(job.id)?.targets.first?.state == .completed)
        next.update(job.id, "two", .completed, result: TransferResult(skipped: 1))
        #expect(try next.job(job.id)?.state == .completed)
        #expect(try next.removeCompleted() == 1 && next.all().isEmpty)
        // One that failed can be forgotten too, but not while somebody works on it.
        try next.add([job])
        next.update(job.id, "one", .failed, error: Bilingual("gone"))
        #expect(try !next.remove(job.id), "The other server still waits")
        #expect(next.cancelUnclaimed(job.id, "two") && next.claim(job.id, "one"))
        #expect(try !next.remove(job.id) && next.all().count == 1)
        next.release(job.id, "one")
        // What another Sutty has done in the meantime counts.
        let other = TransferQueue(file)
        other.update(job.id, "one", .running)
        #expect(try !next.remove(job.id) && next.job(job.id)?.state == .running)
        other.update(job.id, "one", .failed, error: Bilingual("gone"))
        #expect(try next.remove(job.id) && TransferQueue(file).all().isEmpty)
        try Data("not json".utf8).write(to: file)
        let fresh = TransferQueue(file)
        try fresh.add([job])
        #expect(try fresh.all().count == 1 && String(contentsOf: #require(fresh.damaged), encoding: .utf8) == "not json")
    }

    /// Two Suttys share the file. Neither writes over what the other has saved since, and what one has paused the other can take.
    @Test func twoSuttysKeepWhatTheOtherSaved() throws {
        let file = local.appendingPathComponent("shared-queue.json"), one = TransferQueue(file), two = TransferQueue(file)
        func job(_ name: String) -> TransferJob {
            TransferJob(direction: .upload, source: "/a/\(name)", destination: "/c/\(name)", options: TransferOptions(),
                        targets: [.init(id: "server", source: "/a/\(name)", destination: "/c/\(name)")])
        }
        let first = job("first"), second = job("second")
        try one.add([first])
        #expect(try two.all().map(\.id) == [first.id] && one.claim(first.id, "server"))
        one.update(first.id, "server", .running, bytes: 1, total: 2)
        try two.add([second])
        #expect(try two.job(first.id)?.state == .running && one.all().map(\.id) == [first.id, second.id])
        one.update(first.id, "server", .paused)
        one.release(first.id, "server")
        #expect(two.claim(first.id, "server") && !one.claim(first.id, "server"))
        two.release(first.id, "server")
    }

    /// The server of a transfer that waits can be gone for good. It is given up without a connection, and only then forgotten.
    @MainActor @Test func aWaitingTransferNeedsNoServerToBeCancelled() async throws {
        let queue = TransferQueue(local.appendingPathComponent("queue.json")), center = TransferCenter(queue)
        let job = TransferJob(direction: .upload, source: "/a/b", destination: "/c/b", options: TransferOptions(), targets: [.init(id: "gone", source: "/a/b", destination: "/c/b")])
        try queue.add([job])
        for state in [TransferJob.State.running, .paused] {
            queue.update(job.id, "gone", state)
            center.refresh()
            #expect(center.can(.cancel, center.jobs[0]) == (state == .paused) && !center.jobs[0].isRemovable && !center.can(.resume, center.jobs[0]))
        }
        _ = await center.run(.cancel, job.id)
        #expect(try queue.job(job.id)?.state == .cancelled)
        #expect(try center.remove(job.id) && center.jobs.isEmpty)
    }

    /// Saved reasons still follow the language when the queue is read again. Older records have just one string.
    @MainActor @Test func savedTransferFailuresKeepBothLanguages() throws {
        let file = local.appendingPathComponent("failures.json"), queue = TransferQueue(file)
        let job = TransferJob(direction: .download, source: "/gone", destination: "/local/gone", options: TransferOptions(),
                              targets: [.init(id: "one", source: "/gone", destination: "/local/gone")])
        try queue.add([job])
        let reason = SFTPError(.missing, job.source).reason
        queue.update(job.id, "one", .failed, error: reason)
        let restored = TransferQueue(file)
        #expect(try restored.job(job.id)?.targets.first?.failure == reason)
        restored.update(job.id, "one", .running)
        #expect(try queue.job(job.id)?.targets.first?.failure == nil)
        restored.update(job.id, "one", .failed, error: Bilingual("original"))
        #expect(try queue.job(job.id)?.targets.first?.failure == Bilingual("original"))
        #expect(try !String(contentsOf: file, encoding: .utf8).contains("errorKorean"))
        let fold = QueueFold()
        fold.follow(TransferCenter(queue))
        #expect(!fold.isOpen, "Old errors are history, not new transfers")
    }

    /// The queue below the files is one line that tells what goes on. A new transfer opens it, and what the user closed stays closed until the next one.
    @MainActor @Test func theQueueLineOpensForANewTransferOnly() throws {
        let queue = TransferQueue(local.appendingPathComponent("fold.json")), center = TransferCenter(queue), fold = QueueFold()
        func job(_ name: String) -> TransferJob {
            TransferJob(direction: .upload, source: "/a/\(name)", destination: "/c/\(name)", options: TransferOptions(),
                        targets: [.init(id: "one", source: "/a/\(name)", destination: "/c/\(name)")])
        }
        fold.follow(center)
        #expect(!fold.isOpen && QueueSection.summary(center.jobs) == T("진행 중인 전송 없음", "No active transfers"))
        let first = job("first")
        try queue.add([first])
        center.refresh()
        fold.follow(center)
        #expect(fold.isOpen && QueueSection.summary(center.jobs) == T("진행 중 1", "1 active"))
        fold.isOpen = false
        queue.update(first.id, "one", .paused)
        center.refresh()
        fold.follow(center)
        #expect(!fold.isOpen && QueueSection.summary(center.jobs) == T("이어받기 대기 1", "1 to resume"))
        let second = job("second")
        try queue.add([second])
        center.refresh()
        fold.follow(center)
        #expect(fold.isOpen)

        fold.isOpen = false
        queue.update(second.id, "one", .running)
        center.refresh()
        fold.follow(center)
        #expect(!fold.isOpen, "Progress on the same job must respect the user's choice")
        queue.update(second.id, "one", .completed)
        try queue.add([job("third")])
        center.refresh()
        fold.follow(center)
        #expect(fold.isOpen, "A different job started between refreshes even though one job is still active")

        // A tiny file can finish or fail before the first refresh.
        for state in [TransferJob.State.completed, .failed] {
            fold.isOpen = false
            let quick = job("quick")
            try queue.add([quick])
            queue.update(quick.id, "one", state)
            center.refresh()
            fold.follow(center)
            #expect(fold.isOpen, "Even a short transfer opens the queue")
            fold.isOpen = false
            center.refresh()
            fold.follow(center)
            #expect(!fold.isOpen)
        }
    }

    @Test @MainActor func letsOnlySafePairsRunTogether() {
        func pass(_ direction: TransferDirection, _ local: String, _ remote: String, _ policy: ConflictPolicy = .ask) -> TransferGate.Pass {
            let (from, to) = direction == .upload ? (local, remote) : (remote, local)
            return TransferGate.Pass(TransferJob(direction: direction, source: from, destination: to, options: TransferOptions(policy: policy), targets: []))
        }
        #expect(!pass(.upload, "/a", "/r/a").conflicts(with: pass(.upload, "/a", "/r/b")))
        #expect(pass(.upload, "/a", "/r").conflicts(with: pass(.upload, "/b", "/r/b")))
        #expect(pass(.download, "/a", "/r/a").conflicts(with: pass(.upload, "/A/x", "/r/b")))
        #expect(!pass(.download, "/a", "/r/a").conflicts(with: pass(.download, "/b", "/r/a")))
        #expect(pass(.upload, "/a", "/r/a", .rename).conflicts(with: pass(.upload, "/b", "/s")))
    }
}

final class Collector<Value>: @unchecked Sendable {
    private let lock = NSLock()
    private var list: [Value] = []
    var values: [Value] { lock.withLock { list } }
    func add(_ value: Value) { lock.withLock { list.append(value) } }
    func reset() { lock.withLock { list = [] } }
}
