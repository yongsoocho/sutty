import AppKit
import CryptoKit
import SwiftUI

/// Lists of commands that others wrote. Their text is only ever put into the input line.
struct CommandPack: Codable, Equatable {
    var id: String
    var name: String
    var version: Int
    var api: Int
    var permission: String
    var commands: [String]

    enum CodingKeys: String, CodingKey, CaseIterable { case id = "Id", name = "Name", version = "Version", api = "Api", permission = "Permission", commands = "Commands" }
    var title: String { "\(name) (\(id)) v\(version) · API 1 · preview" }
}

struct PackEntry: Codable, Equatable {
    var id: String
    var name: String
    var version: Int
    var api: Int
    var permission: String
    var sha256: String

    enum CodingKeys: String, CodingKey, CaseIterable { case id = "Id", name = "Name", version = "Version", api = "Api", permission = "Permission", sha256 = "Sha256" }
}

struct InstalledPack: Codable, Equatable {
    var current: CommandPack
    var previous: CommandPack?
    var isEnabled: Bool

    enum CodingKeys: String, CodingKey { case current = "Current", previous = "Previous", isEnabled = "Enabled" }
}

struct CommandPacks {
    struct Invalid: Error {}

    static let limit = 65536
    static let shared = CommandPacks(folder: AppFolder.file("Extensions"))

    let folder: URL

    // MARK: Reading

