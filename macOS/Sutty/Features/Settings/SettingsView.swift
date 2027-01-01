import SwiftUI

enum SettingsSection: CaseIterable {
    case appearance, terminal, connection, security, troubleshooting, window, about

    @MainActor var title: String {
        switch self {
        case .appearance: T("모양", "Appearance")
        case .terminal: T("터미널", "Terminal")
        case .connection: T("연결", "Connection")
        case .security: T("보안", "Security")
        case .troubleshooting: T("문제 해결", "Troubleshooting")
        case .window: T("창", "Window")
        case .about: T("정보", "About")
        }
    }

    var symbol: String {
        switch self {
        case .appearance: "paintbrush"
        case .terminal: "terminal"
        case .connection: "link"
        case .security: "lock"
        case .troubleshooting: "questionmark.circle"
        case .window: "macwindow"
        case .about: "info.circle"
        }
    }
}

struct SettingsPage: View {
    @ObservedObject var model: AppModel
    /// Nil follows the width of the window.
    @State private var isOpen: Bool?
    @Environment(\.palette) private var palette

    var body: some View {
        GeometryReader { proxy in
            let isOpen = isOpen ?? (proxy.size.width >= 1000)
            HStack(spacing: 0) {
                navigation(isOpen)
                VStack(spacing: 0) {
                    ScrollView {
                        section
                            .padding(EdgeInsets(top: 12, leading: proxy.size.width < 676 ? 12 : 20, bottom: 24, trailing: proxy.size.width < 676 ? 12 : 20))
                            .frame(maxWidth: 1040).frame(maxWidth: .infinity)
                    }
                    .id(model.settingsSection)
                    SaveProblem()
                }
            }
        }
        .background(palette[.sidePanelBg])
    }

    private func navigation(_ isOpen: Bool) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            IconButton("line.3.horizontal", T("탐색 메뉴", "Navigation"), isPlain: true) { self.isOpen = !isOpen }.padding(.bottom, 4)
            ForEach(SettingsSection.allCases, id: \.self) { section in
                let isSelected = section == model.settingsSection
                Button { model.settingsSection = section } label: {
                    HStack(spacing: 14) {
                        Image(systemName: section.symbol).font(.system(size: 14)).frame(width: 20)
                        if isOpen { Text(verbatim: section.title).font(.system(size: 12.5)).lineLimit(1) }
                    }
                    .foregroundStyle(palette[.textPrimary]).padding(.horizontal, 10)
                    .frame(maxWidth: .infinity, minHeight: 36, alignment: .leading)
                    .background(isSelected ? palette[.selectionBg] : .clear, in: RoundedRectangle(cornerRadius: 5))
                    .overlay(alignment: .leading) {
                        if isSelected { Capsule().fill(palette[.controlAccentFill]).frame(width: 3, height: 16) }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain).named(section.title).accessibilityAddTraits(isSelected ? .isSelected : [])
            }
            Spacer(minLength: 12)
            if isOpen { SaveFooter() }
        }
        .padding(.horizontal, 6).padding(.vertical, 6).frame(width: isOpen ? 196 : 52)
    }

    @ViewBuilder
    private var section: some View {
        switch model.settingsSection {
        case .appearance: AppearanceSettings()
        case .terminal: TerminalSettings()
        case .connection: ConnectionSettings(model: model)
        case .security: SecuritySettings()
        case .troubleshooting: TroubleshootingSettings(model: model)
        case .window: WindowSettings()
        case .about: AboutSettings(model: model)
        }
    }
}

private struct SaveFooter: View {
    @ObservedObject private var settings = SettingsStore.shared

    var body: some View {
        let words: (text: String, role: Palette.Role)? = switch settings.status {
        case .unchanged: (T("변경 사항은 자동 저장됩니다.", "Changes save automatically."), .textMuted)
        case .saving: (T("저장 중…", "Saving…"), .textMuted)
        case .saved: (T("자동 저장됨", "Saved automatically"), .statusGreen)
        // Below the page, where it also shows while the menu is closed.
        case .unreadable, .failed: nil
        }
        VStack(spacing: 6) {
            if let words { Note(words.text, words.role, size: 10.5).multilineTextAlignment(.center).frame(maxWidth: .infinity) }
            if let damaged = settings.damaged {
                Note(T("설정 파일이 손상되어 기본값으로 시작했습니다. 원본: \(damaged.lastPathComponent)",
                       "The settings file was damaged, so the defaults are used. The original: \(damaged.lastPathComponent)"), .statusRed, size: 10.5)
                    .help(damaged.path)
            }
        }
        .padding(.horizontal, 6).padding(.bottom, 6)
    }
}

