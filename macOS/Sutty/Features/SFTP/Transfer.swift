import CryptoKit
import Foundation

enum TransferDirection: String, Codable, Sendable { case upload = "Upload", download = "Download" }

enum TransferPhase: String, Codable, Sendable {
    case enumerating = "Enumerating", preparing = "Preparing", transferring = "Transferring", verifying = "Verifying"
    case retrying = "Retrying", promoting = "Promoting", completed = "Completed"

    static func title(_ phase: TransferPhase?, fraction: Double) -> Bilingual {
        switch phase {
        case .enumerating: Bilingual("파일 확인 중", "Listing files")
        case .preparing: Bilingual("준비 중", "Preparing")
        case .verifying: Bilingual("검증 중", "Verifying")
        case .promoting, .completed: Bilingual("최종 반영 중", "Finalizing")
        case .retrying: Bilingual("재시도 중", "Retrying")
        default: fraction >= 1 ? Bilingual("데이터 전송됨 · 완료 확인 중", "Data transferred · awaiting completion")
            : Bilingual("데이터 전송 중", "Transferring data")
        }
    }

    static func result(transferred: Int, skipped: Int, resumed: Int64, links: Int = 0) -> Bilingual {
        let result = result(transferred, skipped, resumed)
        // Links in a folder are left out. Without this the folder looks as if all of it had arrived.
        guard links > 0 else { return result }
        return Bilingual("\(result.korean) · 링크 \(links.formatted())개 제외", "\(result.english) · \(links.formatted()) link(s) left out")
    }

    private static func result(_ transferred: Int, _ skipped: Int, _ resumed: Int64) -> Bilingual {
        if skipped > 0, transferred == 0 { return Bilingual("건너뜀", "Skipped") }
        let status = skipped > 0 ? Bilingual("완료 \(transferred) · 건너뜀 \(skipped)", "Completed \(transferred) · skipped \(skipped)")
            : Bilingual("최종 반영 완료", "Completed")
        guard resumed > 0 else { return status }
        return Bilingual("\(status.korean) · 재개 \(resumed.formatted()) B", "\(status.english) · resumed \(resumed.formatted()) B")
    }
}

enum ConflictPolicy: String, Codable, CaseIterable, Sendable {
    case ask = "Ask", overwrite = "Overwrite", skip = "Skip", rename = "Rename", newerOnly = "NewerOnly"
}

struct TransferOptions: Codable, Equatable, Sendable {
    var policy = ConflictPolicy.ask
    var resumes = true
    /// Compares the SHA-256 of both files before the new one gets its name.
    var verifies = true
    var retries = 3

    init(policy: ConflictPolicy = .ask, resumes: Bool = true, verifies: Bool = true, retries: Int = 3) {
        (self.policy, self.resumes, self.verifies, self.retries) = (policy, resumes, verifies, min(max(retries, 0), 10))
    }

    init(_ settings: AppSettings, policy: ConflictPolicy) {
        self.init(policy: policy, verifies: settings.sftpVerificationMode == "Sha256",
                  retries: settings.sftpRetryEnabled ? settings.sftpRetryCount : 0)
    }
}

struct TransferProgress: Sendable {
    var phase: TransferPhase
    var bytes: Int64 = 0
    var total: Int64 = 0
    var fraction: Double { total > 0 ? min(max(Double(bytes) / Double(total), 0), 1) : phase == .completed ? 1 : 0 }
}

struct TransferResult: Equatable, Sendable {
    var files = 0
    var skipped = 0
    var bytes: Int64 = 0
    var resumed: Int64 = 0
    /// The links in a folder, which are not copied.
    var links = 0
    var sha256: String?
    /// The name it got, which the rename policy may have changed.
    var destination = ""
}

/// What went wrong with the files themselves, not with the server.
struct TransferError: LocalizedError, Equatable {
    enum Kind {
        case changed, mismatch, conflict, unsafeName, link, other
        /// Others could read a private file on this server.
        case exposed
        /// What an earlier run has copied cannot be gone on with for certain.
        case unresumable
        /// The user was asked and does not want it.
        case declined
    }
    let kind: Kind
    let reason: Bilingual
    /// The name it is about.
    let path: String
    init(_ kind: Kind, _ korean: String, _ english: String, path: String = "") { (self.kind, reason, self.path) = (kind, Bilingual(korean, english), path) }
    var errorDescription: String? { reason.plain }
}

extension Bilingual {
    /// Keep Sutty's two descriptions until display. A system or server message has only its original text.
    init(transferError error: Error) {
        switch error {
        case let error as SFTPError: self = error.reason
        case let error as TransferError: self = error.reason
        case let error as ConnectionFailure: self = error.reason
        default: self.init(error.localizedDescription)
        }
    }
}

/// What only the user can decide while a transfer runs.
struct TransferDecisions: Sendable {
    /// What to do with a name that is taken. Nil gives up the transfer. Without this a conflict is an error.
    var conflict: (@Sendable (_ path: String, _ isFolder: Bool) async -> ConflictPolicy?)?
    /// Whether a private file may go to a server where others could read it.
    var exposure: @Sendable (_ path: String) async -> Bool
    /// Whether to copy the file from its beginning, as it cannot be gone on with.
    var restart: @Sendable (_ reason: Bilingual) async -> Bool
}

/// Copies files and folders over SFTP. A file first gets a temporary name beside its final one and
/// takes the final name when it is complete, so a broken transfer never leaves half a file there.
struct TransferEngine: Sendable {
    typealias Report = @Sendable (TransferProgress) -> Void

    private static let bufferSize = 512 * 1024
    private static let maximumEntries = 100_000
    private static let maximumDepth = 256

    let connection: SSHConnection
    /// Tells the partial files of one account on one server from those of another.
    let scope: String
    /// What an earlier run of the same job has copied. Keeping both of two files, it would copy them again under new names.
    var finished: FinishedFiles?
    var decisions: TransferDecisions?
    /// The user goes on with an earlier run. Then nothing starts from its beginning unless the user says so.
    var continues = false
    /// The earlier run had copied some of this one file. For a folder it tells nothing about any single file, and does not count.
    var expectsPartial = false
    /// Where the earlier run has put the folder, which can be a new name.
    var folder: String?
    /// Tells the place of a folder as soon as it is chosen, so that a later run finds it.
    var onFolder: @Sendable (String) -> Void = { _ in }
    /// Gives a file a new name on this Mac, or refuses if the name is taken. Not every disk can do that.
    var renameToNew: @Sendable (_ file: String, _ name: String) -> Int32 = { renamex_np($0, $1, UInt32(RENAME_EXCL)) }

    // MARK: Whole transfers

