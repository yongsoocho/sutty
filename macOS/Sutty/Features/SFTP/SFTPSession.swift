import CLibssh2
import Foundation

struct SFTPError: LocalizedError, Equatable, Sendable {
    enum Code: Equatable, Sendable { case missing, denied, exists, full, unsupported, notEmpty, notDirectory, badName, lost, other(UInt) }
    let code: Code
    let path: String

    init(_ code: Code, _ path: String) { (self.code, self.path) = (code, path) }

    init(status: UInt, path: String) {
        let code: Code = switch UInt(status) {
        case LIBSSH2_FX_NO_SUCH_FILE, LIBSSH2_FX_NO_SUCH_PATH: .missing
        case LIBSSH2_FX_PERMISSION_DENIED, LIBSSH2_FX_WRITE_PROTECT: .denied
        case LIBSSH2_FX_FILE_ALREADY_EXISTS: .exists
        case LIBSSH2_FX_NO_SPACE_ON_FILESYSTEM, LIBSSH2_FX_QUOTA_EXCEEDED: .full
        case LIBSSH2_FX_OP_UNSUPPORTED: .unsupported
        case LIBSSH2_FX_DIR_NOT_EMPTY: .notEmpty
        case LIBSSH2_FX_NOT_A_DIRECTORY: .notDirectory
        case LIBSSH2_FX_INVALID_FILENAME, LIBSSH2_FX_INVALID_HANDLE: .badName
        case LIBSSH2_FX_NO_CONNECTION, LIBSSH2_FX_CONNECTION_LOST: .lost
        default: .other(status)
        }
        self.init(code, path)
    }

    var reason: Bilingual {
        switch code {
        case .missing: Bilingual("파일이나 폴더를 찾을 수 없습니다: \(path)", "The file or folder was not found: \(path)")
        case .denied: Bilingual("권한이 없습니다: \(path)", "Permission denied: \(path)")
        case .exists: Bilingual("이미 있는 이름입니다: \(path)", "The name already exists: \(path)")
        case .full: Bilingual("서버의 저장 공간이 부족합니다: \(path)", "There is no space left on the server: \(path)")
        case .unsupported: Bilingual("서버가 이 작업을 지원하지 않습니다: \(path)", "The server does not support this operation: \(path)")
        case .notEmpty: Bilingual("폴더가 비어 있지 않습니다: \(path)", "The folder is not empty: \(path)")
        case .notDirectory: Bilingual("폴더가 아닙니다: \(path)", "This is not a folder: \(path)")
        case .badName: Bilingual("사용할 수 없는 이름입니다: \(path)", "The name cannot be used: \(path)")
        case .lost: Bilingual("SFTP 연결이 끊어졌습니다.", "The SFTP connection was lost.")
        case .other(let status): Bilingual("서버가 작업을 거부했습니다 (\(status)): \(path)", "The server refused the operation (\(status)): \(path)")
        }
    }

    var errorDescription: String? {
        reason.plain
    }
}

/// What the server says about a file.
struct RemoteAttributes: Equatable, Sendable {
    var size: UInt64 = 0
    /// The kind of file and its mode. Nil if the server does not tell them, which is not the mode 0000.
    var permissions: UInt32?
    var modified: Date?
    var user: UInt32?
    var group: UInt32?

    /// Who may use the file.
    var mode: UInt32? { permissions.map { $0 & 0o7777 } }
    private var type: UInt32 { (permissions ?? 0) & UInt32(S_IFMT) }
    var isDirectory: Bool { type == UInt32(S_IFDIR) }
    var isLink: Bool { type == UInt32(S_IFLNK) }
    var isFile: Bool { type == UInt32(S_IFREG) || type == 0 }

    fileprivate init(_ raw: LIBSSH2_SFTP_ATTRIBUTES) {
        let flags = Int32(truncatingIfNeeded: raw.flags)
        if flags & LIBSSH2_SFTP_ATTR_SIZE != 0 { size = raw.filesize }
        if flags & LIBSSH2_SFTP_ATTR_PERMISSIONS != 0 { permissions = UInt32(raw.permissions) }
        if flags & LIBSSH2_SFTP_ATTR_ACMODTIME != 0 { modified = Date(timeIntervalSince1970: TimeInterval(raw.mtime)) }
        if flags & LIBSSH2_SFTP_ATTR_UIDGID != 0 { (user, group) = (UInt32(raw.uid), UInt32(raw.gid)) }
    }
}

