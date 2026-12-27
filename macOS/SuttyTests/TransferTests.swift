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
        let run: @Sendable (@escaping TransferEngine.Report) async throws -> TransferResult = { report in
            direction == .upload ? try await engine.upload(from, to: to, options: TransferOptions(), report: report)
                : try await engine.download(from, to: to, options: TransferOptions(), report: report)
        }
        let halfway = Collector<Int64>()
        let first = Task { try await run { if $0.phase == .transferring { halfway.add($0.bytes) } } }
        while (halfway.values.last ?? 0) < 8_000_000 { try await Task.sleep(for: .milliseconds(2)) }
        first.cancel()
        await #expect(throws: (any Error).self) { try await first.value }
        #expect(!files.fileExists(atPath: to))
        #expect(try leftovers((to as NSString).deletingLastPathComponent).count == 1)
        let result = try await run { _ in }
        #expect(result.resumed >= 4_000_000 && result.resumed < 60_000_000)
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

    @Test func copiesFoldersAndLeavesLinksOut() async throws {
        let engine = try await engine()
        let folder = local.appendingPathComponent("tree/inner/empty")
        try files.createDirectory(at: folder, withIntermediateDirectories: true)
        for number in 0..<20 { try write(data(1_000 + number, UInt8(number)), local.path + "/tree/inner/f\(number)") }
        try files.createSymbolicLink(atPath: local.path + "/tree/link", withDestinationPath: "/etc/passwd")
        let up = try await engine.upload(local.path + "/tree", to: remote + "/tree", options: TransferOptions(), report: { _ in })
        #expect(up.files == 20)
        #expect(files.fileExists(atPath: remote + "/tree/inner/empty"))
        #expect(!files.fileExists(atPath: remote + "/tree/link"))
        try files.createSymbolicLink(atPath: remote + "/tree/link", withDestinationPath: "/etc/passwd")
        let down = try await engine.download(remote + "/tree", to: local.path + "/copy", options: TransferOptions(), report: { _ in })
        #expect(down.files == 20)
        #expect(files.contentsEqual(atPath: local.path + "/copy/inner", andPath: local.path + "/tree/inner"))
        #expect(!files.fileExists(atPath: local.path + "/copy/link"))
        await #expect(throws: TransferError.self) {
            try await engine.download(remote + "/tree/link", to: local.path + "/passwd", options: TransferOptions(retries: 0), report: { _ in })
        }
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
        let queue = TransferQueue(file)
        let job = TransferJob(direction: .upload, source: "/a/b", destination: "/c/b", options: TransferOptions(), targets: [
            .init(id: "one", source: "/a/b", destination: "/c/b"), .init(id: "two", source: "/a/b", destination: "/c/b"),
        ])
        try queue.add([job])
        #expect(queue.claim(job.id, "one") && !queue.claim(job.id, "one"))
        queue.update(job.id, "one", .running, bytes: 5, total: 10)
        #expect(try queue.job(job.id)?.state == .running)
        // After a restart nobody works on it.
        let next = TransferQueue(file)
        #expect(try next.unfinished().first?.targets.map(\.state) == [.interrupted, .pending])
        next.update(job.id, "one", .completed, result: TransferResult(files: 1))
        next.update(job.id, "one", .running, bytes: 1, phase: .transferring)
        #expect(try next.job(job.id)?.targets.first?.state == .completed)
        next.update(job.id, "two", .completed, result: TransferResult(skipped: 1))
        #expect(try next.job(job.id)?.state == .completed)
        #expect(try next.removeCompleted() == 1 && next.all().isEmpty)
        try Data("not json".utf8).write(to: file)
        #expect(throws: (any Error).self) { try TransferQueue(file).add([job]) }
        #expect(try String(contentsOf: file, encoding: .utf8) == "not json")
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
}
