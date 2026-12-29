import SwiftUI

/// The tab that the commands go to. Its name and environment can come or change while the panel is open, so the tab and its
/// connection are observed. So are the settings, for the language: what this view is given stays the same.
private struct CommandTarget: View {
    @ObservedObject var session: TerminalSession
    @ObservedObject private var settings = SettingsStore.shared

    init(session: TerminalSession) { self.session = session }

    static func text(_ session: TerminalSession) -> String {
        (MultiCommand.isProduction(session) ? "PROD · " : "") + (session.name == session.endpoint ? session.name : "\(session.name) · \(session.endpoint)")
    }

    private static func line(_ session: TerminalSession) -> Note {
        Note(T("실행 대상: ", "Runs on: ") + text(session), MultiCommand.isProduction(session) ? .statusRed : .textMuted)
    }

    var body: some View {
        if let ssh = session.ssh { Remote(session: session, ssh: ssh) } else { Self.line(session) }
    }

    private struct Remote: View {
        @ObservedObject var session: TerminalSession
        @ObservedObject var ssh: SSHSession
        @ObservedObject private var settings = SettingsStore.shared

        init(session: TerminalSession, ssh: SSHSession) { (self.session, self.ssh) = (session, ssh) }

        var body: some View { CommandTarget.line(session) }
    }
}

/// The library of commands: search, add, fill in the values and run.
struct CommandPanel: View {
    /// Says below the title that commands go to the checked sessions.
    var isBroadcast = false
    /// The tab that the commands go to, unless they go to the checked sessions.
    var target: TerminalSession?
    /// Returns true when the command was accepted.
    let run: (SavedCommand, String) async -> Bool

    @State private var commands: [SavedCommand] = []
    @State private var query = ""
    @State private var isAdding = false
    @State private var name = ""
    @State private var text = ""
    @State private var open: Int?
    @State private var values: [Int: [Int: String]] = [:]
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    init(isBroadcast: Bool = false, review: @escaping (SavedCommand, String) async -> Bool) { (self.isBroadcast, run) = (isBroadcast, review) }

    /// Runs right away in this tab, and in no other that takes its place meanwhile. The command counts as used.
    init(target: TerminalSession?, model: AppModel) {
        self.target = target
        run = { command, text in
            try? CommandLibrary.shared.countUse(command.id)
            Task { await model.run(text, in: target) }
            return true
        }
    }

