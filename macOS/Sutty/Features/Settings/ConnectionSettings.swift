import SwiftUI
import UniformTypeIdentifiers

struct ConnectionSettings: View {
    @ObservedObject var model: AppModel
    @ObservedObject private var settings = SettingsStore.shared
    @State private var result: (text: String, isGood: Bool)?
    @State private var isBusy = false

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Title(T("연결 기본값", "Connection defaults"), size: 15)
            VStack(alignment: .leading, spacing: 10) {
                SettingNumber(T("기본 SSH 포트", "DEFAULT SSH PORT"), \.defaultSshPort, 1...65_535)
                SettingNumber(T("연결 유지 간격 (초)", "KEEP-ALIVE INTERVAL (SECONDS)"), \.defaultKeepAliveSeconds, 0...3600)
            }
            .card(radius: 8)
            imports.card(radius: 8)
            transfers.card(radius: 8)
            editor.card(radius: 8)
            VStack(alignment: .leading, spacing: 10) {
                FormLabel(T("접속 기록", "HISTORY"))
                SettingNumber(T("보관 일수 (지난 기록은 자동 삭제)", "Retention days (older logs auto-deleted)"), \.historyRetentionDays, 1...365)
            }
            .card(radius: 8)
        }
    }

    // MARK: Import

    private var imports: some View {
        VStack(alignment: .leading, spacing: 10) {
            FormLabel(T("호스트 프로필 가져오기", "HOST PROFILE IMPORT"))
            Note(T("비밀번호 없이 호스트·키 경로·route·tunnel만 가져옵니다. 중복 호스트는 건너뜁니다.",
                   "Imports hosts, key paths, routes, and tunnels without passwords. Duplicate hosts are skipped."), size: 10.5)
            Group {
                Button(T("팀 설정 공유·가져오기 (JSON)…", "Share or import team definitions (JSON)…")) { run { await SharedDefinitions.show() } }
                Button(T("OpenSSH config 가져오기…", "Import OpenSSH config…")) {
                    load("OpenSSH 가져오기 실패", "OpenSSH import failed", types: nil, folder: ".ssh") { try HostImport.openSSH(file: $0) }
                }
                Button(T("PuTTY 저장 세션 가져오기 (~/.putty/sessions)", "Import PuTTY saved sessions (~/.putty/sessions)")) {
                    run { await preview(Task.detached { HostImport.putty() }.value) }
                }
                Button(T("레거시 INI 프로필 폴더 가져오기…", "Import legacy INI profile folder…")) {
                    load("INI 프로필 가져오기 실패", "INI profile import failed", types: [], folder: "Documents") { try HostImport.secureCRT(folder: $0) }
                }
                Button(T("SFTP Site Manager XML 가져오기…", "Import SFTP Site Manager XML…")) {
                    load("SFTP Site Manager XML 가져오기 실패", "SFTP Site Manager XML import failed", types: [.xml], folder: "Documents") { try HostImport.siteManager(file: $0) }
                }
            }
            .buttonStyle(.sutty(.standard, height: 34, fills: true)).disabled(isBusy)
            if let result { Note(result.text, result.isGood ? .statusGreen : .statusRed, size: 10.5) }
        }
    }

    private func run(_ action: @escaping () async -> Void) {
        guard !isBusy else { return }
        isBusy = true
        Task {
            await action()
            model.hosts.reload()
            isBusy = false
        }
    }

    /// - Parameter types: Nil for any file, empty for a folder.
    private func load(_ korean: String, _ english: String, types: [UTType]?, folder: String, _ read: @escaping @Sendable (URL) throws -> HostImport) {
        run {
            let panel = NSOpenPanel()
            if types == [] { (panel.canChooseFiles, panel.canChooseDirectories) = (false, true) } else if let types { panel.allowedContentTypes = types }
            // OpenSSH keeps its file in a hidden folder.
            panel.showsHiddenFiles = types == nil
            panel.directoryURL = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(folder)
            guard await panel.begin() == .OK, let url = panel.url else { return }
            do { await preview(try await Task.detached { try read(url) }.value) } catch {
                result = (T("\(korean): \(error.localizedDescription)", "\(english): \(error.localizedDescription)"), false)
            }
        }
    }

    private func preview(_ batch: HostImport) async {
        guard let preview = try? Sharing.shared.preview(batch) else {
            return await DialogCenter.shared.tell(T("가져오기 검토 오류", "Import review error"),
                T("원본 필드, 최대 1,000개 항목 제한, 저장소 접근 권한을 확인한 뒤 다시 시도하세요.",
                  "Check the source fields, the 1,000-item limit, and storage permissions, then try again."))
        }
        guard let done = await ImportReview.show(preview) else { return }
        let count = batch.warnings.count
        result = (T("가져오기 완료 · 추가 \(done.added) · 갱신 \(done.updated) · 건너뜀 \(done.skipped) · 실패 \(done.failed) · 검토 \(count)",
                    "Import complete · \(done.added) added · \(done.updated) updated · \(done.skipped) skipped · \(done.failed) failed · \(count) warning(s)"), done.failed == 0)
    }

    // MARK: SFTP

    private var transfers: some View {
        VStack(alignment: .leading, spacing: 10) {
            FormLabel(T("SFTP 전송 재시도", "SFTP TRANSFER RETRY"))
            SettingNumber(T("동시 파일 전송 (모든 호스트 합계, 기본 1)", "Concurrent file transfers (all hosts, default 1)"), \.sftpTransferWorkers, 1...4, hasStepper: true)
            SettingSwitch(T("일시적인 SFTP 실패 자동 재시도", "Retry transient SFTP failures"), \.sftpRetryEnabled)
            SettingNumber(T("재시도 횟수 (기본 3회)", "Retry count (default: 3)"), \.sftpRetryCount, 0...10).disabled(!settings.current.sftpRetryEnabled)
            Labeled(T("전송 완료 검증", "TRANSFER VERIFICATION")) {
                Choice(selection: settings.binding(\.sftpVerificationMode), options: [
                    ("SizeOnly", T("빠름 · 최종 크기만 확인", "Fast · final size only")), ("Sha256", T("안전 · 크기 + SHA-256 (기본)", "Safe · size + SHA-256 (default)")),
                ], label: T("전송 완료 검증", "Transfer verification"))
            }
            Labeled(T("같은 이름 파일 처리", "FILE CONFLICT POLICY")) {
                Choice(selection: settings.binding(\.sftpConflictPolicy), options: [
                    ("Ask", T("같은 이름이 있을 때마다 확인 (기본)", "Ask when a name is taken (default)")), ("Overwrite", T("안전하게 덮어쓰기", "Safely overwrite")),
                    ("Skip", T("기존 파일 건너뛰기", "Skip existing files")), ("Rename", T("새 이름으로 저장", "Keep both with a new name")),
                    ("NewerOnly", T("새 파일일 때만 교체", "Replace only when source is newer")),
                ], label: T("같은 이름 파일 처리", "File conflict policy"))
            }
            Note(T("SHA-256 모드는 전송 후 원격 파일을 다시 읽으므로 대용량 파일에서 더 오래 걸립니다.",
                   "SHA-256 mode rereads the remote file after transfer and takes longer for large files."), size: 10.5)
        }
    }

    // MARK: Editor

    private var editor: some View {
        VStack(alignment: .leading, spacing: 10) {
            Title(T("원격 파일 편집기", "Remote file editor"), size: 15)
            Labeled(T("편집기 앱 또는 실행 파일의 절대 경로 (비워 두면 텍스트 편집기)", "Editor app or program, absolute path (empty uses TextEdit)")) {
                Field("", text: settings.binding(\.externalEditorExecutable)).accessibilityLabel(T("외부 편집기 실행 파일", "External editor executable"))
            }
            Button(T("편집기 선택", "Choose editor")) {
                let panel = NSOpenPanel()
                panel.directoryURL = URL(fileURLWithPath: "/Applications")
                panel.treatsFilePackagesAsDirectories = false
                panel.begin { if $0 == .OK, let url = panel.url { settings.change { $0.externalEditorExecutable = url.path } } }
            }
            .buttonStyle(.sutty(.standard))
            Labeled(T("인수 · {file}은 편집본 경로로 바뀝니다", "Arguments · {file} is replaced with the working-copy path")) {
                Field("{file}", text: settings.binding(\.externalEditorArguments), isMonospaced: true).accessibilityLabel(T("편집기 인수", "Editor arguments"))
            }
            Note(T("텍스트 파일은 8 MiB까지 편집합니다. 저장 후 서버 반영은 기본적으로 직접 확인합니다. 편집본과 복구용 사본은 이 Mac에 남으므로 작업이 끝나면 보관 폴더에서 삭제하세요.",
                   "Edit text files up to 8 MiB. Uploading changes requires confirmation by default. Working and recovery copies stay on this Mac; remove them from the recovery folder when finished."), size: 12)
            Button(T("편집본 보관 폴더 열기", "Open working-copy recovery folder")) {
                try? FileManager.default.createDirectory(at: RemoteEdit.root, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
                NSWorkspace.shared.open(RemoteEdit.root)
            }
            .buttonStyle(.sutty(.standard))
        }
    }
}