/// Startup read failures only explain why. A failed save can be retried without another edit (R27 P03).
private struct SaveProblem: View {
    @ObservedObject private var settings = SettingsStore.shared

    var body: some View {
        switch settings.status {
        case .unreadable:
            Note(T("시작할 때 설정 파일을 읽지 못했습니다. 파일 접근 권한을 확인하세요.",
                   "Could not read the settings file at startup. Check file permissions."), .statusRed, size: 12)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 16).padding(.vertical, 8)
        case .failed(let isDenied):
            HStack(spacing: 12) {
                Note(isDenied ? T("저장 실패 — 파일 접근 권한을 확인하세요.", "Save failed — check file permissions.")
                        : T("저장 실패 — 설정 파일을 사용할 수 없습니다. 다시 시도하세요.", "Save failed — the settings file is unavailable. Try again."), .statusRed, size: 12)
                Button(T("다시 저장", "Retry save")) { settings.save() }.buttonStyle(.sutty).fixedSize().accessibilityIdentifier("settings.retry")
            }
            .padding(.horizontal, 16).padding(.vertical, 8)
        default: EmptyView()
        }
    }
}

// MARK: - Appearance

private struct AppearanceSettings: View {
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    /// Dark and Light first, then the others that are as dark or light as the current theme.
    static func themes(isDark: Bool) -> [String] {
        ThemeCatalog.presets.filter { $0.isDark == isDark }.map(\.name)
            .sorted { a, b in
                let isStandard = (["Dark", "Light"].contains(a), ["Dark", "Light"].contains(b))
                return isStandard.0 != isStandard.1 ? isStandard.0 : a.localizedCaseInsensitiveCompare(b) == .orderedAscending
            }
    }

    var body: some View {
        let theme = palette.theme
        VStack(alignment: .leading, spacing: 10) {
            Title(T("모양 / 언어", "Appearance"), size: 15)
            VStack(alignment: .leading, spacing: 8) {
                Labeled(T("언어", "Language")) {
                    Choice(selection: settings.binding(\.language), options: [("ko", "한국어"), ("en", "English")], label: T("언어", "Language"))
                }
                Note(T("현재 열린 화면에 즉시 반영됩니다. macOS가 제공하는 메뉴와 창은 Sutty를 다시 시작하면 바뀝니다.",
                       "Applies immediately to the currently open UI. Menus and panels of macOS follow after you restart Sutty."), size: 10.5)
            }
            .card(radius: 8)
            VStack(alignment: .leading, spacing: 6) {
                Text(verbatim: T("다크 모드", "Dark mode")).font(.system(size: 13))
                HStack(spacing: 10) {
                    Toggle(T("다크 모드", "Dark mode"), isOn: Binding(get: { theme.isDark }, set: { isDark in settings.change { $0.theme = isDark ? "Dark" : "Light" } }))
                        .labelsHidden().toggleStyle(.switch).controlSize(.small).tint(palette[.controlAccentFill])
                    Text(verbatim: theme.isDark ? T("켬", "On") : T("끔", "Off")).font(.system(size: 13)).accessibilityHidden(true)
                }
            }
            .foregroundStyle(palette[.textPrimary]).card(radius: 8)
            VStack(alignment: .leading, spacing: 12) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(verbatim: T("앱 테마", "Application theme")).font(.system(size: 13)).foregroundStyle(palette[.textPrimary])
                    Choice(selection: Binding(get: { theme.name }, set: { name in settings.change { $0.theme = name } }),
                           options: Self.themes(isDark: theme.isDark).map { ($0, $0) }, label: T("앱 테마", "Application theme"))
                }
                Title("Sutty", size: 14)
                HStack(spacing: 8) {
                    Note(T("준비", "Ready"), .statusGreen).frame(maxWidth: .infinity, alignment: .leading)
                    Note(T("재시도", "Retry"), .statusAmber).frame(maxWidth: .infinity, alignment: .leading)
                    Note(T("실패", "Failed"), .statusRed).frame(maxWidth: .infinity, alignment: .leading)
                }
                VStack(alignment: .leading, spacing: 7) {
                    Text(verbatim: "dev@staging:~$ ls").foregroundStyle(palette[.terminalFg])
                    Text(verbatim: "app.log  config  README.md").foregroundStyle(theme.ansi[4].color)
                    HStack(spacing: 3) { ForEach(theme.ansi.indices, id: \.self) { Rectangle().fill(theme.ansi[$0].color) } }.frame(height: 10)
                }
                .font(.system(size: 12, design: .monospaced)).padding(12).frame(maxWidth: .infinity, alignment: .leading)
                .background(palette[.terminalBg], in: RoundedRectangle(cornerRadius: 4)).accessibilityHidden(true)
                RoundedRectangle(cornerRadius: 2).fill(palette.accentGradient).frame(height: 4)
            }
            .card(radius: 8)
        }
    }
}