    private var shown: [SavedCommand] {
        let query = query.trimmed
        return query.isEmpty ? commands : commands.filter { $0.name.localizedCaseInsensitiveContains(query) || $0.text.localizedCaseInsensitiveContains(query) }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 5) {
                Title(T("명령 모음집", "Command library"), size: 15)
                if isBroadcast { Note(T("저장 명령도 체크한 세션에만 전송합니다.", "Saved commands also run only on checked sessions.")) }
                if let target { CommandTarget(session: target) }
            }
            Field(T("명령어 검색...", "Search commands..."), text: $query)
            Expander(T("+ 새 명령", "+ New command"), isOpen: $isAdding) {
                VStack(alignment: .leading, spacing: 8) {
                    Field(T("이름 (예: 디스크 사용량)", "Name (e.g. Disk usage)"), text: $name, size: 12)
                    Field("lvcreate -n $1 -L $2", text: $text, isMonospaced: true, size: 11.5, onSubmit: add)
                    Note(T("$1, $2 … 자리표시자를 넣으면 실행할 때 값을 입력받습니다.", "Use $1, $2 … placeholders to be prompted for values at run time."), size: 10.5)
                    Button(T("추가", "Add"), action: add).buttonStyle(.sutty(.accent, height: 30, fills: true))
                }
            }
            ScrollView {
                LazyVStack(spacing: 6) {
                    ForEach(shown) { command in card(command) }
                    if shown.isEmpty {
                        Text(verbatim: T("저장된 명령이 없습니다", "No saved commands yet")).font(.system(size: 12)).foregroundStyle(palette[.textMuted]).padding(.top, 30)
                    }
                }
                .padding(.bottom, 12)
            }
        }
        .onAppear(perform: load)
        // A tab can end while a value is typed. What was meant for its server must not run on the next one.
        .onChange(of: target?.id) { open = nil }
        .onChange(of: settings.current.language) { load() }
        .onReceive(NotificationCenter.default.publisher(for: StoreChange.commands)) { _ in load() }
    }

    private func load() { commands = (try? CommandLibrary.shared.all(korean: settings.current.language != "en")) ?? [] }

    private func add() {
        guard !name.trimmed.isEmpty, !text.trimmed.isEmpty else { return }
        do { try CommandLibrary.shared.add(name: name.trimmed, text: text.trimmed) } catch { return Notices.shared.show(error.localizedDescription) }
        (name, text, isAdding) = ("", "", false)
    }

    private func card(_ command: SavedCommand) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            HStack(spacing: 6) {
                Text(verbatim: command.name).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1)
                    .frame(maxWidth: .infinity, alignment: .leading)
                IconButton("play.fill", T("명령 실행", "Run command"), size: 22, fontSize: 10, role: .accentBlue) {
                    if command.parameters.isEmpty { submit(command) } else { open = open == command.id ? nil : command.id }
                }
                .accessibilityLabel("\(T("명령 실행", "Run command")) \(command.name)")
                IconButton("trash", T("명령 삭제", "Delete command"), size: 22, fontSize: 10, role: .textFaint) { try? CommandLibrary.shared.delete(command.id) }
                    .accessibilityLabel("\(T("명령 삭제", "Delete command")) \(command.name)")
            }
            Text(verbatim: command.text).font(.system(size: 11, design: .monospaced)).foregroundStyle(palette[.textMuted]).lineLimit(3)
                .padding(.horizontal, 8).padding(.vertical, 6).frame(maxWidth: .infinity, alignment: .leading)
                .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 5))
            if open == command.id {
                VStack(spacing: 6) {
                    ForEach(command.parameters, id: \.self) { number in
                        Field(T("$\(number) 값 입력", "Value for $\(number)"), text: Binding { values[command.id]?[number] ?? "" } set: { values[command.id, default: [:]][number] = $0 },
                              size: 11.5) { submit(command) }
                    }
                    Button(T("실행", "Run")) { submit(command) }.buttonStyle(.sutty(.accent, height: 30, fills: true))
                }
            }
        }
        .padding(.horizontal, 11).padding(.vertical, 10).background(palette[.cardBg], in: RoundedRectangle(cornerRadius: 8))
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
    }

    private func submit(_ command: SavedCommand) {
        Task {
            guard let text = command.filledSafely(values[command.id] ?? [:]) else {
                return await DialogCenter.shared.tell(T("입력값 확인", "Check arguments"), command.id == CommandLibrary.createVolume
                    ? T("논리 볼륨 이름, 크기(예: 10G), 볼륨 그룹을 순서대로 입력하세요. 하이픈으로 시작할 수 없습니다.",
                        "Enter the LV name, size (e.g. 10G) and volume group in order. Values cannot start with a hyphen.")
                    : T("모든 인수를 한 줄씩 입력하세요.", "Enter a single-line value for each argument."))
            }
            if command.id == CommandLibrary.createVolume {
                guard await DialogCenter.shared.ask(T("논리 볼륨 생성 확인", "Confirm logical volume creation"),
                                                    T("실행하면 디스크 공간을 할당합니다. 대상과 크기를 확인하세요.", "This allocates disk space. Verify the target and size.") + "\n\n"
                                                        + (target.map { CommandTarget.text($0) + "\n" } ?? "") + text,
                                                    primary: T("계속", "Continue")) == .primary else { return }
            }
            if await run(command, text) { open = nil }
        }
    }
}