// MARK: - Import preview

/// Shows what an import would do and asks what to do with every row.
@MainActor
enum ImportReview {
    /// Nil if the user cancelled.
    static func show(_ preview: ImportPreview) async -> ImportPreview.Result? {
        let box = Box(preview)
        let answer = await DialogCenter.shared.ask(
            T("가져오기 미리보기", "Review import"), primary: T("선택 적용", "Apply selected"), width: 660,
            isPrimaryEnabled: { box.value.hosts.contains { $0.choice != .skip } || box.value.commands.contains { $0.choice != .skip } }
        ) { ImportRows(box: box) }
        guard answer == .primary else { return nil }
        return await apply(box.value)
    }

    static func apply(_ chosen: ImportPreview) async -> ImportPreview.Result {
        let (result, updates) = await Task.detached {
            var updates: [String: HostProfile] = [:]
            let result = Sharing.shared.apply(chosen) { updates[$0.id] = $0 }
            return (result, updates)
        }.value
        AppModel.shared.refreshSSHHosts(updates)
        return result
    }
}

private struct ImportRows: View {
    @ObservedObject var box: Box<ImportPreview>
    @State private var open: Set<UUID> = []
    @Environment(\.palette) private var palette

    var body: some View {
        let kinds = box.value.hosts.map(\.kind) + box.value.commands.map(\.kind)
        func count(_ kind: ImportPreview.Kind) -> Int { kinds.filter { $0 == kind }.count }
        return LazyVStack(alignment: .leading, spacing: 12) {
            DialogText(T("선택한 항목만 적용합니다. 새 항목도 기본 선택하지 않습니다. 갱신은 아래 기존 대상을 바꿉니다. 가져온 뒤 호스트를 열어 이 Mac의 키·계정을 연결하세요. 명령은 실행되지 않습니다.",
                         "Only selected items are applied; nothing is selected initially. Update replaces the existing target shown below. Open imported hosts to bind this Mac's key/account. Commands are never executed."))
            DialogText(T("추가 \(count(.add)) · 변경 \(count(.change)) · 중복 \(count(.duplicate)) · 오류 \(count(.invalid))",
                         "Add \(count(.add)) · Change \(count(.change)) · Duplicate \(count(.duplicate)) · Invalid \(count(.invalid))"))
            ForEach(Array(box.value.warnings.enumerated()), id: \.offset) { DialogText("⚠ \($0.element)") }
            Button(T("새 항목 선택", "Select additions")) {
                for index in box.value.hosts.indices where box.value.hosts[index].kind == .add { box.value.hosts[index].choice = .add }
                for index in box.value.commands.indices where box.value.commands[index].kind == .add { box.value.commands[index].choice = .add }
            }
            .buttonStyle(.sutty(.standard)).disabled(count(.add) == 0).accessibilityLabel(T("미리보기의 새 항목 선택", "Select new items in preview"))
            ForEach(box.value.hosts.indices, id: \.self) { host($0).card(radius: 6) }
            if !box.value.commands.isEmpty {
                DialogText(T("명령 템플릿의 토큰·비밀번호를 직접 확인하세요. 가져오기는 내용을 저장할 뿐 실행하지 않습니다.",
                             "Review command templates for embedded tokens/passwords. Import stores their text without running it."))
            }
            ForEach(box.value.commands.indices, id: \.self) { index in
                let row = box.value.commands[index]
                VStack(alignment: .leading, spacing: 5) {
                    heading(row.kind, row.name)
                    MonoBlock(row.text)
                    choices(row.kind, row.existing != nil, row.name, $box.value.commands[index].choice)
                }
            }
        }
    }