// MARK: - Terminal

/// Coding fonts that this Mac has.
enum TerminalFonts {
    static let known = ["SF Mono", "Menlo", "Monaco", "Consolas", "Cascadia Mono", "Cascadia Code", "JetBrains Mono", "Fira Code", "Source Code Pro", "D2Coding", "IBM Plex Mono"]

    static func isPresent(_ name: String, installed: [String]) -> Bool {
        name == AppSettings.systemFont || installed.contains { $0.lowercased() == name.lowercased() }
    }

    static func choices(installed: [String], current: String) -> [String] {
        let present = known.filter { isPresent($0, installed: installed) }
        return present.contains { $0.lowercased() == current.lowercased() } ? present : [current] + present
    }
}

private struct TerminalSettings: View {
    @ObservedObject private var settings = SettingsStore.shared
    @State private var problem = ""
    @State private var fonts: [String] = []

    var body: some View {
        let current = settings.current
        VStack(alignment: .leading, spacing: 10) {
            Title(T("터미널", "Terminal"), size: 15)
            VStack(alignment: .leading, spacing: 10) {
                Labeled(T("터미널 글꼴", "TERMINAL FONT")) {
                    Choice(selection: settings.binding(\.terminalFontFamily), options: TerminalFonts.choices(installed: fonts, current: current.terminalFontFamily).map {
                        ($0, TerminalFonts.isPresent($0, installed: fonts) ? $0 : T("\($0) (현재 설정)", "\($0) (current setting)"))
                    },
                           label: T("터미널 글꼴", "Terminal font"))
                }
                SettingNumber(T("글꼴 크기", "SIZE"), \.terminalFontSize, 8...32)
                Labeled(T("터미널 색상 테마", "TERMINAL COLOR THEME")) {
                    Choice(selection: settings.binding(\.terminalTheme),
                           options: [(ThemeCatalog.followApplication, T("앱 테마에 맞춤", "Follow application theme"))] + ThemeCatalog.presets.map { ($0.id, $0.terminalName) },
                           label: T("터미널 색상 테마", "Terminal color theme"))
                }
                HStack(alignment: .top, spacing: 8) {
                    Labeled(T("커서 모양", "CURSOR STYLE")) {
                        Choice(selection: settings.binding(\.terminalCursorStyle), options: [
                            ("bar", T("얇은 세로선", "Thin bar")), ("underline", T("밑줄 — 글자를 가리지 않음", "Underline — does not cover text")), ("block", T("블록", "Block")),
                        ], label: T("커서 모양", "Cursor style"))
                    }
                    SettingNumber(T("스크롤백 줄 수", "SCROLLBACK LINES"), \.terminalScrollbackLines, 100...50_000)
                }
                Labeled(T("터미널 인코딩 (새 SSH·Telnet 세션)", "TERMINAL ENCODING (NEW SSH AND TELNET SESSIONS)")) {
                    Choice(selection: settings.binding(\.terminalEncoding), options: TerminalEncoding.allCases.map { ($0.rawValue, $0.rawValue) },
                           label: T("터미널 인코딩", "Terminal encoding"))
                }
                Note(T("열려 있는 탭은 바뀌지 않습니다. 탭마다 터미널 위의 메뉴에서 바꿀 수 있습니다.",
                       "Open tabs keep theirs. Each tab can change its own in the menu above its terminal."))
                SettingSwitch(T("흐린 터미널 글자색 보정", "Correct faint terminal text colors"), \.terminalContrastCorrection,
                              on: T("읽기 쉽게 보정 (기본)", "Readable colors (default)"), off: T("원본 색상 그대로 표시", "Show original colors"),
                              tip: T("배경과 비슷해 읽기 어려운 글자만 화면에서 조정합니다. 복사한 내용은 바뀌지 않습니다.",
                                     "Adjusts only text that is too close to its background, and only on screen. Copied text does not change."))
                SettingSwitch(T("터미널 커서 깜박임", "Blinking terminal cursor"), \.terminalCursorBlink)
                SettingSwitch(T("긴 내용을 붙여넣기 전에 확인", "Ask before pasting long text"), \.terminalConfirmLongPaste,
                              on: T("확인 후 붙여넣기 (기본)", "Ask first (default)"), off: T("묻지 않고 붙여넣기", "Paste without asking"),
                              tip: T("터미널 우클릭과 ⌘V에 적용됩니다. 아래 두 기준 중 하나라도 넘으면 묻습니다.",
                                     "Applies to terminal right click and ⌘V. Asks when either limit below is reached."))
                HStack(alignment: .top, spacing: 8) {
                    SettingNumber(T("확인할 줄 수 (이상)", "ASK FROM LINES"), \.terminalLongPasteLines, 2...10_000)
                    SettingNumber(T("확인할 글자 수 (이상)", "ASK FROM CHARACTERS"), \.terminalLongPasteCharacters, 100...1_000_000)
                }
                .disabled(!current.terminalConfirmLongPaste)
                shortcut(T("오른쪽으로 분할 단축키", "SPLIT RIGHT SHORTCUT"), \.splitPaneShortcut)
                shortcut(T("아래로 분할 단축키", "SPLIT DOWN SHORTCUT"), \.splitPaneDownShortcut)
                shortcut(T("마지막 분할 합치기 단축키", "JOIN NEWEST SPLIT SHORTCUT"), \.mergePaneShortcut)
                Note(T("칸을 선택하고 새 키 조합을 누르세요. 지정한 키는 터미널로 전달되지 않습니다. Control 조합은 항상 터미널로 전달되므로 ⌘를 포함해야 합니다.",
                       "Select a box and press the new keys. Assigned keys do not reach the terminal. Control combinations always go to the terminal, so shortcuts need ⌘."))
                if !problem.isEmpty { Note(problem, .statusRed) }
                Button(T("분할 단축키 기본값", "Restore default split shortcuts")) {
                    problem = ""
                    settings.change {
                        $0.splitPaneShortcut = PaneShortcut.defaultSplit
                        $0.splitPaneDownShortcut = PaneShortcut.defaultSplitDown
                        $0.mergePaneShortcut = PaneShortcut.defaultMerge
                    }
                }
                .buttonStyle(.sutty(.standard))
                Group {
                    SettingSwitch(T("Backspace를 Ctrl+H로 보내기", "Backspace sends Ctrl+H"), \.terminalBackspaceSendsControlH,
                                  tip: T("Backspace가 한 글자를 지우지 않고 공백이나 ^?를 남기는 서버에서 켜세요. 기본값은 DEL(0x7F)입니다.",
                                         "Turn on for servers where Backspace leaves a space or ^? instead of erasing. The default is DEL (0x7F)."))
                    SettingSwitch(T("Home·End를 VT220 방식으로 보내기", "Home and End send VT220 sequences"), \.terminalHomeEndSendsTilde,
                                  tip: T("Home·End가 줄의 처음과 끝으로 이동하지 않는 서버에서 켜세요.", "Turn on for servers where Home and End do not move to the start and end of the line."))
                    SettingSwitch(T("화면 읽기 프로그램 모드", "Screen reader mode"), \.terminalScreenReaderMode,
                                  tip: T("VoiceOver가 켜져 있으면 새 터미널 출력을 읽어 줍니다.", "VoiceOver reads new terminal output while it is on."))
                    SettingSwitch(T("로컬 셸 프로필 불러오기", "Load local shell profile"), \.loadLocalShellProfile,
                                  on: T("새 로컬 탭에 적용", "Enabled for new local tabs"), off: T("새 로컬 탭에 미적용", "Disabled for new local tabs"))
                    Note(T("가운데 화면은 항상 셸입니다. + 메뉴에서 기본 셸 또는 bash를 열고, 명령 도구는 옆 패널에서 사용하세요.",
                           "The center always shows the shell. Open the default shell or bash from the + menu and use command tools in the side panel."))
                    SettingSwitch(T("로컬 셸·프로그램 종료 시 해당 탭 자동 닫기", "Automatically close the tab when its local shell or program exits"), \.autoCloseDisconnectedTabs,
                                  on: T("자동 닫기 (기본)", "Close automatically (default)"), off: T("종료된 탭 유지", "Keep ended tabs open"))
                    Note(T("로컬 셸과 외부 프로그램 종료에 적용됩니다. SSH·Telnet은 로그아웃과 시간 초과를 확실히 구별할 수 없어 탭과 출력을 유지합니다. 전송이나 편집본이 있는 탭을 직접 닫을 때는 복구 위치를 안내하고 먼저 확인합니다.",
                           "Applies to local shells and external programs. SSH and Telnet tabs stay with their output, as a logout cannot be told from a timeout for certain. Closing a tab yourself asks first if it has transfers or editor copies, and shows where they are kept."))
                    SettingSwitch(T("마지막 세션을 닫으면 Sutty 종료", "Close Sutty when the last session is closed"), \.closeApplicationWithLastSession,
                                  on: T("Sutty 종료", "Close Sutty"), off: T("창 유지 (기본)", "Keep the window open (default)"))
                    Note(T("켜면 마지막 탭을 직접 닫거나 자동으로 닫힐 때 Sutty도 종료합니다. 다른 탭이나 분할 화면에 세션이 남아 있으면 종료하지 않습니다. 전송이나 편집본이 있으면 종료 전에 확인합니다.",
                           "When on, Sutty also closes when the last tab is closed by you or closes by itself. It stays open while a session remains in another tab or split pane. Transfers or editor copies require confirmation first."))
                    SettingSwitch(T("JSON / YAML 문법 강조", "JSON / YAML syntax highlighting"), \.enableStructuredTextHighlighting)
                    SettingSwitch(T("위험·경고 키워드 강조", "Critical and warning highlighting"), \.enableSeverityHighlighting)
                    SettingSwitch(T("명령 자동 제안", "Command suggestions"), \.enableCommandSuggestions)
                    SettingSwitch(T("Tab으로 제안 적용", "Accept suggestions with Tab"), \.acceptSuggestionWithTab)
                }
            }
            .card(radius: 8)
        }
        .task { fonts = await Task.detached { NSFontManager.shared.availableFontFamilies }.value }
    }