    func upload(_ local: String, to remote: String, options: TransferOptions, report: @escaping Report) async throws -> TransferResult {
        let source = URL(fileURLWithPath: local)
        var destination = RemotePath.normalized(remote)
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: source.path, isDirectory: &isFolder) else {
            throw TransferError(.other, "업로드 원본이 더 이상 존재하지 않습니다.", "The upload source no longer exists.")
        }
        guard try FileManager.default.attributesOfItem(atPath: source.path)[.type] as? FileAttributeType != .typeSymbolicLink else {
            throw TransferError(.link, "심볼릭 링크는 올리지 않습니다: \(source.path)", "Symbolic-link uploads are not followed: \(source.path)")
        }
        let channel = Channel(connection)
        defer { channel.close() }
        var folders: [String] = [], files = [(path: "", size: try Self.size(source))], links = 0, places: [Data: String] = [:]
        if isFolder.boolValue {
            guard let chosen = try await place(destination, options, exists: { path in
                try await retrying(channel, options, report) { sftp, _ in try sftp.attributesIfPresent(path, followingLinks: false) != nil }
            }) else { return TransferResult(skipped: 1, destination: destination) }
            destination = chosen
            report(TransferProgress(phase: .enumerating))
            (folders, files, links) = try Self.contents(of: source)
            let (all, wanted) = (folders, files)
            places = try await retrying(channel, options, report) { sftp, _ in
                try Self.makeFolder(chosen, sftp, mode: Self.mode(source))
                var names = RemoteNames(chosen)
                for folder in all { try Self.makeFolder(names.place(folder, sftp), sftp, mode: Self.mode(source.appendingPathComponent(folder))) }
                for file in wanted { _ = try names.place(file.path, sftp) }
                return names.places
            }
        }
        let root = destination
        return try await copy(files, links, options, report) { file, options, permits, report in
            let target = places[Data(file.path.utf8)] ?? root, promotion = Promotion()
            return try await retrying(channel, options, report) { sftp, report in
                let source = file.path.isEmpty ? source : source.appendingPathComponent(file.path)
                return try once(file.path, options, of: { try Self.localStamp(source.path) }, copied: { try Self.remoteStamp($0, sftp) }, compared: {
                    report(TransferProgress(phase: .verifying, total: file.size))
                    return try Self.sameContent(source, $0, sftp)
                }) {
                    try uploadFile(source, to: target, options, permits, promotion, sftp, report)
                }
            }
        }
    }

    func download(_ remote: String, to local: String, options: TransferOptions, report: @escaping Report) async throws -> TransferResult {
        let source = RemotePath.normalized(remote)
        var destination = URL(fileURLWithPath: local).standardizedFileURL
        let channel = Channel(connection)
        defer { channel.close() }
        let attributes = try await retrying(channel, options, report) { sftp, _ in try sftp.attributes(source, followingLinks: false) }
        guard !attributes.isLink else { throw Self.link(source) }
        var files = [(path: "", size: Int64(attributes.size))], links = 0, places: [Data: URL] = [:]
        if attributes.isDirectory {
            guard let chosen = try await place(destination.path, options, exists: { (try? FileManager.default.attributesOfItem(atPath: $0)) != nil }) else {
                return TransferResult(skipped: 1, destination: destination.path)
            }
            destination = URL(fileURLWithPath: chosen)
            report(TransferProgress(phase: .enumerating))
            let tree = try await retrying(channel, options, report) { sftp, _ in try Self.tree(source, sftp) }
            try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Self.makeFolder(destination, attributes)
            let tellsCase = try? destination.resourceValues(forKeys: [.volumeSupportsCaseSensitiveNamesKey]).volumeSupportsCaseSensitiveNames
            places = try Self.places(tree, in: destination, tellsCase: tellsCase ?? false)
            for entry in tree where entry.item.attributes.isDirectory { try Self.makeFolder(places[Data(entry.path.utf8)] ?? destination, entry.item.attributes) }
            links = tree.count { $0.item.attributes.isLink }
            // Links and devices are not files to copy.
            files = tree.filter { !$0.item.attributes.isDirectory && !$0.item.attributes.isLink && $0.item.attributes.isFile }
                .map { ($0.path, Int64($0.item.attributes.size)) }
        }
        let root = destination
        return try await copy(files, links, options, report) { file, options, permits, report in
            let target = places[Data(file.path.utf8)] ?? root
            return try await retrying(channel, options, report) { sftp, report in
                let source = file.path.isEmpty ? source : RemotePath.join(source, file.path)
                return try once(file.path, options, of: { try Self.remoteStamp(source, sftp) }, copied: { try Self.localStamp($0) }, compared: {
                    report(TransferProgress(phase: .verifying, total: file.size))
                    return try Self.sameContent(URL(fileURLWithPath: $0), source, sftp)
                }) {
                    try downloadFile(source, to: target, options, permits, sftp, report)
                }
            }
        }
    }

    // MARK: Decisions

    /// What the user has allowed for one file. A copy that starts over can still go on after a lost channel.
    /// An earlier run had copied some of the file if `expectsPartial` is set.
    private struct Permits: Sendable { var exposes = false, startsOver = false, expectsPartial = false }

    /// Whether this very run has begun to give a file its final name. If the answer of the server is lost, the next try finds
    /// its own file there, which is no conflict. Only the tries of one file share it, one after the other.
    private final class Promotion: @unchecked Sendable { var hasBegun = false }

    /// Asks when a file meets something that only the user can decide, and then tries that file once more with the answer.
    private func deciding(_ options: TransferOptions, expectsPartial: Bool, _ body: (TransferOptions, Permits) async throws -> TransferResult) async throws -> TransferResult {
        var options = options, permits = Permits(expectsPartial: expectsPartial)
        while true {
            do { return try await body(options, permits) } catch let error as TransferError {
                guard let decisions else { throw error }
                switch error.kind {
                case .conflict where options.policy == .ask:
                    guard let ask = decisions.conflict else { throw error }
                    guard let policy = await ask(error.path, false), policy != .ask else { throw Self.declined }
                    options.policy = policy
                case .exposed where !permits.exposes:
                    guard await decisions.exposure(error.path) else { throw Self.declined }
                    permits.exposes = true
                case .unresumable where !permits.startsOver:
                    guard await decisions.restart(error.reason) else { throw error }
                    permits.startsOver = true
                default: throw error
                }
                try Task.checkCancellation()
            }
        }
    }

    private static let declined = TransferError(.declined, "취소했습니다.", "Cancelled.")

    /// Where a folder goes. If its name is taken and both are to be kept, it gets a new name once and as a whole, and what is in it
    /// keeps its names. A later run goes on in the same folder. Nil leaves the folder out.
    private func place(_ wanted: String, _ options: TransferOptions, exists: (String) async throws -> Bool) async throws -> String? {
        // The record is a file on this Mac. It names this folder, a numbered one beside it, or nothing.
        if let folder, folder == wanted || folder.hasPrefix(wanted + " (") && folder.hasSuffix(")")
            && Int(folder.dropFirst(wanted.count + 2).dropLast()) != nil { return folder }
        var chosen = wanted
        if options.policy == .ask || options.policy == .rename, try await exists(wanted) {
            var policy = options.policy
            if policy == .ask, let ask = decisions?.conflict {
                guard let answer = await ask(wanted, true) else { throw Self.declined }
                if answer == .skip { return nil }
                policy = answer
            }
            if policy == .rename {
                var index = 1
                while try await exists("\(wanted) (\(index))") {
                    index += 1
                    guard index < 10_000 else {
                        throw TransferError(.other, "사용할 수 있는 이름을 찾지 못했습니다: \(wanted)", "Could not find an available name for: \(wanted)")
                    }
                }
                chosen = "\(wanted) (\(index))"
            }
        }
        onFolder(chosen)
        return chosen
    }

    /// Why an earlier run cannot be gone on with, or nil if there is none or nothing of it was copied.
    private func doubt(_ known: PartialFiles.Record?, _ now: PartialFiles.Record, hasPartial: Bool, expectsPartial: Bool, _ name: String) -> TransferError? {
        guard continues else { return nil }
        func error(_ korean: String, _ english: String) -> TransferError {
            TransferError(.unresumable, "'\(name)'을(를) 이어받을 수 없습니다. \(korean) 처음부터 다시 전송해야 합니다.",
                          "'\(name)' cannot be resumed. \(english) It has to be transferred again from the beginning.", path: name)
        }
        guard let known else {
            return hasPartial ? error("이어받기 기록이 없어 임시 파일을 확인할 수 없습니다.", "Without its resume record the temporary file cannot be trusted.")
                : expectsPartial ? error("이어받기 기록과 임시 파일이 없습니다.", "Its resume record and its temporary file are gone.") : nil
        }
        if (known.size, known.modified) != (now.size, now.modified) { return error("중단된 뒤 원본 파일이 바뀌었습니다.", "The source has changed since.") }
        return hasPartial ? error("임시 파일이 원본과 맞지 않습니다.", "The temporary file does not fit the source.") : error("임시 파일이 없습니다.", "Its temporary file is gone.")
    }

    /// Whether a file that is there already, with the same size and time, may be the one to copy. It is then compared.
    /// - Parameter hasPromoted: An earlier try of this run may have put it there.
    private func mayBeDone(_ options: TransferOptions, hasPromoted: Bool = false) -> Bool {
        // An earlier run that ended without notice did not say which files it had finished.
        guard options.verifies || continues || hasPromoted else { return false }
        return switch options.policy {
        case .overwrite: true
        // For a new transfer a taken name is a conflict, also with the same content. What to do is up to the user.
        case .ask: continues || hasPromoted
        case .rename: continues && folder != nil
        case .skip, .newerOnly: false
        }
    }

    private func copy(
        _ files: [(path: String, size: Int64)], _ links: Int, _ options: TransferOptions, _ report: @escaping Report,
        _ one: ((path: String, size: Int64), TransferOptions, Permits, @escaping Report) async throws -> TransferResult
    ) async throws -> TransferResult {
        let total = files.reduce(0) { $0 + $1.size }
        var result = TransferResult()
        result.links = links
        var done: Int64 = 0
        for file in files {
            try Task.checkCancellation()
            let before = done
            let copied = try await deciding(options, expectsPartial: expectsPartial && file.path.isEmpty) { options, permits in
                try await one(file, options, permits) { progress in
                    report(TransferProgress(phase: progress.phase, bytes: min(total, before + progress.bytes), total: total))
                }
            }
            done += file.size
            result.files += copied.files
            result.skipped += copied.skipped
            result.bytes += copied.bytes
            result.resumed += copied.resumed
            if files.count == 1 { (result.sha256, result.destination) = (copied.sha256, copied.destination) }
        }
        report(TransferProgress(phase: .completed, bytes: total, total: total))
        return result
    }

    /// Copies a file unless this job has done so already and neither the file nor its copy has changed since.
    /// - Parameter compared: The hash of both, or nil if they differ. Size and time alone can stay while the content changes.
    private func once(_ path: String, _ options: TransferOptions, of source: () throws -> FinishedFiles.Stamp?,
                      copied: (String) throws -> FinishedFiles.Stamp?, compared: (String) throws -> String?,
                      _ copy: () throws -> TransferResult) throws -> TransferResult {
        // Read before the copy: what is added to a log meanwhile is not in it.
        guard let finished, let before = try source() else { return try copy() }
        if let file = finished.file(path), file.source == before, try copied(file.destination) == file.copy {
            let hash = try options.verifies ? compared(file.destination) : file.sha256
            if hash != nil || !options.verifies {
                return TransferResult(files: 1, bytes: before.size, resumed: before.size, sha256: hash, destination: file.destination)
            }
        }
        let result = try copy()
        // One that was left out has not been copied. A lost connection here must not copy the file a second time.
        if result.files == 1, let after = try? copied(result.destination) {
            finished.add(.init(path: path, destination: result.destination, sha256: result.sha256, source: before, copy: after))
        }
        return result
    }

    private static func localStamp(_ path: String) throws -> FinishedFiles.Stamp? {
        var info = stat()
        guard lstat(path, &info) == 0, info.st_mode & S_IFMT == S_IFREG else { return nil }
        let (size, modified) = try stamp(URL(fileURLWithPath: path))
        return .init(size: size, modified: modified)
    }

    private static func remoteStamp(_ path: String, _ sftp: SFTPSession) throws -> FinishedFiles.Stamp? {
        guard let there = try sftp.attributesIfPresent(path, followingLinks: false), there.isFile else { return nil }
        return .init(size: Int64(there.size), modified: there.modified)
    }

    // MARK: Trying again

    /// The SFTP channel of one transfer. Browsing uses another, so it never waits for a big file.
    private final class Channel: @unchecked Sendable {
        let connection: SSHConnection
        private var session: SFTPSession?
        init(_ connection: SSHConnection) { self.connection = connection }

        func ready() async throws -> SFTPSession {
            if let session, session.isOpen { return session }
            let opened = try await SFTPSession.open(on: connection)
            session = opened
            return opened
        }

        func close() {
            session?.close()
            session = nil
        }
    }

    private func retrying<Result: Sendable>(
        _ channel: Channel, _ options: TransferOptions, _ report: @escaping Report,
        _ body: @escaping @Sendable (SFTPSession, @escaping Report) throws -> Result
    ) async throws -> Result {
        var attempt = 0
        while true {
            try Task.checkCancellation()
            do {
                return try await channel.ready().perform { try body($0, report) }
            } catch {
                if Task.isCancelled { throw CancellationError() }
                guard attempt < options.retries, connection.isOpen, Self.mayPass(error) else { throw error }
                report(TransferProgress(phase: .retrying))
                channel.close()
                try await Task.sleep(for: .milliseconds(min(30_000, 500 << attempt)))
                attempt += 1
            }
        }
    }

    /// True for a problem that another try can solve.
    private static func mayPass(_ error: Error) -> Bool {
        switch error {
        case let error as SFTPError:
            switch error.code {
            case .lost, .other: true
            default: false
            }
        case let error as TransferError: error.kind == .mismatch || error.kind == .changed
        case let error as ConnectionFailure: !error.isCancelled
        case is CancellationError: false
        default: (error as NSError).code != NSFileWriteOutOfSpaceError && (error as NSError).code != NSFileWriteNoPermissionError
        }
    }

    // MARK: One file

    private func uploadFile(_ source: URL, to requested: String, _ options: TransferOptions, _ permits: Permits, _ promotion: Promotion,
                            _ sftp: SFTPSession, _ report: Report) throws -> TransferResult {
        var destination = requested
        let (size, modified) = try Self.stamp(source)
        try Self.makeFolder(RemotePath.parent(destination), sftp)
        var id = PartialFiles.id(scope, .upload, source.path, destination)
        var partial = PartialFiles.name(destination, id)
        var existing: RemoteAttributes?
        if let attributes = try sftp.attributesIfPresent(destination, followingLinks: false) {
            let isLink = attributes.isLink
            guard !attributes.isDirectory || options.policy == .skip || options.policy == .rename else {
                throw TransferError(.conflict, "같은 이름의 원격 폴더가 있습니다: \(destination)", "A remote directory already exists: \(destination)", path: destination)
            }
            if mayBeDone(options, hasPromoted: promotion.hasBegun), attributes.isFile,
               attributes.size == UInt64(size), attributes.modified == modified,
               let hash = try Self.sameContent(source, destination, sftp) {
                try? sftp.removeFile(partial)
                PartialFiles.shared.forget(id)
                report(TransferProgress(phase: .transferring, bytes: size, total: size))
                return TransferResult(files: 1, bytes: size, resumed: size, sha256: hash, destination: destination)
            }
            switch options.policy {
            case .skip, .newerOnly where modified <= attributes.modified ?? .distantPast:
                report(TransferProgress(phase: .transferring, bytes: size, total: size))
                return TransferResult(skipped: 1, destination: destination)
            case .overwrite, .newerOnly:
                guard !isLink else {
                    throw TransferError(.link, "심볼릭 링크 대상은 교체할 수 없습니다.", "Cannot replace a symbolic-link destination.")
                }
                guard attributes.isFile else {
                    throw TransferError(.other, "일반 파일만 교체할 수 있습니다.", "Only regular files can be replaced.")
                }
                // The new file could not get the mode of the old one.
                guard attributes.mode != nil else { throw Self.unknownMode(destination) }
                existing = attributes
            case .rename:
                destination = try Self.freeName(destination) { try sftp.attributesIfPresent($0, followingLinks: false) != nil }
                id = PartialFiles.id(scope, .upload, source.path, destination)
                partial = PartialFiles.name(destination, id)
            case .ask:
                throw TransferError(.conflict, "같은 이름의 항목이 이미 있습니다: \(destination)", "A transfer conflict requires a decision: \(destination)", path: destination)
            }
        }

        var record = PartialFiles.Record(partial: partial, size: size, modified: modified)
        var offset: Int64 = 0
        if options.resumes {
            let known = PartialFiles.shared.record(id)
            let left = known != nil || continues ? try sftp.attributesIfPresent(partial, followingLinks: false) : nil
            if let known, known.isSame(record), let left, left.isFile, left.size <= UInt64(size) {
                offset = Int64(left.size)
                record.mode = known.mode
            } else if !permits.startsOver, let doubt = doubt(known, record, hasPartial: left != nil, expectsPartial: permits.expectsPartial, source.lastPathComponent) { throw doubt }
        }
        if offset == 0 { try? sftp.removeFile(partial) }
        PartialFiles.shared.remember(id, record)
        report(TransferProgress(phase: .transferring, bytes: offset, total: size))
        do {
            let mode = Self.mode(source)
            try sftp.withFile(partial, offset > 0 ? .append : .create, mode: existing == nil ? mode : 0o600) { remote in
                // As with `sftp put`, a new file has the mode of its source, less what the server takes away. That shows
                // only now, while it is empty.
                if existing == nil, record.mode == nil, let given = try Self.told(partial, sftp)?.mode, given & UInt32(mode) != 0 {
                    record.mode = given & UInt32(mode)
                }
                do { try Self.makePrivate(partial, sftp, new: existing == nil ? UInt32(mode) : nil, permits, destination) } catch {
                    // It is still empty, and a server that refuses once will do so again.
                    if offset == 0 { try? sftp.removeFile(partial) }
                    throw error
                }
                PartialFiles.shared.remember(id, record)
                let local = try FileHandle(forReadingFrom: source)
                defer { try? local.close() }
                try local.seek(toOffset: UInt64(offset))
                remote.seek(to: UInt64(offset))
                var sent = offset
                while let data = try local.read(upToCount: Self.bufferSize), !data.isEmpty {
                    try sftp.checkCancelled()
                    try data.withUnsafeBytes { try remote.write($0) }
                    sent += Int64(data.count)
                    report(TransferProgress(phase: .transferring, bytes: min(sent, size), total: size))
                }
                try? remote.synchronize()
            }
            let arrived: RemoteAttributes? = try existing == nil ? Self.told(partial, sftp) : sftp.attributes(partial)
            // Without its size only the comparison below proves that all of it has arrived.
            guard arrived != nil || options.verifies else {
                throw TransferError(.other, "서버가 올린 파일의 크기를 알려 주지 않아 완료를 확인할 수 없습니다. 설정에서 SHA-256 검증을 켠 뒤 다시 시도하세요: \(destination)",
                                    "The server does not tell the size of the uploaded file, so it is not known to be complete. Turn on SHA-256 verification in Settings and try again: \(destination)")
            }
            guard try Self.stamp(source) == (size, modified), arrived.map({ $0.size == UInt64(size) }) ?? true else {
                throw TransferError(.changed, "전송 중 원본 파일이 바뀌었습니다.", "Staged file size does not match the source.")
            }
            var hash: String?
            if options.verifies {
                report(TransferProgress(phase: .verifying, bytes: size, total: size))
                hash = try Self.sameContent(source, partial, sftp)
                if hash == nil {
                    throw TransferError(.mismatch, "SHA-256 검증에 실패했습니다: \(destination)", "SHA-256 verification failed: \(destination)")
                }
            }
            try sftp.checkCancelled()
            report(TransferProgress(phase: .promoting, bytes: size, total: size))
            promotion.hasBegun = true
            try promote(partial, to: destination, replacing: existing, mode: record.mode, modified: modified, sftp)
            PartialFiles.shared.forget(id)
            return TransferResult(files: 1, bytes: size, resumed: offset, sha256: hash, destination: destination)
        } catch {
            if !options.resumes || (error as? TransferError)?.kind == .mismatch || (error as? TransferError)?.kind == .changed {
                try? sftp.removeFile(partial)
                PartialFiles.shared.forget(id)
            }
            throw error
        }
    }

    /// Nobody else may read a file while it arrives. Not every server can do that. What takes the place of another file is then
    /// not written at all. A new one gets what the server gives it, but a private one only if the user agrees.
    /// - Parameter source: The mode of the source of a new file.
    private static func makePrivate(_ partial: String, _ sftp: SFTPSession, new source: UInt32?, _ permits: Permits, _ destination: String) throws {
        // A server may refuse this and still show a file that only its owner can read.
        do { try sftp.setPermissions(0o600, of: partial) } catch let error as SFTPError where error.code != .lost {}
        let given = try told(partial, sftp)?.mode
        if let given, given & 0o077 == 0 { return }
        if let source {
            // Who can read it there but not here. Without a mode that can be anyone.
            let isExposed: Bool = if let given { given & ~source & 0o044 != 0 } else { source & 0o004 == 0 }
            guard isExposed, !permits.exposes else { return }
            throw TransferError(.exposed, "서버에서 다른 사용자가 비공개 파일을 읽을 수 있어 업로드하지 않았습니다: \(destination)",
                                "Others could read this private file on the server, so it was not uploaded: \(destination)", path: destination)
        }
        guard given != nil else { throw unknownMode(partial) }
        throw TransferError(.other, "서버가 임시 파일을 비공개로 만들지 못해 업로드를 중단했습니다: \(partial)",
                            "The server could not make the temporary file private, so nothing was uploaded: \(partial)")
    }

    /// What the server tells about a file that this transfer has just made there, or nil if it refuses to tell. Any other problem
    /// is an error. Nil proves nothing: the mode is then unknown, and so is the size.
    private static func told(_ path: String, _ sftp: SFTPSession) throws -> RemoteAttributes? {
        do { return try sftp.attributes(path) } catch let error as SFTPError where error.code == .denied || error.code == .unsupported { return nil }
    }

    /// A file whose mode the server does not tell may be open to all.
    private static func unknownMode(_ path: String) -> TransferError {
        TransferError(.other, "서버가 파일 권한을 알려 주지 않아 업로드를 중단했습니다: \(path)",
                      "The server does not tell the permissions of the file, so nothing was uploaded: \(path)")
    }

    /// Gives the finished file its owner, mode, time and name.
    private func promote(_ partial: String, to destination: String, replacing existing: RemoteAttributes?, mode: UInt32?, modified: Date, _ sftp: SFTPSession) throws {
        guard let existing else {
            // A new file has what the server gives it if the server takes no mode. It is there all the same.
            do { if let mode, try sftp.attributes(partial).mode != mode { try sftp.setPermissions(mode, of: partial) } } catch let error as SFTPError where error.code != .lost {}
            try? sftp.setModified(modified, of: partial)
            return try sftp.rename(partial, to: destination)
        }
        let staged = try sftp.attributes(partial)
        if staged.user != existing.user || staged.group != existing.group, let user = existing.user, let group = existing.group {
            try? sftp.setOwner(user, group, of: partial)
        }
        if let mode = existing.mode { try sftp.setPermissions(mode, of: partial) }
        // Servers in front of a cloud store refuse this. The file is complete all the same.
        try? sftp.setModified(modified, of: partial)
        let actual = try sftp.attributes(partial)
        guard actual.user == existing.user, actual.group == existing.group, actual.mode == existing.mode else {
            throw TransferError(.other, "서버에서 권한을 확인할 수 없습니다.", "The server did not retain the requested file permissions.")
        }
        // Most servers can exchange the names in one step.
        if try sftp.replace(partial, at: destination) { return }
        let backup = "\(destination).sutty-\(UUID().uuidString.lowercased()).backup"
        try sftp.rename(destination, to: backup)
        do { try sftp.rename(partial, to: destination) } catch {
            try? sftp.rename(backup, to: destination)
            throw error
        }
        try? sftp.removeFile(backup)
    }

    private func downloadFile(_ source: String, to requested: URL, _ options: TransferOptions, _ permits: Permits, _ sftp: SFTPSession,
                              _ report: Report) throws -> TransferResult {
        let attributes = try sftp.attributes(source, followingLinks: false)
        guard !attributes.isLink else {
            throw Self.link(source)
        }
        guard attributes.isFile else { throw TransferError(.other, "일반 파일이 아닙니다: \(source)", "Remote path is not a regular file: \(source)") }
        let size = Int64(attributes.size), modified = attributes.modified ?? Date(timeIntervalSince1970: 0)
        let files = FileManager.default
        var destination = requested
        try files.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
        var replaces = false
        // What a new file gets, or what the file has that will be replaced.
        var mode = Self.localMode(attributes.mode, own: 0o600, usual: 0o666) & ~Self.mask
        if let existing = try? files.attributesOfItem(atPath: destination.path) {
            guard existing[.type] as? FileAttributeType != .typeDirectory || options.policy == .skip || options.policy == .rename else {
                throw TransferError(.conflict, "같은 이름의 폴더가 있습니다: \(destination.path)", "A folder already exists: \(destination.path)", path: destination.path)
            }
            let isFile = existing[.type] as? FileAttributeType == .typeRegular
            let stamp = isFile ? try? Self.stamp(destination) : nil
            if mayBeDone(options), let stamp, stamp == (size, modified),
               let hash = try Self.sameContent(destination, source, sftp) {
                report(TransferProgress(phase: .transferring, bytes: size, total: size))
                return TransferResult(files: 1, bytes: size, resumed: size, sha256: hash, destination: destination.path)
            }
            switch options.policy {
            case .skip, .newerOnly where stamp?.modified ?? .distantFuture >= modified:
                report(TransferProgress(phase: .transferring, bytes: size, total: size))
                return TransferResult(skipped: 1, destination: destination.path)
            case .overwrite, .newerOnly:
                replaces = true
                if isFile, let old = existing[.posixPermissions] as? Int { mode = mode_t(old) & 0o7777 }
            case .rename: destination = URL(fileURLWithPath: try Self.freeName(destination.path) { (try? files.attributesOfItem(atPath: $0)) != nil })
            case .ask:
                throw TransferError(.conflict, "같은 이름의 항목이 이미 있습니다: \(destination.path)",
                                    "A transfer conflict requires a decision: \(destination.path)", path: destination.path)
            }
        }

        // A log can grow meanwhile. What it had at the start is what is copied. Without a size, as in /proc, there is no telling.
        let end = size == 0 ? Int64.max : size
        let id = PartialFiles.id(scope, .download, source, destination.path)
        let partial = URL(fileURLWithPath: PartialFiles.name(destination.path, id))
        let record = PartialFiles.Record(partial: partial.path, size: size, modified: modified)
        var offset: Int64 = 0
        if options.resumes {
            let known = PartialFiles.shared.record(id), length = try? Self.stamp(partial).size
            if known?.isSame(record) == true, let length, length <= size { offset = length }
            else if !permits.startsOver, let doubt = doubt(known, record, hasPartial: length != nil, expectsPartial: permits.expectsPartial, RemotePath.name(source)) { throw doubt }
        }
        if offset == 0 { try? files.removeItem(at: partial) }
        PartialFiles.shared.remember(id, record)
        report(TransferProgress(phase: .transferring, bytes: offset, total: size))
        var keepsPartial = options.resumes
        do {
            // Others must not read a private file while it arrives.
            if offset == 0 {
                let file = open(partial.path, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0o600)
                guard file >= 0 else { throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno)) }
                close(file)
            } else { try Self.setMode(0o600, partial, isPrivate: true) }
            try sftp.withFile(source, .read) { remote in
                let local = try FileHandle(forWritingTo: partial)
                defer { try? local.close() }
                try local.truncate(atOffset: UInt64(offset))
                try local.seekToEnd()
                remote.seek(to: UInt64(offset))
                var buffer = [UInt8](repeating: 0, count: Self.bufferSize)
                var received = offset
                while received < end, case let count = min(try remote.read(into: &buffer), Int(clamping: end - received)), count > 0 {
                    try sftp.checkCancelled()
                    try local.write(contentsOf: buffer[..<count])
                    received += Int64(count)
                    report(TransferProgress(phase: .transferring, bytes: min(received, size), total: size))
                }
                try local.synchronize()
            }
            guard try Self.stamp(partial).size == size else {
                throw TransferError(.changed, "전송 중 원본 파일이 바뀌었습니다.", "Staged file size does not match the source.")
            }
            var hash: String?
            if options.verifies {
                report(TransferProgress(phase: .verifying, bytes: size, total: size))
                hash = try Self.sameContent(partial, source, sftp, first: end)
                if hash == nil {
                    throw TransferError(.mismatch, "SHA-256 검증에 실패했습니다: \(destination.path)", "SHA-256 verification failed: \(destination.path)")
                }
            }
            try sftp.checkCancelled()
            report(TransferProgress(phase: .promoting, bytes: size, total: size))
            try files.setAttributes([.modificationDate: modified], ofItemAtPath: partial.path)
            // Where that is refused, a new file stays private. One that takes the place of another has to be like it.
            do { try Self.setMode(mode, partial) } catch { if replaces { throw error } }
            // The name may have been taken since it was checked. Only a chosen replacement may lose a file.
            let name = Self.newPath(destination)
            var code = (replaces ? Darwin.rename(partial.path, name) : renameToNew(partial.path, name)) == 0 ? 0 : errno
            // A USB stick or a network disk cannot refuse a taken name while it renames. Only who has chosen to replace files
            // may then risk one that has just appeared. For the others the complete partial file stays, even if transfers do not resume.
            if code == ENOTSUP {
                guard options.policy == .overwrite else {
                    keepsPartial = true
                    throw TransferError(.other, "이 디스크에서는 기존 파일을 보호하며 저장할 수 없습니다. '다른 이름으로 다운로드'를 쓰거나 설정의 같은 이름 파일 처리를 '안전하게 덮어쓰기'로 바꾼 뒤 다시 받으세요. 받은 데이터는 이 파일에 보존했습니다: \(partial.path)",
                                        "This disk cannot save a file without the risk of replacing another. Use Download / Save as, or set the file conflict policy in Settings to Safely overwrite, and download again. The received data was kept in this file: \(partial.path)")
                }
                code = Darwin.rename(partial.path, name) == 0 ? 0 : errno
            }
            if code != 0 {
                if code == EEXIST {
                    throw TransferError(.conflict, "같은 이름의 항목이 이미 있습니다: \(destination.path)",
                                        "A transfer conflict requires a decision: \(destination.path)", path: destination.path)
                }
                throw NSError(domain: NSPOSIXErrorDomain, code: Int(code))
            }
            PartialFiles.shared.forget(id)
            return TransferResult(files: 1, bytes: size, resumed: offset, sha256: hash, destination: destination.path)
        } catch {
            if !keepsPartial || (error as? TransferError)?.kind == .mismatch || (error as? TransferError)?.kind == .changed {
                try? files.removeItem(at: partial)
                PartialFiles.shared.forget(id)
            }
            throw error
        }
    }

    // MARK: Helpers

    /// What this process takes away from the mode of a new file.
    private static let mask: mode_t = {
        let mask = umask(0o077)
        umask(mask)
        return mask
    }()

    /// The path for something new on this Mac.
    private static func newPath(_ url: URL) -> String {
        let path = url.path as NSString
        return (path.deletingLastPathComponent as NSString).appendingPathComponent(path.lastPathComponent.composed)
    }

    /// Who may use a file or a folder of this Mac.
    private static func mode(_ item: URL) -> Int {
        let mode = (try? FileManager.default.attributesOfItem(atPath: item.path))?[.posixPermissions] as? Int
        return (mode ?? 0o644) & 0o777
    }

    /// An error unless the file really has the mode afterwards. Only a disk without modes, such as FAT, may go on showing its own.
    /// - Parameter isPrivate: It is enough that nobody else may use the file.
    private static func setMode(_ mode: mode_t, _ file: URL, isPrivate: Bool = false) throws {
        var info = stat()
        guard chmod(file.path, mode) == 0 || errno == ENOTSUP, lstat(file.path, &info) == 0,
              info.st_mode & 0o7777 == mode || isPrivate && info.st_mode & 0o077 == 0 || !hasModes(file) else {
            throw TransferError(.other, "파일 권한을 적용할 수 없습니다: \(file.path)", "Could not apply the file permissions: \(file.path)")
        }
    }

    /// False only for a disk that says so itself.
    static func hasModes(_ file: URL) -> Bool {
        var wanted = attrlist()
        wanted.bitmapcount = u_short(ATTR_BIT_MAP_COUNT)
        wanted.volattr = attrgroup_t(ATTR_VOL_INFO) | attrgroup_t(ATTR_VOL_CAPABILITIES)
        var disk = statfs()
        guard statfs(file.path, &disk) == 0 else { return true }
        var answer = (length: UInt32(0), capabilities: vol_capabilities_attr_t())
        let status = withUnsafeMutableBytes(of: &answer) { answer in
            withUnsafePointer(to: &disk.f_mntonname) {
                $0.withMemoryRebound(to: CChar.self, capacity: Int(MAXPATHLEN)) { getattrlist($0, &wanted, answer.baseAddress!, answer.count, 0) }
            }
        }
        let flag = UInt32(VOL_CAP_FMT_NO_PERMISSIONS)
        return status != 0 || answer.capabilities.valid.0 & answer.capabilities.capabilities.0 & flag == 0
    }

    private static func link(_ path: String) -> TransferError {
        TransferError(.link, "심볼릭 링크는 내려받지 않습니다: \(path)", "Symbolic-link downloads are not followed: \(path)")
    }

    /// Deletes a folder with exactly what the user saw in it. False, and nothing is gone, if that has changed.
    /// What is added later is not deleted either: then the last folder is not empty and stays.
    static func delete(_ folder: String, approved: [Entry], _ sftp: SFTPSession) throws -> Bool {
        func facts(_ entries: [Entry]) -> [String: [String]] {
            Dictionary(entries.map { entry in
                let item = entry.item.attributes
                // The time of a folder changes with what is in it, which is compared anyway.
                return (entry.path, item.isDirectory ? ["folder"] : [String((item.permissions ?? 0) & UInt32(S_IFMT)), String(item.size), "\(item.modified?.timeIntervalSince1970 ?? 0)"])
            }) { first, _ in first }
        }
        guard try facts(tree(folder, sftp)) == facts(approved) else { return false }
        for entry in approved.reversed() {
            try sftp.checkCancelled()
            if entry.item.attributes.isDirectory { try sftp.removeDirectory(entry.item.path) } else { try sftp.removeFile(entry.item.path) }
        }
        try sftp.removeDirectory(folder)
        return true
    }

    private static func size(_ file: URL) throws -> Int64 { try stamp(file).size }

    /// Size and whole-second time. SFTP knows no smaller unit.
    static func stamp(_ file: URL) throws -> (size: Int64, modified: Date) {
        var info = stat()
        guard stat(file.path, &info) == 0 else { throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno)) }
        return (Int64(info.st_size), Date(timeIntervalSince1970: TimeInterval(info.st_mtimespec.tv_sec)))
    }

    /// The SHA-256 if both files have the same content.
    /// - Parameter first: How much of the server's file to read.
    private static func sameContent(_ local: URL, _ remote: String, _ sftp: SFTPSession, first: Int64 = .max) throws -> String? {
        var mine = SHA256(), theirs = SHA256()
        let file = try FileHandle(forReadingFrom: local)
        defer { try? file.close() }
        while let data = try file.read(upToCount: bufferSize), !data.isEmpty {
            try sftp.checkCancelled()
            mine.update(data: data)
        }
        try sftp.withFile(remote, .read) { remote in
            var buffer = [UInt8](repeating: 0, count: bufferSize), left = first
            while left > 0, case let count = min(try remote.read(into: &buffer), Int(clamping: left)), count > 0 {
                try sftp.checkCancelled()
                left -= Int64(count)
                buffer.withUnsafeBytes { theirs.update(bufferPointer: UnsafeRawBufferPointer(rebasing: $0[..<count])) }
            }
        }
        let digest = mine.finalize()
        return digest == theirs.finalize() ? digest.map { String(format: "%02X", $0) }.joined() : nil
    }

    /// What a new file or folder of this Mac gets for a mode on the server: the same, but its owner can always use it.
    /// - Parameter usual: For a server that does not tell the mode. The mode 0000 is one, and stays closed to others.
    static func localMode(_ mode: UInt32?, own: mode_t, usual: mode_t) -> mode_t { mode.map { mode_t($0 & 0o777) | own } ?? usual }

    /// A new folder of this Mac, for the same people as on the server.
    private static func makeFolder(_ folder: URL, _ attributes: RemoteAttributes) throws {
        if LocalFiles.isFolder(folder.path) || mkdir(newPath(folder), localMode(attributes.mode, own: 0o700, usual: 0o777)) == 0 { return }
        throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno))
    }

    private static func makeFolder(_ path: String, _ sftp: SFTPSession, mode: Int = 0o755) throws {
        if path == "/" { return }
        if let attributes = try sftp.attributesIfPresent(path) {
            guard attributes.isDirectory else { throw SFTPError(.notDirectory, path) }
            return
        }
        try makeFolder(RemotePath.parent(path), sftp)
        do { try sftp.makeDirectory(path, mode: mode | 0o700) } catch {
            // Another transfer can have made it in the meantime.
            guard try sftp.attributesIfPresent(path)?.isDirectory == true else { throw error }
        }
    }

    private static func numbered(_ name: String, _ index: Int) -> String {
        let suffix = (name as NSString).pathExtension
        return suffix.isEmpty ? "\(name) (\(index))" : "\((name as NSString).deletingPathExtension) (\(index)).\(suffix)"
    }

    /// Where everything in a folder of the server goes on this Mac, by the exact bytes of its path there. Most disks of a Mac take
    /// names that differ only in case, and all of them those that differ in how Hangul is written, for one name. The later one, with
    /// all that is in it, gets a name of its own, and the same one whenever the folder is read again.
    static func places(_ tree: [Entry], in root: URL, tellsCase: Bool) throws -> [Data: URL] {
        var places = [Data(): root], taken: Set<String> = []
        for entry in tree where !entry.item.attributes.isLink {
            let name = entry.item.name
            try check(name)
            guard let folder = places[Data(entry.path.utf8.dropLast(name.utf8.count).dropLast())] else { continue }
            var place = folder.appendingPathComponent(name), index = 0
            while !taken.insert(tellsCase ? place.path : place.path.folding(options: .caseInsensitive, locale: nil)).inserted {
                index += 1
                place = folder.appendingPathComponent(numbered(name, index))
            }
            places[Data(entry.path.utf8)] = place
        }
        return places
    }

    private static func freeName(_ path: String, _ exists: (String) throws -> Bool) throws -> String {
        let folder = (path as NSString).deletingLastPathComponent, name = (path as NSString).lastPathComponent
        for index in 1...9_999 {
            let candidate = (folder as NSString).appendingPathComponent(numbered(name, index))
            if try !exists(candidate) { return candidate }
        }
        throw TransferError(.conflict, "사용할 수 있는 이름을 찾지 못했습니다: \(path)", "Could not find an available name for: \(path)")
    }

    /// Folders before what is in them. Links are left out and only counted.
    private static func contents(of root: URL) throws -> (folders: [String], files: [(path: String, size: Int64)], links: Int) {
        var folders: [String] = [], files: [(path: String, size: Int64)] = [], links = 0
        func walk(_ folder: URL, _ prefix: String, _ depth: Int) throws {
            try Task.checkCancellation()
            guard depth < maximumDepth else {
                throw TransferError(.other, "폴더가 너무 깊습니다.", "Local tree exceeds the maximum depth of \(maximumDepth).")
            }
            for item in try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey, .isRegularFileKey])
                .sorted(by: { $0.lastPathComponent.lowercased() < $1.lastPathComponent.lowercased() }) {
                let values = try item.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey, .isRegularFileKey])
                if values.isSymbolicLink == true {
                    links += 1
                    continue
                }
                let path = prefix + item.lastPathComponent
                if values.isDirectory == true {
                    folders.append(path)
                    try walk(item, path + "/", depth + 1)
                } else if values.isRegularFile == true { files.append((path, try size(item))) }
                guard folders.count + files.count <= maximumEntries else {
                    throw TransferError(.other, "폴더에 항목이 너무 많습니다.", "Local tree exceeds \(maximumEntries.formatted()) entries.")
                }
            }
        }
        try walk(root, "", 0)
        return (folders, files, links)
    }

    struct Entry: Sendable {
        let item: RemoteItem
        /// Below the folder that was read.
        let path: String
    }

    /// Everything below a folder, folders before what is in them. Links are not followed.
    /// - Parameter skipsDenied: Leaves out what is in folders that this account may not read.
    static func tree(_ root: String, _ sftp: SFTPSession, skipsDenied: Bool = false) throws -> [Entry] {
        var entries: [Entry] = []
        // Always the same, also for names that differ only in case or in how Hangul is written.
        func order(_ item: RemoteItem) -> (Int, String, String, Int) {
            (item.attributes.isDirectory ? 0 : 1, item.name.lowercased(), item.name, item.name.utf8.count)
        }
        func walk(_ folder: String, _ prefix: String, _ depth: Int) throws {
            guard depth <= maximumDepth else {
                throw TransferError(.other, "폴더가 너무 깊습니다.", "Remote tree exceeds the maximum depth of \(maximumDepth).")
            }
            let items: [RemoteItem]
            do { items = try sftp.list(folder) } catch let error as SFTPError where error.code == .denied && skipsDenied && depth > 0 { return }
            for item in items.sorted(by: { order($0) < order($1) }) {
                try sftp.checkCancelled()
                guard entries.count < maximumEntries else {
                    throw TransferError(.other, "폴더에 항목이 너무 많습니다.", "Remote tree exceeds \(maximumEntries.formatted()) entries.")
                }
                entries.append(Entry(item: item, path: prefix + item.name))
                if item.attributes.isDirectory { try walk(item.path, prefix + item.name + "/", depth + 1) }
            }
        }
        try walk(root, "", 0)
        return entries
    }

    /// A server could send a name that leads out of the folder.
    private static func check(_ name: String) throws {
        guard isSafe(name) else {
            throw TransferError(.unsafeName, "서버가 안전하지 않은 파일명을 보냈습니다: \(name)", "The server returned an unsafe file name: \(name)")
        }
    }

    static func isSafe(_ name: String) -> Bool {
        !name.trimmed.isEmpty && name != "." && name != ".." && name.utf8.count <= 255 && !name.contains("/") && !name.hasControlCharacters
    }
}