    private func heading(_ kind: ImportPreview.Kind, _ name: String) -> some View {
        let label = switch kind {
        case .add: T("추가", "Add")
        case .change: T("변경", "Change")
        case .duplicate: T("중복", "Duplicate")
        case .invalid: T("오류/미지원", "Invalid/unsupported")
        }
        return Title("\(label) · \(name)", size: 13)
    }

    private func host(_ index: Int) -> some View {
        let row = box.value.hosts[index], host = row.host
        let title = host.displayName.isEmpty ? host.host : host.displayName
        return VStack(alignment: .leading, spacing: 5) {
            heading(row.kind, title)
            DialogText("\(host.username)@\(host.host):\(host.port) · \(host.authMethod.rawValue)")
            DialogText("\(host.groupName) · \(host.environment.rawValue) · \(host.tags.joined(separator: ", "))")
            if let alias = host.authenticationAlias, !alias.isEmpty { DialogText(T("인증 별칭: \(alias)", "Authentication alias: \(alias)")) }
            if let old = row.existing {
                DialogText(T("갱신 대상: \(old.displayName) · \(old.username)@\(old.host):\(old.port)", "Update target: \(old.displayName) · \(old.username)@\(old.host):\(old.port)"))
            }
            if !row.detail.isEmpty { DialogText(row.detail) }
            Expander(T("경로 및 터널 검토", "Review route and tunnels"), isOpen: Binding(get: { open.contains(row.id) }, set: { if $0 { open.insert(row.id) } else { open.remove(row.id) } })) {
                DialogText((["\(T("경로", "Route")): \(host.route.kind.rawValue) \(host.route.username)@\(host.route.host):\(host.route.port)"]
                    + host.tunnels.map { "\($0.kind.rawValue) · \($0.bindHost):\($0.bindPort) → \($0.destinationHost):\($0.destinationPort)" }).joined(separator: "\n"))
            }
            choices(row.kind, row.existing != nil, title, $box.value.hosts[index].choice)
        }
    }

