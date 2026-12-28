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

    static func result(transferred: Int, skipped: Int, resumed: Int64) -> Bilingual {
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

    func with(_ policy: ConflictPolicy) -> TransferOptions {
        var options = self
        options.policy = policy
        return options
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
    var sha256: String?
    /// The name it got, which the rename policy may have changed.
    var destination = ""
}

/// What went wrong with the files themselves, not with the server.
struct TransferError: LocalizedError, Equatable {
    enum Kind { case changed, mismatch, conflict, unsafeName, link, other }
    let kind: Kind
    let reason: Bilingual
    init(_ kind: Kind, _ korean: String, _ english: String) { (self.kind, reason) = (kind, Bilingual(korean, english)) }
    var errorDescription: String? { reason.plain }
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

    // MARK: Whole transfers

    func upload(_ local: String, to remote: String, options: TransferOptions, report: @escaping Report) async throws -> TransferResult {
        let source = URL(fileURLWithPath: local)
        let destination = RemotePath.normalized(remote)
        var isFolder: ObjCBool = false
        guard FileManager.default.fileExists(atPath: source.path, isDirectory: &isFolder) else {
            throw TransferError(.other, "업로드 원본이 더 이상 존재하지 않습니다.", "The upload source no longer exists.")
        }
        guard try FileManager.default.attributesOfItem(atPath: source.path)[.type] as? FileAttributeType != .typeSymbolicLink else {
            throw TransferError(.link, "심볼릭 링크는 올리지 않습니다: \(source.path)", "Symbolic-link uploads are not followed: \(source.path)")
        }
        let channel = Channel(connection)
        defer { channel.close() }
        var folders: [String] = [], files = [(path: "", size: try Self.size(source))]
        if isFolder.boolValue {
            report(TransferProgress(phase: .enumerating))
            (folders, files) = try Self.contents(of: source)
            try await retrying(channel, options, report) { sftp, _ in
                try Self.makeFolder(destination, sftp, mode: Self.mode(source))
                for folder in folders {
                    try Self.makeFolder(RemotePath.join(destination, folder.composed), sftp, mode: Self.mode(source.appendingPathComponent(folder)))
                }
            }
        }
        return try await copy(files, options, report) { file, report in
            try await retrying(channel, options, report) { sftp, report in
                try uploadFile(file.path.isEmpty ? source : source.appendingPathComponent(file.path),
                               to: file.path.isEmpty ? destination : RemotePath.join(destination, file.path.composed), options, sftp, report)
            }
        }
    }

    func download(_ remote: String, to local: String, options: TransferOptions, report: @escaping Report) async throws -> TransferResult {
        let source = RemotePath.normalized(remote)
        let destination = URL(fileURLWithPath: local).standardizedFileURL
        let channel = Channel(connection)
        defer { channel.close() }
        let attributes = try await retrying(channel, options, report) { sftp, _ in try sftp.attributes(source, followingLinks: false) }
        guard !attributes.isLink else { throw Self.link(source) }
        var files = [(path: "", size: Int64(attributes.size))]
        if attributes.isDirectory {
            report(TransferProgress(phase: .enumerating))
            let tree = try await retrying(channel, options, report) { sftp, _ in try Self.tree(source, sftp) }
            try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Self.makeFolder(destination, attributes)
            for entry in tree where entry.item.attributes.isDirectory { try Self.makeFolder(Self.child(entry.path, of: destination), entry.item.attributes) }
            // Links and devices are not files to copy.
            files = tree.filter { !$0.item.attributes.isDirectory && !$0.item.attributes.isLink && $0.item.attributes.isFile }
                .map { ($0.path, Int64($0.item.attributes.size)) }
        }
        // Most disks of a Mac take names that differ only in case for one name. The later file gets another one.
        let tellsCase = try? destination.deletingLastPathComponent().resourceValues(forKeys: [.volumeSupportsCaseSensitiveNamesKey]).volumeSupportsCaseSensitiveNames
        var taken: Set<String> = []
        return try await copy(files, options, report) { file, report in
            let target = file.path.isEmpty ? destination : try Self.child(file.path, of: destination)
            let isNew = taken.insert(tellsCase == true ? target.path : target.path.lowercased()).inserted
            let options = isNew ? options : options.with(.rename)
            return try await retrying(channel, options, report) { sftp, report in
                try downloadFile(file.path.isEmpty ? source : RemotePath.join(source, file.path), to: target, options, sftp, report)
            }
        }
    }

    private func copy(
        _ files: [(path: String, size: Int64)], _ options: TransferOptions, _ report: @escaping Report,
        _ one: ((path: String, size: Int64), @escaping Report) async throws -> TransferResult
    ) async throws -> TransferResult {
        let total = files.reduce(0) { $0 + $1.size }
        var result = TransferResult()
        var done: Int64 = 0
        for file in files {
            try Task.checkCancellation()
            let before = done
            let copied = try await one(file) { progress in
                report(TransferProgress(phase: progress.phase, bytes: min(total, before + progress.bytes), total: total))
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

    private func uploadFile(_ source: URL, to requested: String, _ options: TransferOptions, _ sftp: SFTPSession, _ report: Report) throws -> TransferResult {
        var destination = requested
        let (size, modified) = try Self.stamp(source)
        try Self.makeFolder(RemotePath.parent(destination), sftp)
        var id = PartialFiles.id(scope, .upload, source.path, destination)
        var partial = PartialFiles.name(destination, id)
        var existing: RemoteAttributes?
        if let attributes = try sftp.attributesIfPresent(destination, followingLinks: false) {
            let isLink = attributes.isLink
            guard !attributes.isDirectory else {
                throw TransferError(.conflict, "같은 이름의 원격 폴더가 있습니다: \(destination)", "A remote directory already exists: \(destination)")
            }
            // Also when both are to be kept: a folder that goes on after a pause must not copy again what is there.
            if options.policy != .skip, options.policy != .newerOnly, options.verifies, attributes.isFile,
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
                existing = attributes
            case .rename:
                destination = try Self.freeName(destination) { try sftp.attributesIfPresent($0, followingLinks: false) != nil }
                id = PartialFiles.id(scope, .upload, source.path, destination)
                partial = PartialFiles.name(destination, id)
            case .ask:
                throw TransferError(.conflict, "같은 이름의 항목이 이미 있습니다: \(destination)", "A transfer conflict requires a decision: \(destination)")
            }
        }

        let record = PartialFiles.Record(partial: partial, size: size, modified: modified)
        var offset: Int64 = 0
        if options.resumes, PartialFiles.shared.record(id) == record,
           let attributes = try sftp.attributesIfPresent(partial, followingLinks: false), attributes.isFile, attributes.size <= UInt64(size) {
            offset = Int64(attributes.size)
        }
        if offset == 0 { try? sftp.removeFile(partial) }
        PartialFiles.shared.remember(id, record)
        report(TransferProgress(phase: .transferring, bytes: offset, total: size))
        do {
            // As with `sftp put`, a new file has the mode of its source, less what the server takes away.
            try sftp.withFile(partial, offset > 0 ? .append : .create, mode: Self.mode(source) | 0o600) { remote in
                // What replaces a private file must not be readable by others even while it arrives.
                if existing != nil { try sftp.setPermissions(0o600, of: partial) }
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
            guard try Self.stamp(source) == (size, modified), try sftp.attributes(partial).size == UInt64(size) else {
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
            try promote(partial, to: destination, replacing: existing, modified: modified, sftp)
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

    /// Gives the finished file its owner, mode, time and name.
    private func promote(_ partial: String, to destination: String, replacing existing: RemoteAttributes?, modified: Date, _ sftp: SFTPSession) throws {
        let staged = try sftp.attributes(partial)
        if let existing {
            if staged.user != existing.user || staged.group != existing.group, let user = existing.user, let group = existing.group {
                try? sftp.setOwner(user, group, of: partial)
            }
            try sftp.setPermissions(existing.permissions & 0o7777, of: partial)
        }
        // Servers in front of a cloud store refuse this. The file is complete all the same.
        try? sftp.setModified(modified, of: partial)
        guard let existing else { return try sftp.rename(partial, to: destination) }
        let actual = try sftp.attributes(partial)
        guard actual.user == existing.user, actual.group == existing.group, actual.permissions & 0o7777 == existing.permissions & 0o7777 else {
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

    private func downloadFile(_ source: String, to requested: URL, _ options: TransferOptions, _ sftp: SFTPSession, _ report: Report) throws -> TransferResult {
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
        // What a new file gets, or what the file has that will be replaced. Some servers send no mode.
        var mode = (attributes.permissions & 0o777 == 0 ? 0o666 : mode_t(attributes.permissions & 0o777) | 0o600) & ~Self.mask
        if let existing = try? files.attributesOfItem(atPath: destination.path) {
            guard existing[.type] as? FileAttributeType != .typeDirectory else {
                throw TransferError(.conflict, "같은 이름의 폴더가 있습니다: \(destination.path)", "A folder already exists: \(destination.path)")
            }
            let isFile = existing[.type] as? FileAttributeType == .typeRegular
            let stamp = isFile ? try? Self.stamp(destination) : nil
            if [.ask, .overwrite, .rename].contains(options.policy), options.verifies, let stamp, stamp == (size, modified),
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
                                    "A transfer conflict requires a decision: \(destination.path)")
            }
        }

        // A log can grow meanwhile. What it had at the start is what is copied. Without a size, as in /proc, there is no telling.
        let end = size == 0 ? Int64.max : size
        let id = PartialFiles.id(scope, .download, source, destination.path)
        let partial = URL(fileURLWithPath: PartialFiles.name(destination.path, id))
        let record = PartialFiles.Record(partial: partial.path, size: size, modified: modified)
        var offset: Int64 = 0
        if options.resumes, PartialFiles.shared.record(id) == record, let (length, _) = try? Self.stamp(partial), length <= size { offset = length }
        if offset == 0 { try? files.removeItem(at: partial) }
        PartialFiles.shared.remember(id, record)
        report(TransferProgress(phase: .transferring, bytes: offset, total: size))
        do {
            // Others must not read a private file while it arrives.
            if offset == 0 {
                let file = open(partial.path, O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW, 0o600)
                guard file >= 0 else { throw NSError(domain: NSPOSIXErrorDomain, code: Int(errno)) }
                close(file)
            }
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
            // A USB stick or a network disk may know no modes. That matters only for a file that had one.
            do { try Self.setMode(mode, partial) } catch { if replaces { throw error } }
            // The name may have been taken since it was checked. Only a chosen replacement may lose a file.
            let name = Self.newPath(destination)
            var code = (replaces ? Darwin.rename(partial.path, name) : renamex_np(partial.path, name, UInt32(RENAME_EXCL))) == 0 ? 0 : errno
            // Such a disk cannot do that in one step.
            if code == ENOTSUP { code = (try? files.attributesOfItem(atPath: name)) != nil ? EEXIST : Darwin.rename(partial.path, name) == 0 ? 0 : errno }
            if code != 0 {
                if code == EEXIST {
                    throw TransferError(.conflict, "같은 이름의 항목이 이미 있습니다: \(destination.path)",
                                        "A transfer conflict requires a decision: \(destination.path)")
                }
                throw NSError(domain: NSPOSIXErrorDomain, code: Int(code))
            }
            PartialFiles.shared.forget(id)
            return TransferResult(files: 1, bytes: size, resumed: offset, sha256: hash, destination: destination.path)
        } catch {
            if !options.resumes || (error as? TransferError)?.kind == .mismatch || (error as? TransferError)?.kind == .changed {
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

    /// An error unless the file really has the mode afterwards.
    private static func setMode(_ mode: mode_t, _ file: URL) throws {
        var info = stat()
        guard chmod(file.path, mode) == 0, lstat(file.path, &info) == 0, info.st_mode & 0o7777 == mode else {
            throw TransferError(.other, "파일 권한을 적용할 수 없습니다: \(file.path)", "Could not apply the file permissions: \(file.path)")
        }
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
                return (entry.path, item.isDirectory ? ["folder"] : [String(item.permissions & UInt32(S_IFMT)), String(item.size), "\(item.modified?.timeIntervalSince1970 ?? 0)"])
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

    /// A new folder of this Mac, for the same people as on the server.
    private static func makeFolder(_ folder: URL, _ attributes: RemoteAttributes) throws {
        let mode = attributes.permissions & 0o777
        if LocalFiles.isFolder(folder.path) || mkdir(newPath(folder), mode == 0 ? 0o777 : mode_t(mode) | 0o700) == 0 { return }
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

    private static func freeName(_ path: String, _ exists: (String) throws -> Bool) throws -> String {
        let folder = (path as NSString).deletingLastPathComponent, name = (path as NSString).lastPathComponent
        let suffix = (name as NSString).pathExtension
        let stem = suffix.isEmpty ? name : (name as NSString).deletingPathExtension
        for index in 1...9_999 {
            let candidate = (folder as NSString).appendingPathComponent("\(stem) (\(index))\(suffix.isEmpty ? "" : ".\(suffix)")")
            if try !exists(candidate) { return candidate }
        }
        throw TransferError(.conflict, "사용할 수 있는 이름을 찾지 못했습니다: \(path)", "Could not find an available name for: \(path)")
    }

    /// Folders before what is in them. Links are left out.
    private static func contents(of root: URL) throws -> (folders: [String], files: [(path: String, size: Int64)]) {
        var folders: [String] = [], files: [(path: String, size: Int64)] = []
        func walk(_ folder: URL, _ prefix: String, _ depth: Int) throws {
            try Task.checkCancellation()
            guard depth < maximumDepth else {
                throw TransferError(.other, "폴더가 너무 깊습니다.", "Local tree exceeds the maximum depth of \(maximumDepth).")
            }
            for item in try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.isDirectoryKey, .isSymbolicLinkKey, .isRegularFileKey])
                .sorted(by: { $0.lastPathComponent.lowercased() < $1.lastPathComponent.lowercased() }) {
                let values = try item.resourceValues(forKeys: [.isDirectoryKey, .isSymbolicLinkKey, .isRegularFileKey])
                if values.isSymbolicLink == true { continue }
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
        return (folders, files)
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
        func walk(_ folder: String, _ prefix: String, _ depth: Int) throws {
            guard depth <= maximumDepth else {
                throw TransferError(.other, "폴더가 너무 깊습니다.", "Remote tree exceeds the maximum depth of \(maximumDepth).")
            }
            let items: [RemoteItem]
            do { items = try sftp.list(folder) } catch let error as SFTPError where error.code == .denied && skipsDenied && depth > 0 { return }
            for item in items.sorted(by: { ($0.attributes.isDirectory ? 0 : 1, $0.name.lowercased()) < ($1.attributes.isDirectory ? 0 : 1, $1.name.lowercased()) }) {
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

    private static func child(_ path: String, of root: URL) throws -> URL {
        try path.split(separator: "/").reduce(root) { folder, name in
            try check(String(name))
            return folder.appendingPathComponent(String(name))
        }
    }
}

/// Which partial file belongs to which source, so that a transfer goes on only with the same file.
final class PartialFiles: @unchecked Sendable {
    struct Record: Codable, Equatable {
        let partial: String
        let size: Int64
        let modified: Date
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

    func record(_ id: String) -> Record? { lock.withLock { load()[id] } }
    func remember(_ id: String, _ record: Record) { change { $0[id] = record } }
    func forget(_ id: String) { change { $0[id] = nil } }

    private func load() -> [String: Record] {
        if let records { return records }
        let loaded = (try? Data(contentsOf: file)).flatMap { try? JSONDecoder().decode([String: Record].self, from: $0) } ?? [:]
        records = loaded
        return loaded
    }

    private func change(_ body: (inout [String: Record]) -> Void) {
        lock.withLock {
            var changed = load()
            body(&changed)
            guard changed != records else { return }
            records = changed
            // Without this file a transfer only starts from the beginning.
            if let data = try? JSONEncoder().encode(changed) { try? AppFolder.write(data, to: file) }
        }
    }
}