/// The files that a job has copied, by the exact bytes of their paths. Kept with the job when it stops before its end.
final class FinishedFiles: @unchecked Sendable {
    struct Stamp: Codable, Equatable, Sendable {
        let size: Int64
        let modified: Date?
    }

    struct File: Codable, Equatable, Sendable {
        let path: String
        let destination: String
        let sha256: String?
        /// As they were when it was copied.
        let source: Stamp
        let copy: Stamp
    }

    private let lock = NSLock()
    private var known: [Data: File]

    init(_ files: [File]) { known = Dictionary(files.map { (Data($0.path.utf8), $0) }) { $1 } }

    var files: [File] { lock.withLock { known.values.sorted { $0.path < $1.path } } }
    func file(_ path: String) -> File? { lock.withLock { known[Data(path.utf8)] } }
    func add(_ file: File) { lock.withLock { known[Data(file.path.utf8)] = file } }
}

/// Where the files of a folder of this Mac go on the server, by the exact bytes of their paths.
struct RemoteNames {
    private(set) var places: [Data: String]
    private var listings: [String: [String]] = [:]

    init(_ root: String) { places = [Data(): root] }

    /// The folder it is in has to have its place already.
    mutating func place(_ path: String, _ sftp: SFTPSession) throws -> String {
        let name = (path as NSString).lastPathComponent
        let folder = places[Data(path.utf8.dropLast(name.utf8.count).dropLast())] ?? "/"
        // Only a name that can be written in two ways has to be looked up.
        if !name.utf8.allSatisfy({ $0 < 0x80 }), listings[folder] == nil { listings[folder] = try sftp.list(folder).map(\.name) }
        let place = RemotePath.join(folder, Self.name(name, among: listings[folder] ?? []))
        places[Data(path.utf8)] = place
        return place
    }