struct RemoteItem: Identifiable, Equatable, Sendable {
    let path: String
    let name: String
    var attributes: RemoteAttributes
    /// A link that leads to a folder opens like one.
    var leadsToDirectory = false
    /// The names of the owner and the group, when the server's listing has them.
    var owner = ""
    var group = ""

    var id: String { path }
    var opensAsDirectory: Bool { attributes.isDirectory || leadsToDirectory }
}

enum RemotePath {
    static func join(_ folder: String, _ name: String) -> String { folder.hasSuffix("/") ? folder + name : "\(folder)/\(name)" }
    static func name(_ path: String) -> String { path.split(separator: "/").last.map(String.init) ?? "/" }

    static func parent(_ path: String) -> String {
        let parts = path.split(separator: "/", omittingEmptySubsequences: true)
        return parts.count < 2 ? "/" : "/" + parts.dropLast().joined(separator: "/")
    }

    /// The same path without `.`, `..` and doubled slashes. A relative path starts at the folder.
    static func normalized(_ path: String, in folder: String = "/") -> String {
        var parts: [Substring] = path.hasPrefix("/") ? [] : folder.split(separator: "/")
        for part in path.split(separator: "/") where part != "." {
            if part == ".." { _ = parts.popLast() } else { parts.append(part) }
        }
        return "/" + parts.joined(separator: "/")
    }

    /// One name in a folder. A server cannot use it to write elsewhere.
    static func isValid(name: String) -> Bool {
        !name.isEmpty && name != "." && name != ".." && !name.contains("/") && !name.contains("\0") && name.utf8.count <= 255
    }

    static func contains(_ folder: String, _ path: String) -> Bool { path == folder || path.hasPrefix(folder == "/" ? "/" : folder + "/") }
}

/// One SFTP channel with its own thread. The work given to it runs in order, one at a time.
final class SFTPSession: @unchecked Sendable {
    private static let limit: TimeInterval = 60

    let connection: SSHConnection
    private let job = SSHJob()
    private let lock = NSLock()
    private var work: [(SFTPSession) -> Void] = []
    private var isOver = false
    private var sftp: OpaquePointer!
    private var cancelled = false

    private init(_ connection: SSHConnection) { self.connection = connection }