    private func choices(_ kind: ImportPreview.Kind, _ hasExisting: Bool, _ name: String, _ choice: Binding<ImportPreview.Choice>) -> some View {
        var options: [(ImportPreview.Choice, String)] = [(.skip, T("건너뛰기", "Skip"))]
        if kind != .invalid {
            if kind == .add { options.append((.add, T("새 호스트/명령 추가", "Add new definition"))) }
            options.append((.copy, T("복제로 별도 저장", "Save as a copy")))
            if hasExisting { options.append((.update, T("기존 항목 갱신", "Update existing"))) }
        }
        return Choice(selection: choice, options: options, label: T("\(name) 가져오기 선택", "Import choice for \(name)")).disabled(kind == .invalid)
    }
}

// MARK: - Sharing

/// Shares hosts and commands as one JSON file without secrets, and reads such a file.
@MainActor
enum SharedDefinitions {
    private struct Selection { var hosts: Set<String> = [], commands: Set<Int> = [] }

    static func show() async {
        do {
            let (hosts, commands) = try await Task.detached { (try HostStore.shared.all(limit: 1000), try CommandLibrary.shared.saved()) }.value
            let selection = Box(Selection())
            switch await DialogCenter.shared.ask(
                T("호스트·명령 공유", "Share hosts and commands"), primary: T("선택 항목 미리보기", "Preview selection"), secondary: T("JSON 가져오기", "Import JSON"),
                close: T("닫기", "Close"), width: 660, isPrimaryEnabled: { !selection.value.hosts.isEmpty || !selection.value.commands.isEmpty },
                content: { SharingRows(selection: selection, hosts: hosts, commands: commands) }) {
            case .close: return
            case .secondary: try await load()
            case .primary: try await save(hosts.filter { selection.value.hosts.contains($0.id) }, commands.filter { selection.value.commands.contains($0.id) })
            }
        } catch is InvalidValue {
            await DialogCenter.shared.tell(T("공유 파일을 열 수 없습니다", "Cannot import this file"),
                T("형식 버전, 파일 크기 및 필드를 확인하세요. 자격증명·개인 키 경로·알 수 없는 필드가 있으면 파일 전체를 거부합니다.",
                  "Check the file version, size and fields. Credential fields, local key paths and unknown fields reject the entire file."))
        } catch {
            await DialogCenter.shared.tell(T("공유 작업을 완료하지 못했습니다", "Sharing could not be completed"),
                T("파일 권한·저장소를 확인하세요. 가져오기는 schemaVersion 1의 올바른 JSON, 최대 4 MiB/1,000개 정의를 지원합니다. 원본은 변경하지 않았습니다.",
                  "Check file permissions and storage. Import accepts valid schemaVersion 1 JSON, up to 4 MiB and 1,000 definitions. The import source was not changed."))
        }
    }