    private func shortcut(_ title: String, _ path: WritableKeyPath<AppSettings, String>) -> some View {
        ShortcutField(title: title, text: PaneShortcut.display(settings.current[keyPath: path])) { event in
            guard let shortcut = PaneShortcut(event: event)?.description else {
                return problem = T("⌘를 포함하고 다른 기능이 쓰지 않는 키를 누르세요.", "Use ⌘ with a key that has no other function.")
            }
            let others: [WritableKeyPath<AppSettings, String>] = [\.splitPaneShortcut, \.splitPaneDownShortcut, \.mergePaneShortcut].filter { $0 != path }
            guard !others.contains(where: { settings.current[keyPath: $0] == shortcut }) else {
                return problem = T("다른 분할 단축키가 이미 쓰는 키입니다.", "Another pane shortcut already uses these keys.")
            }
            problem = ""
            settings.change { $0[keyPath: path] = shortcut }
        } onClear: {
            problem = ""
            settings.change { $0[keyPath: path] = "" }
        }
    }
}

// MARK: - Window

private struct WindowSettings: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Title(T("창과 작업공간", "Window and workspace"), size: 15)
            VStack(alignment: .leading, spacing: 10) {
                FormLabel(T("작업공간 복원", "WORKSPACE RESTORE"))
                SettingSwitch(T("종료할 때 열린 탭 기억", "Remember tabs open at exit"), \.restoreWorkspaceOnStartup,
                              on: T("최대 16개 기억", "Remember up to 16"), off: T("기억 안 함", "Do not remember"))
                SettingSwitch(T("로컬 탭만 복원할 때도 확인", "Ask even when restoring only local tabs"), \.confirmWorkspaceRestore,
                              on: T("시작할 때 확인", "Ask at startup"), off: T("로컬 전용 작업공간 자동 복원", "Auto-restore local-only workspaces"))
                Note(T("SSH 탭이 있으면 항상 확인합니다. 로컬 탭과 저장 호스트 ID만 기록합니다. 비밀번호·키 암호·명령은 저장하거나 재실행하지 않습니다.",
                       "SSH tabs always require confirmation. Only local tabs and Saved Host IDs are recorded. Passwords, key passphrases, and commands are never saved or re-run."), size: 10.5)
            }
            .card(radius: 8)
            VStack(alignment: .leading, spacing: 10) {
                Note(T("입력값과 드래그 변경 모두 자동 저장되며 즉시 적용됩니다.", "Typed and dragged size changes save automatically and apply immediately."), size: 10.5)
                HStack(alignment: .top, spacing: 8) {
                    SettingNumber(T("창 너비", "MAIN WINDOW WIDTH"), \.mainWindowWidth, 720...7680, isAutomatic: true)
                    SettingNumber(T("창 높이", "MAIN WINDOW HEIGHT"), \.mainWindowHeight, 480...4320, isAutomatic: true)
                }
                SettingNumber(T("오른쪽 패널 너비 (pt, 300~800)", "RIGHT PANEL WIDTH (PT, 300~800)"), \.rightPanelWidth, 300...800, isAutomatic: true)
            }
            .card(radius: 8)
        }
    }
}

