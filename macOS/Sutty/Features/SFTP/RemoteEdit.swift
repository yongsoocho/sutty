import AppKit
import CryptoKit

/// A server's file that is open in an editor on this Mac. Every download gets its own local file,
/// and none is ever deleted by Sutty.
@MainActor
final class RemoteEdit: ObservableObject, Identifiable {
    struct Stamp: Equatable, Sendable {
        let size: Int64
        let modified: Date?
        func matches(_ other: Stamp?) -> Bool { modified != nil && self == other }
    }

    struct Version: Equatable, Sendable {
        let stamp: Stamp
        let hash: String
    }

    static let maximumBytes: Int64 = 8 * 1024 * 1024
    static let root = AppFolder.file("edits")

    let id = UUID()
    let server: String
    let environment: String
    /// The connection it came from. After another one the server's file has to be looked at first.
    let version: Int
    fileprivate(set) var folder: URL
    fileprivate(set) var file: URL?
    @Published fileprivate(set) var remote: String
    fileprivate var baseline: Stamp?
    fileprivate var uploadedHash: String?
    fileprivate var lastHash: String?
    @Published fileprivate(set) var needsReview = false
    @Published fileprivate(set) var status = ""
    @Published fileprivate(set) var failure: String?
    @Published fileprivate(set) var isBusy = false
    @Published fileprivate(set) var isReady = false
    @Published fileprivate(set) var isDirty = false
    @Published var uploadsOnSave = false

    init(remote: String, server: String, environment: String, version: Int) {
        (self.remote, self.server, self.environment, self.version) = (remote, server, environment, version)
        folder = Self.root.appendingPathComponent(UUID().uuidString)
    }

    var name: String { RemotePath.name(remote) }

    fileprivate func fail(_ message: String) { (status, failure) = (message, message) }

    /// The content of a text file, and an error for one that no text editor should open.
    nonisolated static func read(_ file: URL) throws -> Data {
        guard try TransferEngine.stamp(file).size <= maximumBytes else {
            throw TransferError(.other, "8 MiB보다 큰 파일은 다운로드하세요.", "Use Download for files larger than 8 MiB.")
        }
        let data = try Data(contentsOf: file)
        let isUTF16 = data.starts(with: [0xFF, 0xFE]) || data.starts(with: [0xFE, 0xFF])
        guard isUTF16 || !data.contains(0) else {
            throw TransferError(.other, "텍스트가 아닌 파일은 편집하지 말고 다운로드하세요.", "Binary files must be downloaded instead of opened for text editing.")
        }
        return data
    }

    nonisolated static func hash(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02X", $0) }.joined() }

    /// True when the local file holds something the server does not have, or cannot be read.
    var hasChanges: Bool {
        guard let file, let uploadedHash else { return true }
        return (try? Self.hash(Self.read(file))) != uploadedHash
    }

    func conflicts(with current: Version?) -> Bool {
        guard let current, !needsReview, let baseline, baseline.matches(current.stamp) else { return true }
        return uploadedHash != current.hash
    }

    fileprivate func writeNote() {
        let note = """
            Sutty remote working copy / 원격 편집본
            Server / 서버: \(server)
            Remote / 원격: \(remote)
            Local / 로컬: \(file?.path ?? "")

            Reconnect to the original server and verify its identity and current remote file. Open a fresh working copy, review and copy your retained changes into it, then upload explicitly.
            원래 서버에 재연결하고 서버 신원과 현재 원격 파일을 확인하세요. 새 편집본을 열어 보관된 변경을 검토해 옮긴 뒤 명시적으로 반영하세요.

            upload-*.txt files are immutable snapshots of upload attempts. Copies may contain sensitive server settings and are not automatically deleted. After recovery, review and remove local copies yourself; this does not delete server files.
            upload-*.txt는 업로드 시도 당시의 불변 스냅샷입니다. 민감한 서버 설정이 남을 수 있으며 자동 삭제하지 않습니다. 복구 후 확인해 로컬 보관본을 직접 정리하세요. 서버 파일은 삭제되지 않습니다.

            """
        do { try AppFolder.write(Data(note.utf8), to: folder.appendingPathComponent("RECOVER.txt")) } catch {
            status += T(" · 복구 메모 저장 실패. 표시된 로컬 경로를 보관하세요.", " · Could not save recovery metadata. Keep the displayed local path.")
        }
    }
}

extension FileBrowser {
    var currentEdit: RemoteEdit? { edits.first { $0.id == selectedEdit } }
    var hasPendingEdits: Bool { edits.contains { $0.isBusy || $0.hasChanges } }
    func isConnected(_ edit: RemoteEdit) -> Bool { sftp != nil && edit.version == version }