    static func isValid(id: String) -> Bool { id.wholeMatch(of: #/[a-z][a-z0-9-]{1,47}/#) != nil }

    static func check(_ pack: CommandPack) throws {
        guard isValid(id: pack.id), pack.api == 1, pack.permission == "preview", pack.version >= 1,
              pack.name.wholeMatch(of: #/[\p{L}0-9 ._\-]{1,64}/#) != nil, !pack.name.trimmed.isEmpty, (1...32).contains(pack.commands.count),
              pack.commands.allSatisfy({ !$0.trimmed.isEmpty && $0.wholeMatch(of: #/[ -~]{1,256}/#) != nil }) else { throw Invalid() }
    }

    /// Refuses fields this version does not know: they could mean something the user should see.
    private static func decode<Value: Decodable>(_ type: Value.Type, _ data: Data, fields: Set<String>) throws -> Value {
        guard data.count <= limit else { throw Invalid() }
        let object = try JSONSerialization.jsonObject(with: data)
        for item in (object as? [Any]) ?? [object] {
            guard let item = item as? [String: Any], Set(item.keys) == fields else { throw Invalid() }
        }
        return try JSONDecoder().decode(type, from: data)
    }

    static func parse(_ data: Data, expected: PackEntry? = nil) throws -> CommandPack {
        let pack = try decode(CommandPack.self, data, fields: Set(CommandPack.CodingKeys.allCases.map(\.rawValue)))
        try check(pack)
        if let expected {
            let digest = SHA256.hash(data: data).map { String(format: "%02X", $0) }.joined()
            guard expected == PackEntry(id: pack.id, name: pack.name, version: pack.version, api: pack.api, permission: pack.permission, sha256: digest) else { throw Invalid() }
        }
        return pack
    }

    static func parseCatalog(_ data: Data) throws -> [PackEntry] {
        let entries = try decode([PackEntry].self, data, fields: Set(PackEntry.CodingKeys.allCases.map(\.rawValue)))
        guard entries.count <= 100, Set(entries.map(\.id)).count == entries.count else { throw Invalid() }
        for entry in entries {
            try check(CommandPack(id: entry.id, name: entry.name, version: entry.version, api: entry.api, permission: entry.permission, commands: ["preview"]))
            guard entry.sha256.wholeMatch(of: #/[A-F0-9]{64}/#) != nil else { throw Invalid() }
        }
        return entries
    }

    // MARK: Download

    private static func download(_ file: String) async throws -> Data {
        let source = URL(string: "https://raw.githubusercontent.com/yongsoocho/sutty/main")!.appending(path: "extensions").appending(path: file)
        return try await WebClient(timeout: 15, limit: limit).get(source)
    }

    static func catalog() async throws -> [PackEntry] { try parseCatalog(await download("catalog.json")) }
    static func download(_ entry: PackEntry) async throws -> CommandPack {
        guard isValid(id: entry.id) else { throw Invalid() }
        return try parse(await download(entry.id + ".json"), expected: entry)
    }

    // MARK: Installed

    private func file(_ id: String) throws -> URL {
        guard Self.isValid(id: id) else { throw Invalid() }
        return folder.appending(path: "pack-\(id).json")
    }

    private func read(_ id: String) throws -> InstalledPack? {
        let file = try file(id)
        guard FileManager.default.fileExists(atPath: file.path) else { return nil }
        let data = try Data(contentsOf: file)
        guard data.count <= 131072 else { throw Invalid() }
        let state = try JSONDecoder().decode(InstalledPack.self, from: data)
        try Self.check(state.current)
        if let previous = state.previous { try Self.check(previous) }
        guard state.current.id == id, state.previous == nil || state.previous?.id == id else { throw Invalid() }
        return state
    }

    /// Damaged files are left out.
    func installed() -> [InstalledPack] {
        let names = (try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []
        return names.sorted().compactMap { name in
            name.wholeMatch(of: #/pack-(.+)\.json/#).flatMap { try? read(String($0.1)) }
        }
    }

    private func save(_ state: InstalledPack) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        try JSONEncoder().encode(state).write(to: file(state.current.id), options: .atomic)
    }

    func install(_ pack: CommandPack) throws {
        try Self.check(pack)
        let old = try read(pack.id)
        if let old, old.current.version >= pack.version { throw Invalid() }
        try save(InstalledPack(current: pack, previous: old?.current, isEnabled: old?.isEnabled ?? true))
    }

    func toggle(_ id: String) throws {
        guard var state = try read(id) else { throw Invalid() }
        state.isEnabled.toggle()
        try save(state)
    }

    func restore(_ id: String) throws {
        guard let state = try read(id), let previous = state.previous else { throw Invalid() }
        try save(InstalledPack(current: previous, previous: nil, isEnabled: state.isEnabled))
    }

    func remove(_ id: String) throws { try FileManager.default.removeItem(at: file(id)) }
}

// MARK: - Dialog

extension CommandPacks {
    enum Action { case insert(CommandPack, String), toggle(String), restore(String), remove(CommandPack), review(PackEntry) }

    /// Stays open, one step after another, until the user closes it or takes a command.
    @MainActor static func show(for runner: CommandRunner) async {
        var catalog: [PackEntry] = []
        do {
            while true {
                let chosen = Box<Action?>(nil)
                let answer = await DialogCenter.shared.ask(T("명령 팩", "Command packs"), primary: T("GitHub 조회", "Browse GitHub"),
                                                           secondary: T("JSON 가져오기", "Import JSON"), close: T("닫기", "Close")) {
                    PackList(installed: shared.installed(), catalog: catalog) { action in
                        chosen.value = action
                        DialogCenter.shared.reply(.close)
                    }
                }
                switch chosen.value {
                case .insert(let pack, let command):
                    if await confirm(pack.name, command + "\n\n" + T("현재 탭의 입력 내용을 바꿉니다. 실행 전 대상을 확인하세요.", "Replace this tab's draft. Check the target before running."),
                                     T("입력창에 넣기", "Insert draft")) {
                        runner.draft = command
                        return runner.focus()
                    }
                case .toggle(let id): try shared.toggle(id)
                case .restore(let id): try shared.restore(id)
                case .remove(let pack): if await confirm(pack.name, pack.id, T("삭제", "Remove")) { try shared.remove(pack.id) }
                case .review(let entry): try await review(download(entry), "GitHub · SHA-256 " + entry.sha256)
                case nil:
                    switch answer {
                    case .primary: catalog = try await self.catalog()
                    case .secondary:
                        let panel = NSOpenPanel()
                        panel.allowedContentTypes = [.json]
                        guard panel.runModal() == .OK, let file = panel.url else { return }
                        let handle = try FileHandle(forReadingFrom: file)
                        defer { try? handle.close() }
                        try await review(parse(handle.read(upToCount: limit + 1) ?? Data()), T("로컬 파일 · 미검증", "Local file · unverified"))
                    case .close: return
                    }
                }
            }
        } catch {
            await DialogCenter.shared.tell(T("명령 팩", "Command packs"), T("팩 작업 실패. 네트워크, 파일 형식, 해시와 버전을 확인하세요.",
                                                                              "Pack operation failed. Check network, format, digest and version."))
        }
    }

    @MainActor private static func confirm(_ title: String, _ text: String, _ accept: String) async -> Bool {
        await DialogCenter.shared.ask(title, text, primary: accept) == .primary
    }

    @MainActor private static func review(_ pack: CommandPack, _ source: String) async throws {
        let text = source + "\n" + T("해시는 게시자의 신뢰성을 보장하지 않습니다. 명령을 검토하세요.", "Hashes do not establish publisher trust. Review every command.")
            + "\n\n" + pack.commands.joined(separator: "\n")
        if await confirm(pack.title, text, T("설치 / 갱신", "Install / update")) { try shared.install(pack) }
    }
}

private struct PackList: View {
    let installed: [InstalledPack]
    let catalog: [PackEntry]
    let act: (CommandPacks.Action) -> Void
    @State private var query = ""
    @Environment(\.palette) private var palette

    private func matches(_ name: String) -> Bool { query.isEmpty || name.localizedCaseInsensitiveContains(query) }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Field(T("이름 검색", "Search by name"), text: $query)
            ScrollView {
                VStack(alignment: .leading, spacing: 6) {
                    ForEach(installed.filter { matches($0.current.name) }, id: \.current.id) { state in
                        let pack = state.current
                        Text(verbatim: pack.title).font(.system(size: 13)).foregroundStyle(palette[.textPrimary])
                        if state.isEnabled {
                            ForEach(pack.commands, id: \.self) { command in Button(command) { act(.insert(pack, command)) } }
                        }
                        Button(state.isEnabled ? T("비활성화", "Disable") : T("활성화", "Enable")) { act(.toggle(pack.id)) }
                        if let previous = state.previous { Button("\(T("이전 버전 복원", "Restore previous")) v\(previous.version)") { act(.restore(pack.id)) } }
                        Button(T("삭제", "Remove")) { act(.remove(pack)) }
                    }
                    ForEach(catalog.filter { matches($0.name) }, id: \.id) { entry in
                        Button("GitHub · \(entry.name) v\(entry.version) · API 1 · preview") { act(.review(entry)) }
                    }
                }
                .buttonStyle(.sutty).frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(maxHeight: 320)
        }
    }
}