    static func open(on connection: SSHConnection) async throws -> SFTPSession {
        let session = SFTPSession(connection)
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, Error>) in
            connection.start(session.job, name: "Sutty SFTP") { _ in
                do {
                    try session.open()
                    continuation.resume()
                } catch {
                    session.finishWork()
                    let failure = error as? ConnectionFailure ?? .lost
                    return continuation.resume(throwing: failure.isCancelled || failure == .lost ? failure : .sftp(failure.reason.english))
                }
                session.serve()
            }
        }
        return session
    }

    var isOpen: Bool { lock.withLock { !isOver } && connection.isOpen && !job.isCancelled }

    /// Runs the body on the channel's thread. Cancelling the task stops it at its next check.
    func perform<Result: Sendable>(_ body: @escaping @Sendable (SFTPSession) throws -> Result) async throws -> Result {
        let flag = CancelFlag()
        return try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                let step: (SFTPSession) -> Void = { session in
                    session.current = flag
                    defer { session.current = nil }
                    continuation.resume(with: Swift.Result {
                        try session.checkCancelled()
                        return try body(session)
                    })
                }
                let isAccepted = lock.withLock {
                    if !isOver { work.append(step) }
                    return !isOver
                }
                if isAccepted { job.wake.signal() } else { continuation.resume(throwing: ConnectionFailure.lost) }
            }
        } onCancel: { flag.set() }
    }

    func close() { job.cancel() }

    private var current: CancelFlag?

    func checkCancelled() throws {
        if current?.isSet == true { throw ConnectionFailure.cancelled }
    }

    private func open() throws {
        sftp = try connection.open(job, by: Date(timeIntervalSinceNow: SSHConnection.answerLimit), undo: { connection, sftp in
            _ = try? connection.finish(SSHJob(), by: Date(timeIntervalSinceNow: 2)) { _ in libssh2_sftp_shutdown(sftp) }
        }) { libssh2_sftp_init($0) }
    }

    private func serve() {
        while !job.isCancelled, connection.isOpen {
            if let next = lock.withLock({ work.isEmpty ? nil : work.removeFirst() }) {
                next(self)
            } else {
                connection.pause(job, until: Date(timeIntervalSinceNow: 60), watchesServer: false)
            }
        }
        finishWork()
        let deadline = Date(timeIntervalSinceNow: 2)
        let channel = sftp!
        // The job is cancelled by now, so another one says goodbye.
        _ = try? connection.finish(SSHJob(), by: deadline) { _ in libssh2_sftp_shutdown(channel) }
    }

    /// Whatever was still waiting gets its answer: the calls fail because the connection has gone.
    private func finishWork() {
        let rest = lock.withLock {
            isOver = true
            defer { work = [] }
            return work
        }
        job.cancel()
        rest.forEach { $0(self) }
    }

    // MARK: Calls, on the channel's thread

    private func call<Number: BinaryInteger>(_ path: String, _ step: () -> Number) throws -> Number {
        try call(path) { (_: OpaquePointer) in step() }
    }

    private func call<Number: BinaryInteger>(_ path: String, _ step: (OpaquePointer) -> Number) throws -> Number {
        var status: UInt = 0
        let result: Number
        do {
            result = try connection.finish(job, by: Date(timeIntervalSinceNow: Self.limit)) { session in
                let result = step(session)
                if result == Number(LIBSSH2_ERROR_SFTP_PROTOCOL) { status = libssh2_sftp_last_error(sftp) }
                return result
            }
        } catch ConnectionFailure.timedOut {
            // The answer may still come and would be taken for the answer to the next question.
            job.cancel()
            throw ConnectionFailure.timedOut
        }
        if result >= 0 { return result }
        if result == Number(LIBSSH2_ERROR_SFTP_PROTOCOL) { throw SFTPError(status: status, path: path) }
        // The channel has ended, for example because the server's SFTP program did.
        job.cancel()
        throw SFTPError(.lost, path)
    }

    private func handle(_ path: String, flags: Int32, mode: Int, type: Int32) throws -> OpaquePointer {
        var handle: OpaquePointer?
        _ = try call(path) { session -> Int32 in
            handle = libssh2_sftp_open_ex(sftp, path, UInt32(path.utf8.count), UInt(flags), mode, type)
            return handle == nil ? libssh2_session_last_errno(session) : 0
        }
        guard let handle else { throw SFTPError(.lost, path) }
        return handle
    }

    /// "." is the folder the server starts in.
    func realPath(_ path: String) throws -> String { try link(path, LIBSSH2_SFTP_REALPATH) }
    func readLink(_ path: String) throws -> String { try link(path, LIBSSH2_SFTP_READLINK) }

    private func link(_ path: String, _ kind: Int32) throws -> String {
        var buffer = [CChar](repeating: 0, count: 8192)
        let count = try call(path) { libssh2_sftp_symlink_ex(sftp, path, UInt32(path.utf8.count), &buffer, UInt32(buffer.count - 1), kind) }
        return String(decoding: buffer[..<Int(count)].map { UInt8(bitPattern: $0) }, as: UTF8.self)
    }

    func attributes(_ path: String, followingLinks: Bool = true) throws -> RemoteAttributes {
        var raw = LIBSSH2_SFTP_ATTRIBUTES()
        _ = try call(path) {
            libssh2_sftp_stat_ex(sftp, path, UInt32(path.utf8.count), followingLinks ? LIBSSH2_SFTP_STAT : LIBSSH2_SFTP_LSTAT, &raw)
        }
        return RemoteAttributes(raw)
    }

    /// Nil when there is nothing at the path. Every other problem is an error, never "nothing there".
    func attributesIfPresent(_ path: String, followingLinks: Bool = true) throws -> RemoteAttributes? {
        do { return try attributes(path, followingLinks: followingLinks) } catch let error as SFTPError where error.code == .missing { return nil }
    }

    func list(_ path: String, limit: Int = 100_000) throws -> [RemoteItem] {
        let folder = try handle(path, flags: 0, mode: 0, type: LIBSSH2_SFTP_OPENDIR)
        defer { closeHandle(folder) }
        var items: [RemoteItem] = []
        var name = [CChar](repeating: 0, count: 4096), long = [CChar](repeating: 0, count: 8192)
        while true {
            try checkCancelled()
            var raw = LIBSSH2_SFTP_ATTRIBUTES()
            let count = try call(path) { libssh2_sftp_readdir_ex(folder, &name, name.count - 1, &long, long.count - 1, &raw) }
            if count == 0 { break }
            let text = String(decoding: name[..<Int(count)].map { UInt8(bitPattern: $0) }, as: UTF8.self)
            guard RemotePath.isValid(name: text) else { continue }
            var item = RemoteItem(path: RemotePath.join(path, text), name: text, attributes: RemoteAttributes(raw))
            // "-rw-r--r--  1 owner group ..." as `ls -l` prints it.
            let columns = String(cString: long).split(separator: " ", maxSplits: 4, omittingEmptySubsequences: true)
            if columns.count > 3, columns[0].count >= 10 { (item.owner, item.group) = (String(columns[2]), String(columns[3])) }
            items.append(item)
            guard items.count <= limit else {
                throw TransferError(.other, "폴더 항목이 \(limit.formatted())개를 초과합니다. 하위 경로를 직접 입력하세요.",
                                    "This folder exceeds \(limit.formatted()) entries. Enter a subfolder path directly.")
            }
        }
        for index in items.indices where items[index].attributes.isLink {
            try checkCancelled()
            items[index].leadsToDirectory = (try? attributes(items[index].path).isDirectory) ?? false
        }
        return items
    }

    func makeDirectory(_ path: String, mode: Int = 0o755) throws {
        _ = try call(path) { libssh2_sftp_mkdir_ex(sftp, path, UInt32(path.utf8.count), mode) }
    }
    func removeFile(_ path: String) throws { _ = try call(path) { libssh2_sftp_unlink_ex(sftp, path, UInt32(path.utf8.count)) } }
    func removeDirectory(_ path: String) throws { _ = try call(path) { libssh2_sftp_rmdir_ex(sftp, path, UInt32(path.utf8.count)) } }

    /// Never replaces anything: OpenSSH refuses when the new name exists.
    func rename(_ path: String, to new: String) throws {
        if try attributesIfPresent(new, followingLinks: false) != nil { throw SFTPError(.exists, new) }
        _ = try call(new) { libssh2_sftp_rename_ex(sftp, path, UInt32(path.utf8.count), new, UInt32(new.utf8.count), 0) }
    }

    /// Puts the file in the place of another in one step, if the server can. False if it cannot.
    func replace(_ path: String, at new: String) throws -> Bool {
        do {
            _ = try call(new) { libssh2_sftp_posix_rename_ex(sftp, path, path.utf8.count, new, new.utf8.count) }
            return true
        } catch let error as SFTPError where error.code == .unsupported { return false }
    }

    func setPermissions(_ mode: UInt32, of path: String) throws {
        var raw = LIBSSH2_SFTP_ATTRIBUTES()
        raw.flags = UInt(LIBSSH2_SFTP_ATTR_PERMISSIONS)
        raw.permissions = UInt(mode)
        _ = try call(path) { libssh2_sftp_stat_ex(sftp, path, UInt32(path.utf8.count), LIBSSH2_SFTP_SETSTAT, &raw) }
    }

    func setOwner(_ user: UInt32, _ group: UInt32, of path: String) throws {
        var raw = LIBSSH2_SFTP_ATTRIBUTES()
        raw.flags = UInt(LIBSSH2_SFTP_ATTR_UIDGID)
        raw.uid = UInt(user)
        raw.gid = UInt(group)
        _ = try call(path) { libssh2_sftp_stat_ex(sftp, path, UInt32(path.utf8.count), LIBSSH2_SFTP_SETSTAT, &raw) }
    }

    func setModified(_ date: Date, of path: String) throws {
        var raw = LIBSSH2_SFTP_ATTRIBUTES()
        raw.flags = UInt(LIBSSH2_SFTP_ATTR_ACMODTIME)
        raw.mtime = UInt(max(0, date.timeIntervalSince1970))
        raw.atime = raw.mtime
        _ = try call(path) { libssh2_sftp_stat_ex(sftp, path, UInt32(path.utf8.count), LIBSSH2_SFTP_SETSTAT, &raw) }
    }

    /// Free bytes on the server's disk, or nil if it does not tell.
    func freeSpace(at path: String) throws -> UInt64? {
        var raw = LIBSSH2_SFTP_STATVFS()
        do { _ = try call(path) { libssh2_sftp_statvfs(sftp, path, path.utf8.count, &raw) } } catch let error as SFTPError where error.code != .lost { return nil }
        return raw.f_bavail &* raw.f_frsize
    }

    // MARK: File contents

    enum Access { case read, create, write, append }

    /// The handle is good for this thread only and is closed when the body returns.
    func withFile<Result>(_ path: String, _ access: Access, mode: Int = 0o644, _ body: (RemoteFile) throws -> Result) throws -> Result {
        let flags = switch access {
        case .read: LIBSSH2_FXF_READ
        // Fails if the name exists, even as a link that leads nowhere.
        case .create: LIBSSH2_FXF_WRITE | LIBSSH2_FXF_CREAT | LIBSSH2_FXF_EXCL
        case .write: LIBSSH2_FXF_WRITE | LIBSSH2_FXF_CREAT | LIBSSH2_FXF_TRUNC
        case .append: LIBSSH2_FXF_WRITE
        }
        let handle = try handle(path, flags: flags, mode: mode, type: LIBSSH2_SFTP_OPENFILE)
        let file = RemoteFile(session: self, handle: handle, path: path)
        let result: Result
        do { result = try body(file) } catch {
            closeHandle(handle)
            throw error
        }
        // A server may tell only here that the last bytes did not fit.
        _ = try call(path) { libssh2_sftp_close_handle(handle) }
        return result
    }

    fileprivate func fileCall<Number: BinaryInteger>(_ path: String, _ step: () -> Number) throws -> Number { try call(path, step) }

    private func closeHandle(_ handle: OpaquePointer) {
        // Only a job of the connection is woken when another one reads the answer.
        _ = try? connection.finish(job.isCancelled ? SSHJob() : job, by: Date(timeIntervalSinceNow: 5)) { _ in libssh2_sftp_close_handle(handle) }
    }
}