    /// A name that the server has in either form stays as it is there. A new one is written as other systems do.
    static func name(_ name: String, among names: [String]) -> String {
        let whole = name.composed, same = names.filter { $0 == name }
        return same.contains { $0.utf8.elementsEqual(whole.utf8) } ? whole : same.first ?? whole
    }
}

/// Which partial file belongs to which source, so that a transfer goes on only with the same file.
final class PartialFiles: @unchecked Sendable {
    struct Record: Codable, Equatable {
        let partial: String
        let size: Int64
        let modified: Date
        /// What a new file on the server gets when it is complete. Until then only its owner can read it.
        var mode: UInt32?

        func isSame(_ other: Record) -> Bool { (partial, size, modified) == (other.partial, other.size, other.modified) }
    }

    static let shared = PartialFiles(AppFolder.file("sftp-transfer-checkpoints.json"))
    private let file: URL
    private let lock = NSLock()
    private var records: [String: Record]?

    init(_ file: URL) { self.file = file }

    static func id(_ scope: String, _ direction: TransferDirection, _ source: String, _ destination: String) -> String {
        SHA256.hash(data: Data([scope, direction.rawValue, source, destination].joined(separator: "\n").utf8)).map { String(format: "%02x", $0) }.joined()
    }

    static func name(_ destination: String, _ id: String) -> String { "\(destination).sutty-\(id.prefix(12)).part" }