    func edit(_ item: RemoteItem) async {
        guard sftp != nil else { return }
        if let open = edits.first(where: { $0.remote == item.path && $0.version == version }) {
            (selectedEdit, showsEdits) = (open.id, true)
            if open.isReady, !open.isBusy { launchEditor(open) }
            return
        }
        guard edits.count < 8 else {
            return status = T("편집본은 한 세션에서 8개까지 열 수 있습니다. 완료한 편집을 종료하세요.",
                              "Finish an edit before opening more than 8 working copies in this session.")
        }
        let hint = T("텍스트 파일(8 MiB 이하)을 선택하고 편집기 설정·SFTP 권한을 확인하세요. 다운로드된 편집본은 보관됩니다.",
                     "Choose a text file up to 8 MiB and check editor settings and SFTP permissions. Downloaded copies are retained.")
        guard item.attributes.isFile, !item.isLink, item.bytes <= RemoteEdit.maximumBytes else { return status = hint }
        guard !ExternalEditor.rewrites(item.name, program: SettingsStore.shared.current.externalEditorExecutable) else {
            return status = T("TextEdit은 HTML·RTF 파일의 원본 코드를 바꿔 저장합니다. 설정 › 연결에서 다른 편집기를 지정한 뒤 여세요.",
                              "TextEdit rewrites the source of HTML and RTF files when it saves them. Choose another editor in Settings › Connection first.")
        }
        let edit = RemoteEdit(remote: item.path, server: ssh.request.identity, environment: ssh.request.environment.title, version: version)
        edits.append(edit)
        (selectedEdit, showsEdits) = (edit.id, true)
        watchEdits()
        await perform(edit, orSay: hint) {
            try await self.fetch(edit)
            self.launchEditor(edit)
        }
    }

    /// One thing at a time with a working copy. Whatever goes wrong, the local file stays.
    private func perform(_ edit: RemoteEdit, orSay hint: String, _ body: () async throws -> Void) async {
        guard !edit.isBusy else { return }
        edit.isBusy = true
        edit.failure = nil
        defer { edit.isBusy = false }
        do { try await body() } catch {
            edit.uploadsOnSave = false
            edit.needsReview = true
            if error is CancellationError || (error as? ConnectionFailure)?.isCancelled == true {
                edit.fail(T("중단됨 · 로컬 파일 보관", "Interrupted · local files retained"))
            } else { edit.fail("\(hint) (\(error.localizedDescription))") }
        }
    }

    private func stamp(_ path: String) async throws -> RemoteEdit.Stamp? {
        guard let sftp else { throw CancellationError() }
        return try await sftp.perform { try $0.attributesIfPresent(path, followingLinks: false).map { RemoteEdit.Stamp(size: Int64(clamping: $0.size), modified: $0.modified) } }
    }

    /// Size, time and content. An error if the file changes while it is read.
    private func contentVersion(_ path: String) async throws -> RemoteEdit.Version? {
        guard let sftp else { throw CancellationError() }
        return try await sftp.perform { sftp in
            func stamp() throws -> RemoteEdit.Stamp? {
                try sftp.attributesIfPresent(path, followingLinks: false).map { RemoteEdit.Stamp(size: Int64(clamping: $0.size), modified: $0.modified) }
            }
            guard let before = try stamp() else { return nil }
            var data = Data()
            try sftp.withFile(path, .read) { file in
                var buffer = [UInt8](repeating: 0, count: 256 * 1024)
                while Int64(data.count) <= RemoteEdit.maximumBytes, case let count = try file.read(into: &buffer), count > 0 { data += buffer[..<count] }
            }
            guard Int64(data.count) == before.size, try stamp() == before else {
                throw TransferError(.changed, "확인하는 동안 원격 파일이 바뀌었습니다. 다시 확인하세요.",
                                    "The remote file changed while its content was being verified. Review again.")
            }
            return RemoteEdit.Version(stamp: before, hash: RemoteEdit.hash(data))
        }
    }