// MARK: - About

private struct AboutSettings: View {
    @ObservedObject var model: AppModel
    @State private var isBusy = false
    @State private var result: (text: String, isGood: Bool)?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Title(T("Sutty 정보", "About Sutty"), size: 15)
            VStack(alignment: .leading, spacing: 12) {
                HStack(spacing: 12) {
                    Logo().frame(width: 44, height: 44).frame(width: 64, height: 64).background(palette[.selectionBg], in: RoundedRectangle(cornerRadius: 14))
                    VStack(alignment: .leading, spacing: 4) {
                        Title("Sutty \(AppInfo.version)", size: 17)
                        Text(verbatim: "ALPHA").font(.system(size: 9.5, weight: .bold)).foregroundStyle(palette[.selectionForeground])
                            .padding(.horizontal, 8).padding(.vertical, 3).background(palette[.selectionBg], in: Capsule())
                        Text(verbatim: AppInfo.build.isEmpty ? T("로컬 빌드", "Local build") : "Build \(AppInfo.build)")
                            .font(.system(size: 10, design: .monospaced)).foregroundStyle(palette[.textMuted])
                    }
                }
                Note(T("macOS 14 이상 · Apple Silicon (M1 이상) · 로컬 우선 SSH/SFTP 작업공간", "macOS 14 or later · Apple silicon (M1 or later) · Local-first SSH/SFTP workspace"))
            }
            .card(radius: 8)
            AuthorAndLicense()
            VStack(alignment: .leading, spacing: 9) {
                FormLabel(T("알림", "Alpha notice"))
                Note(T("현재 macOS Alpha는 Apple 공증을 받지 않은 시험 배포물입니다.", "The current macOS Alpha is an evaluation build that Apple has not notarized."), .statusAmber)
                Note(T("공식 Release의 SHA-256을 확인하고 개발·테스트 환경에서 먼저 사용하세요. 실서버 호환성 및 서명 설치 인수는 아직 진행 중입니다.",
                       "Verify SHA-256 from the official Release and evaluate it in development or test environments first. Real-server compatibility and signed installation are still being verified."), size: 10.5)
                HStack(spacing: 16) {
                    Link(T("Alpha 다운로드", "Download Alpha"), destination: URL(string: "https://github.com/yongsoocho/sutty/releases")!)
                    Link(T("보안 정책", "Security policy"), destination: URL(string: "https://github.com/yongsoocho/sutty/security/policy")!)
                }
                .font(.system(size: 13)).foregroundStyle(palette[.accentBlue])
            }
            .card(radius: 8)
            VStack(alignment: .leading, spacing: 10) {
                Text(verbatim: T("초기화", "Reset")).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(palette[.statusRed])
                Note(T("초기화할 대상을 선택하세요. 실행 전에 다시 확인합니다.", "Choose what to reset. You will be asked to confirm."))
                Button(T("설정 초기화", "Reset settings")) { reset(resetSettings) }.buttonStyle(.sutty(.danger, height: 38, fills: true))
                Note(T("테마·언어·터미널·연결 기본값·창 설정을 기본값으로 되돌립니다.", "Restore defaults for themes, language, terminal, connections, and window preferences."), size: 10.5)
                Button(T("SQLite 데이터 초기화", "Reset SQLite data")) { reset(resetData) }.buttonStyle(.sutty(.danger, height: 38, fills: true))
                Note(T("저장 호스트·접속 기록·명령 템플릿·연결 즐겨찾기와 최근 기록을 삭제합니다.", "Delete saved hosts, connection history, command templates, launcher favorites, and launcher history."), size: 10.5)
                if let result { Note(result.text, result.isGood ? .statusGreen : .statusRed) }
            }
            .disabled(isBusy).card(radius: 8)
            .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.statusRed]))
        }
    }

    private func reset(_ action: @escaping () async -> Void) {
        guard !isBusy else { return }
        isBusy = true
        Task {
            await action()
            isBusy = false
        }
    }

    private func isSure(_ title: String, _ message: String) async -> Bool {
        await DialogCenter.shared.ask(title, message, primary: T("초기화", "Reset"), isDangerous: true) == .primary
    }

    private func resetSettings() async {
        guard await isSure(T("설정을 초기화할까요?", "Reset settings?"),
                           T("테마·언어·터미널·연결·창 등 모든 앱 설정을 기본값으로 되돌립니다. 저장 호스트와 SQLite 데이터는 유지됩니다.",
                             "Restore all app preferences, including themes, language, terminal, connection defaults, and window settings. Saved hosts and SQLite data are kept. Continue?")) else { return }
        result = SettingsStore.shared.reset()
            ? (T("설정을 기본값으로 초기화했습니다.", "Settings restored to defaults."), true)
            : (T("설정을 초기화하지 못했습니다. 파일 접근 권한과 저장 공간을 확인하세요.", "Could not reset settings. Check file access and available storage."), false)
    }

    private func resetData() async {
        let deletesCredentials = Box(false)
        let answer = await DialogCenter.shared.ask(T("SQLite 데이터를 초기화할까요?", "Reset SQLite data?"), primary: T("초기화", "Reset"), isDangerous: true) {
            DialogText(T("저장 호스트, 접속 기록, 명령 템플릿, 연결 즐겨찾기와 최근 기록 등 sutty.db의 모든 사용자 데이터를 삭제합니다. 이 작업은 되돌릴 수 없습니다. 앱 설정·키 신뢰·전송 복구 파일과 열린 세션은 유지됩니다.",
                         "Delete all user data in sutty.db, including saved hosts, connection history, command templates, launcher favorites, and launcher history. This cannot be undone. App settings, trusted keys, transfer recovery files, and open sessions are kept. Continue?"))
            BoxCheck(box: deletesCredentials, label: T("이 Mac의 키체인에 저장한 호스트 비밀번호와 키 암호도 삭제", "Also delete the host passwords and key passphrases saved in this Mac's Keychain"))
        }
        guard answer == .primary else { return }
        let isChosen = deletesCredentials.value
        do {
            let kept = try await Task.detached { () -> Int in
                // Listed first, and looked up again after the reset: what another window saves meanwhile stays.
                let credentials = isChosen ? try CredentialVault.hosts.ids() : []
                try Database.shared.reset()
                return credentials.count { (try? HostStore.shared.discardCredential($0)) == nil }
            }.value
            StoreChange.post(StoreChange.hosts)
            StoreChange.post(StoreChange.commands)
            StoreChange.post(StoreChange.launcher)
            model.hosts.reload()
            result = kept == 0 ? (T("SQLite 데이터를 초기화했습니다.", "SQLite data reset."), true)
                : (T("SQLite 데이터는 초기화했지만 키체인 자격증명 \(kept)개를 삭제하지 못했습니다. 키체인 접근 앱에서 'Sutty' 항목을 확인하세요.",
                     "SQLite data was reset, but \(kept) Keychain credential(s) could not be deleted. Check the 'Sutty' items in Keychain Access."), false)
        } catch {
            result = (T("SQLite 초기화를 완료하지 못했습니다. 데이터베이스 접근 상태를 확인한 후 다시 시도하세요.", "Could not complete the SQLite reset. Check database access and try again."), false)
        }
    }
}