    func record(_ id: String) -> Record? { lock.withLock { ((try? read()) ?? records ?? [:])[id] } }
    func remember(_ id: String, _ record: Record) { change { $0[id] = record } }
    func forget(_ id: String) { change { $0[id] = nil } }

    /// What the file holds now. Another Sutty may have saved the records of its own transfers since the last look.
    /// A missing file holds none. A file that cannot be read or understood throws, because it may hold some.
    private func read() throws -> [String: Record] {
        let data: Data
        do { data = try Data(contentsOf: file) } catch {
            if AppFolder.isMissing(error) { return [:] }
            throw error
        }
        return try JSONDecoder().decode([String: Record].self, from: data)
    }

    /// No transfer can go on with a damaged file, but it is kept beside the new one rather than thrown away.
    private func readOrSetAside() throws -> [String: Record] {
        do { return try read() } catch is DecodingError {
            let copy = file.path + ".damaged"
            try? FileManager.default.removeItem(atPath: copy)
            try FileManager.default.moveItem(atPath: file.path, toPath: copy)
            return [:]
        }
    }

    /// Changes one record and leaves every other one as the file has it, also those of another Sutty.
    private func change(_ body: (inout [String: Record]) -> Void) {
        lock.withLock {
            do {
                let descriptor = try AppFolder.lock(file)
                defer { AppFolder.unlock(descriptor) }
                let saved = try readOrSetAside()
                var changed = saved
                body(&changed)
                records = changed
                if changed != saved, let data = try? JSONEncoder().encode(changed) { try? AppFolder.write(data, to: file) }
            } catch {
                // Locked or unreadable for now. Writing could drop the records of others, and without the file
                // a transfer only starts from the beginning, so this process goes on with what it knows.
                var known = records ?? [:]
                body(&known)
                records = known
            }
        }
    }
}