    /// Downloads the file to a new place. The earlier working copy stays where it was.
    func fetch(_ edit: RemoteEdit) async throws {
        guard isConnected(edit), let before = try await stamp(edit.remote) else {
            throw TransferError(.other, "원격 파일이 없습니다.", "The remote file no longer exists.")
        }
        edit.uploadsOnSave = false
        edit.status = T("편집본 내려받는 중…", "Downloading a working copy…")
        let folder = edit.isReady ? RemoteEdit.root.appendingPathComponent(UUID().uuidString) : edit.folder
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let name = edit.name.count <= 100 && TransferEngine.isSafe(edit.name) ? edit.name : "remote-file.txt"
        // In a folder of its own: the server's file can have the name of the recovery note or of a snapshot.
        let place = folder.appendingPathComponent("file")
        try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let file = place.appendingPathComponent(name)
        try await copy(edit, .download, edit.remote, file.path, before.size, .ask)
        let data = try RemoteEdit.read(file)
        let after = try await stamp(edit.remote)
        guard isConnected(edit) else { throw CancellationError() }
        (edit.folder, edit.file, edit.baseline, edit.uploadedHash) = (folder, file, after, RemoteEdit.hash(data))
        edit.lastHash = edit.uploadedHash
        (edit.isReady, edit.isDirty) = (true, false)
        edit.needsReview = !before.matches(after) || before.size != Int64(data.count)
        edit.status = edit.needsReview
            ? T("다운로드 중 원격 변경 감지 · 반영 전 확인 필요", "Remote change detected during download · review before upload")
            : T("편집기에서 저장하면 변경을 감지합니다. 로컬 편집본이 보관됩니다.", "Save in your editor to detect changes. Working copies are kept locally.")
        edit.writeNote()
    }

    private func copy(_ edit: RemoteEdit, _ direction: TransferDirection, _ source: String, _ destination: String, _ size: Int64, _ policy: ConflictPolicy,
                      before: @escaping () async throws -> Void = {}) async throws {
        var job = job(direction, source, destination, size, policy)
        job.options = TransferOptions(policy: policy, resumes: false, verifies: true, retries: 0)
        job.needsEditReview = true
        _ = try await runEdit(job, onRow: { _ in }, before: before)
    }

    func launchEditor(_ edit: RemoteEdit) {
        guard let file = edit.file else { return }
        let settings = SettingsStore.shared.current
        do { try ExternalEditor.open(file, program: settings.externalEditorExecutable, arguments: settings.externalEditorArguments) } catch {
            edit.fail(T("편집기를 열 수 없습니다. 설정에서 실행 파일을 확인하세요.", "Could not open the editor. Check its executable in Settings.")
                + " (\(error.localizedDescription))")
        }
    }