final class CancelFlag: @unchecked Sendable {
    private let lock = NSLock()
    private var value = false
    var isSet: Bool { lock.withLock { value } }
    func set() { lock.withLock { value = true } }
}

struct RemoteFile {
    fileprivate let session: SFTPSession
    fileprivate let handle: OpaquePointer
    let path: String

    func attributes() throws -> RemoteAttributes {
        var raw = LIBSSH2_SFTP_ATTRIBUTES()
        _ = try session.fileCall(path) { libssh2_sftp_fstat_ex(handle, &raw, 0) }
        return RemoteAttributes(raw)
    }

    func seek(to offset: UInt64) { libssh2_sftp_seek64(handle, offset) }

    /// Zero at the end of the file.
    func read(into buffer: inout [UInt8]) throws -> Int {
        try session.checkCancelled()
        return try buffer.withUnsafeMutableBytes { bytes in
            try session.fileCall(path) { libssh2_sftp_read(handle, bytes.bindMemory(to: CChar.self).baseAddress, bytes.count) }
        }
    }

    /// Writes all of it.
    func write(_ data: UnsafeRawBufferPointer) throws {
        var rest = data.bindMemory(to: CChar.self)[...]
        while !rest.isEmpty {
            try session.checkCancelled()
            let part = UnsafeBufferPointer(rebasing: rest)
            let count = try session.fileCall(path) { libssh2_sftp_write(handle, part.baseAddress, part.count) }
            rest = rest.dropFirst(count)
        }
    }

    /// Asks the server to put the bytes on its disk. Servers without that ability are left alone.
    func synchronize() throws {
        do { _ = try session.fileCall(path) { libssh2_sftp_fsync(handle) } } catch let error as SFTPError where error.code == .unsupported {}
    }
}