/// Who made Sutty, and the terms for it and for what it contains.
private struct AuthorAndLicense: View {
    /// For the language, which resetting the settings on this page can change.
    @ObservedObject private var settings = SettingsStore.shared
    @State private var problem: String?
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            FormLabel(T("제작자 및 라이선스", "Author and license"))
            row("person", "yongsoocho", T("Sutty 제작자", "Creator of Sutty")) {
                Link(T("홈페이지", "Website"), destination: URL(string: "https://yongsoocho.github.io/sutty/")!)
            }
            Line(role: .cardBorder)
            row("doc.text", "MIT License", T("저작권·허가 고지를 유지하면 사용·수정·재배포할 수 있으며, 보증은 제공되지 않습니다.",
                                             "Use, modify and redistribute it if you keep the copyright and permission notice. Provided without warranty.")) {
                Button(T("라이선스 전문", "Full license")) { open(.license, T("라이선스 전문을 열 수 없습니다.", "Could not open the license.")) }
            }
            Line(role: .cardBorder)
            row("books.vertical", T("오픈소스 고지", "Open-source notices"),
                T("포함된 외부 구성 요소의 출처 및 라이선스", "Sources and licenses for included third-party components")) {
                Button(T("고지 보기", "View notices")) { open(.notices, T("오픈소스 고지를 열 수 없습니다.", "Could not open the open-source notices.")) }
            }
            Line(role: .cardBorder)
            Note("Copyright © 2026 yongsoocho")
            if let problem { Note(problem, .statusRed) }
        }
        .card(radius: 8)
    }

    private func row(_ symbol: String, _ title: String, _ text: String, @ViewBuilder link: () -> some View) -> some View {
        HStack(spacing: 12) {
            Image(systemName: symbol).font(.system(size: 16)).foregroundStyle(palette[.selectionForeground]).frame(width: 20).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(verbatim: title).font(.system(size: 12.5)).foregroundStyle(palette[.textPrimary])
                Note(text)
            }
            link().buttonStyle(.link).font(.system(size: 13)).foregroundStyle(palette[.accentBlue]).fixedSize()
        }
    }

    private func open(_ document: ShippedDocument, _ failure: String) { problem = document.open() ? nil : failure }
}

/// A text that the app contains, so that it opens without a network. The copy on the web is for an app that lost it.
enum ShippedDocument: CaseIterable {
    case license, notices

    var file: URL? { Bundle.main.url(forResource: self == .license ? "LICENSE" : "ThirdPartyNotices", withExtension: "txt") }
    var page: URL {
        URL(string: "https://github.com/yongsoocho/sutty/blob/main/" + (self == .license ? "LICENSE" : "macOS/Sutty/Resources/ThirdPartyNotices.txt"))!
    }

    @MainActor func open() -> Bool { file.map { NSWorkspace.shared.open($0) } == true || NSWorkspace.shared.open(page) }
}