    /// Sends the working copy to the server.
    /// - Parameter automatic: After a save, without a question. Stops at the slightest doubt.
    func apply(_ edit: RemoteEdit, automatic: Bool = false) async {
        guard edit.isReady, isConnected(edit), let file = edit.file else { return }
        await perform(edit, orSay: T("검증 또는 반영 실패 · 자동 반영 중지, 로컬 편집본 보관. 원래 서버의 현재 파일을 확인하고 다시 반영하세요.",
                                     "Verification or upload failed · automatic upload stopped, working copy retained. Review the current file on the original server before uploading again.")) {
            edit.status = T("원격 내용 확인 중…", "Verifying remote content…")
            let current = try await self.contentVersion(edit.remote)
            let isConflict = edit.conflicts(with: current)
            if automatic, isConflict {
                edit.uploadsOnSave = false
                edit.needsReview = true
                return edit.fail(T("원격 변경 또는 확인 불가 · 자동 반영 중지. 서버에 반영 버튼으로 확인하세요.",
                                   "Remote change or unknown version · automatic upload stopped. Review with Upload changes."))
            }
            var destination = edit.remote
            if !automatic {
                let name = Box("")
                let answer = await DialogCenter.shared.ask(
                    T("서버 파일 반영", "Upload edited file"), primary: isConflict ? T("덮어쓰기 / 다른 이름", "Overwrite / Save as") : T("반영", "Upload"),
                    secondary: T("다시 내려받기", "Download again"), width: 500, isPrimaryEnabled: { name.value.trimmed.isEmpty || Self.isGoodPath(name.value) }
                ) {
                    DialogText("\(edit.environment) · \(edit.server)\n\(destination)\n\n" + (isConflict
                        ? T("원격 파일이 변경되었거나 확인할 수 없습니다. 덮어쓰기 전에 검토하세요.", "The remote file changed or cannot be compared. Review before overwriting.")
                        : T("이 로컬 편집본을 서버에 반영합니다.", "Upload this local working copy to the server.")) + "\n"
                        + T("반영 직전 내용 해시를 다시 비교합니다. 비교 직후의 동시 수정까지 막지는 못합니다. 다시 내려받아도 기존 로컬 편집본은 보관합니다.",
                            "Content hashes are checked again before upload. Changes after that check remain possible. Download again keeps your existing local copy."))
                    BoxField(box: name, label: T("다른 이름으로 저장할 절대 경로 (선택)", "Absolute path for Save as (optional)"), placeholder: destination,
                             isMonospaced: true, focuses: false)
                }
                guard self.isConnected(edit) else { throw CancellationError() }
                if answer == .secondary {
                    try await self.fetch(edit)
                    return self.launchEditor(edit)
                }
                guard answer == .primary else { return edit.status = T("로컬 변경 있음 · 서버에 반영하지 않음", "Local changes · not uploaded") }
                if !name.value.trimmed.isEmpty { destination = RemotePath.normalized(name.value.trimmed) }
            }
            // The editor can save again at any moment, so what goes up is a copy of its own.
            let data = try RemoteEdit.read(file), hash = RemoteEdit.hash(data)
            let snapshot = edit.folder.appendingPathComponent("upload-\(UUID().uuidString.lowercased()).txt")
            try AppFolder.write(data, to: snapshot)
            try FileManager.default.setAttributes([.modificationDate: TransferEngine.stamp(file).modified], ofItemAtPath: snapshot.path)
            edit.status = T("서버에 반영 중…", "Uploading changes…")
            let isNewName = destination != edit.remote, target = destination
            try await self.copy(edit, .upload, snapshot.path, target, Int64(data.count), isNewName ? .ask : .overwrite) {
                if isNewName, try await self.stamp(target) != nil {
                    throw TransferError(.conflict, "다른 이름으로 저장하려면 없는 경로를 지정하세요.", "Save as requires a new destination. Choose a different path.")
                }
                guard try await self.contentVersion(edit.remote) == current else {
                    throw TransferError(.changed, "확인한 뒤 원격 파일이 바뀌었습니다. 다시 확인하세요.", "The remote file changed after confirmation. Review again.")
                }
            }
            // It is on the server now. Without its new time the next upload asks first.
            let after = try? await self.stamp(target)
            (edit.uploadedHash, edit.remote, edit.baseline) = (hash, target, after)
            edit.needsReview = after?.modified == nil || after?.size != Int64(data.count)
            edit.isDirty = edit.hasChanges
            edit.status = edit.isDirty ? T("이전 저장본 반영 완료 · 새 로컬 변경은 미반영", "Previous save uploaded · newer local changes remain")
                : T("서버에 반영 완료", "Changes uploaded")
            if edit.needsReview {
                edit.uploadsOnSave = false
                edit.status += T(" · 원격 버전 확인 불가: 다음 반영 전 확인 필요", " · Remote version unavailable: review before the next upload")
            }
            edit.writeNote()
            if !self.isLoading { await self.refresh() }
        }
    }

    func reload(_ edit: RemoteEdit) async {
        guard isConnected(edit), !edit.isBusy else { return }
        edit.uploadsOnSave = false
        let answer = await DialogCenter.shared.ask(
            T("새 편집본 내려받기", "Download a fresh working copy"),
            T("현재 편집기에서 저장을 마치세요. 기존 로컬 편집본은 보관하고 새 경로에 내려받습니다.",
              "Finish saving in your editor. The existing local copy is retained and a fresh copy is downloaded to a new path."), primary: T("내려받기", "Download"))
        guard answer == .primary, isConnected(edit) else { return }
        await perform(edit, orSay: T("작업에 실패했습니다. 로컬 편집본을 보관합니다.", "Operation failed. The local working copy is retained.")) {
            try await self.fetch(edit)
            self.launchEditor(edit)
        }
    }