    private static func load() async throws {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        guard await panel.begin() == .OK, let file = panel.url else { return }
        let preview = try await Task.detached { try Sharing.shared.preview(file: file) }.value
        guard let done = await ImportReview.show(preview) else { return }
        await DialogCenter.shared.tell(T("가져오기 결과", "Import result"),
            T("추가 \(done.added) · 갱신 \(done.updated) · 건너뜀 \(done.skipped) · 실패 \(done.failed)\n호스트를 열어 이 Mac의 키·계정을 설정하세요. 실패 항목은 저장소와 원본을 확인한 뒤 다시 미리 보세요.",
              "Added \(done.added) · Updated \(done.updated) · Skipped \(done.skipped) · Failed \(done.failed)\nOpen hosts to configure this Mac's key/account. For failed items, check storage and the source, then preview again."))
    }

    private static func save(_ hosts: [HostProfile], _ commands: [SavedCommand]) async throws {
        let json = try Sharing.export(hosts: hosts, commands: commands)
        guard await DialogCenter.shared.ask(T("내보내기 내용 확인", "Review export content"), primary: T("JSON 저장", "Save JSON"), width: 660, content: {
            VStack(alignment: .leading, spacing: 10) {
                DialogText(T("이 내용 그대로 저장합니다. 서버 정보와 명령에 비밀정보가 없는지 확인하세요. 외부 공유는 사용자가 선택한 경로로 직접 전달합니다.",
                             "This exact content will be saved. Review server details and commands for sensitive information. You choose how to send the file to others."))
                MonoBlock(json).accessibilityLabel(T("공유 JSON 전체 미리보기", "Complete shared JSON preview"))
            }
        }) == .primary else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = "sutty-definitions.json"
        guard await panel.begin() == .OK, let file = panel.url else { return }
        try Data(json.utf8).write(to: file, options: .atomic)
        await DialogCenter.shared.tell(T("공유 파일 저장됨", "Sharing file saved"), file.path)
    }