    func finish(_ edit: RemoteEdit) async {
        guard !edit.isBusy else { return }
        edit.uploadsOnSave = false
        let answer = await DialogCenter.shared.ask(
            T("편집 감지 종료", "Stop watching this edit"),
            (edit.hasChanges ? T("서버에 반영하지 않은 변경이 있을 수 있습니다.\n", "There may be changes that have not been uploaded.\n") : "")
                + T("편집기를 닫고 저장을 마쳤는지 확인하세요. 로컬 파일은 아래에 보관하며 직접 삭제할 수 있습니다.\n",
                    "Finish saving and close the editor. Local files are retained below; you can remove them yourself.\n") + edit.folder.path,
            primary: T("보관하고 종료", "Keep copy and finish"))
        guard answer == .primary, !edit.isBusy else { return }
        edits.removeAll { $0.id == edit.id }
        selectedEdit = edits.first?.id
    }

    func openRecoveryFolder() {
        let folder = currentEdit?.folder ?? RemoteEdit.root
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        NSWorkspace.shared.open(folder)
    }

    /// Looks every two seconds for files that were saved. A file counts once it stopped changing.
    private func watchEdits() {
        guard editTimer == nil else { return }
        editTimer = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(2))
                guard let self, !Task.isCancelled else { return }
                for edit in edits where edit.isReady && !edit.isBusy { await look(at: edit) }
            }
        }
    }

    private func look(at edit: RemoteEdit) async {
        guard let file = edit.file else { return }
        guard let hash = try? await Task.detached(operation: { try RemoteEdit.hash(RemoteEdit.read(file)) }).value else {
            edit.isDirty = true
            return edit.status = T("편집기가 저장 중이거나 파일을 읽을 수 없습니다. 다음 검사에서 다시 확인합니다.",
                                   "The editor is saving or the file cannot be read. Sutty will check again.")
        }
        guard !edit.isBusy, edit.file == file else { return }
        let isStable = hash == edit.lastHash
        edit.lastHash = hash
        edit.isDirty = hash != edit.uploadedHash
        if !isConnected(edit) {
            (edit.uploadsOnSave, edit.needsReview) = (false, true)
            edit.fail(T("연결 종료 · 편집본 보관. 재연결 후 원격 파일을 확인하고 다시 업로드하세요.",
                        "Disconnected · copy retained. Review the remote file after reconnect before uploading."))
        } else if edit.isDirty, isStable, edit.uploadsOnSave, !suspendsEdits { await apply(edit, automatic: true) } else if edit.isDirty {
            edit.status = T("로컬 변경 있음 · 서버에 반영하지 않음", "Local changes · not uploaded")
        }
    }
}

/// The program that opens files for editing.
@MainActor
enum ExternalEditor {
    /// TextEdit shows these files as formatted text and saves markup of its own in their place.
    static func rewrites(_ name: String, program: String) -> Bool {
        let editor = program.trimmed.isEmpty || (program.trimmed as NSString).lastPathComponent == "TextEdit.app"
        return editor && ["html", "htm", "xhtml", "shtml", "rtf"].contains((name as NSString).pathExtension.lowercased())
    }

    static func open(_ file: URL, program: String, arguments: String) throws {
        let template = arguments.trimmed.isEmpty ? "{file}" : arguments
        guard template.count <= 4_096, !template.hasControlCharacters, template.contains("{file}") else {
            throw InvalidValue("Editor arguments must contain {file} and no control characters.")
        }
        let program = program.trimmed.isEmpty ? "/System/Applications/TextEdit.app" : (program.trimmed as NSString).expandingTildeInPath
        guard program.hasPrefix("/"), FileManager.default.fileExists(atPath: program) else {
            throw InvalidValue(T("편집기 앱이나 실행 파일의 전체 경로를 지정하세요.", "Choose an existing editor app or program using an absolute path."))
        }
        let words = try LaunchCommand.split(template).map { $0.replacingOccurrences(of: "{file}", with: file.path) }
        if program.hasSuffix(".app") {
            let configuration = NSWorkspace.OpenConfiguration()
            configuration.arguments = words.filter { $0 != file.path }
            NSWorkspace.shared.open([file], withApplicationAt: URL(fileURLWithPath: program), configuration: configuration)
        } else {
            guard FileManager.default.isExecutableFile(atPath: program) else { throw InvalidValue("The editor is not executable.") }
            let process = Process()
            process.executableURL = URL(fileURLWithPath: program)
            process.arguments = words
            process.currentDirectoryURL = file.deletingLastPathComponent()
            try process.run()
        }
    }
}