    private struct SharingRows: View {
        @ObservedObject var selection: Box<Selection>
        let hosts: [HostProfile]
        let commands: [SavedCommand]

        var body: some View {
            LazyVStack(alignment: .leading, spacing: 12) {
                DialogText(T("호스트·그룹·태그·경로·터널·선택 명령을 JSON 한 개로 공유합니다. 비밀번호·키 경로·자격증명 ID·호스트 키 신뢰·기록은 제외됩니다. ProxyCommand는 내보내지 않으며 해당 호스트 가져오기는 차단됩니다.",
                             "Share hosts, groups, tags, routes, tunnels, and selected commands in one JSON file. Passwords, key paths, credential IDs, host-key trust, and history are excluded. ProxyCommand text is omitted and those hosts are blocked on import."))
                DialogText(T("호스트명·사용자명·서버 경로도 민감할 수 있습니다. 명령에 직접 넣은 토큰까지 자동 제거하지 않습니다. 공유 전 내용을 검토하세요. 각 기기에서 호스트의 인증 별칭에 맞는 키·계정을 직접 연결합니다.",
                             "Hostnames, usernames, and server paths may also be sensitive. Tokens embedded in command text are not automatically removed. Review the file before sharing. On each computer, bind your own key/account for each host's authentication alias."))
                Title(T("공유할 호스트 선택", "Choose hosts to share"), size: 13)
                ForEach(hosts) { host($0) }
                if hosts.isEmpty { DialogText(T("저장 호스트가 없습니다.", "No saved hosts yet.")) }
                Title(T("공유할 명령 템플릿 선택", "Choose command templates to share"), size: 13)
                ForEach(commands) { command in
                    VStack(alignment: .leading, spacing: 6) {
                        Check(command.name, isOn: isOn(\.commands, command.id)).accessibilityLabel(T("공유 명령 선택: \(command.name)", "Share command: \(command.name)"))
                        MonoBlock(command.text)
                    }
                }
            }
        }

        private func isOn<ID>(_ path: WritableKeyPath<Selection, Set<ID>>, _ id: ID) -> Binding<Bool> {
            Binding(get: { selection.value[keyPath: path].contains(id) },
                    set: { if $0 { selection.value[keyPath: path].insert(id) } else { selection.value[keyPath: path].remove(id) } })
        }

        @ViewBuilder
        private func host(_ host: HostProfile) -> some View {
            let name = host.displayName.isEmpty ? host.host : host.displayName
            if host.isTelnet {
                DialogText(T("\(name) · Telnet 호스트 (공유에서 제외)", "\(name) · Telnet host (excluded from sharing)"))
            } else if host.isCommand {
                DialogText(T("\(name) · 외부 터미널 즐겨찾기 (이 Mac 전용, 공유에서 제외)", "\(name) · external terminal favorite (local to this Mac; excluded from sharing)"))
            } else {
                VStack(alignment: .leading, spacing: 3) {
                    Check("\(name) · \(host.username)@\(host.host):\(host.port)", isOn: isOn(\.hosts, host.id)).accessibilityLabel(T("공유 호스트 선택: \(name)", "Share host: \(name)"))
                    DialogText("\(host.groupName) · \(host.tags.joined(separator: ", ")) · \(host.route.kind.rawValue) · \(T("터널", "Tunnels")): \(host.tunnels.count)")
                    if let alias = host.authenticationAlias, !alias.isEmpty { DialogText(T("인증 별칭: \(alias)", "Authentication alias: \(alias)")) }
                }
            }
        }
    }
}
