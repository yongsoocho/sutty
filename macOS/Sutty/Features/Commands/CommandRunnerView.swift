import SwiftUI
import UniformTypeIdentifiers

/// The commands of a session with their results, and the line to type the next one.
struct CommandRunnerView: View {
    @ObservedObject var runner: CommandRunner
    @ObservedObject var ssh: SSHSession
    let session: TerminalSession
    let model: AppModel
    @State private var isBusyWithPacks = false
    @ObservedObject private var settings = SettingsStore.shared
    @Environment(\.palette) private var palette

    private var font: Font { Font(TerminalSurface.font(settings.current) as CTFont) }

    var body: some View {
        VStack(spacing: 0) {
            ScrollViewReader { scroll in
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 14) { ForEach(runner.cells) { cell in cellView(cell).id(cell.id) } }
                        .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 18).padding(.vertical, 14)
                }
                .onChange(of: runner.cells) { if let last = runner.cells.last { scroll.scrollTo(last.id, anchor: .bottom) } }
                .onAppear { if let last = runner.cells.last { scroll.scrollTo(last.id, anchor: .bottom) } }
            }
            input
        }
        .background(palette[.terminalBg])
    }

    private func cellView(_ cell: CommandCell) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            if let command = cell.command {
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Text(verbatim: "❯").fontWeight(.bold).foregroundStyle(palette[.accentTeal])
                    Text(verbatim: "[\(cell.number)]").foregroundStyle(palette[.accentTeal])
                    HighlightedText(text: command).fontWeight(.semibold).foregroundStyle(palette[.textPrimary]).frame(maxWidth: .infinity, alignment: .leading)
                    if cell.isRunning {
                        ProgressView().controlSize(.mini)
                        IconButton("stop.fill", T("명령 중지", "Stop command"), size: 20, fontSize: 9, isPlain: true) { runner.stop() }
                    }
                    if !cell.time.isEmpty { Text(verbatim: cell.time).font(.system(size: 10.5)).foregroundStyle(palette[.textFaint]).lineLimit(1) }
                    if let status = cell.status {
                        Text(verbatim: "exit \(status)").font(.system(size: 9.5)).foregroundStyle(palette[.textMuted]).lineLimit(1)
                            .padding(.horizontal, 5).padding(.vertical, 1).background(palette[.pillBg], in: RoundedRectangle(cornerRadius: 5))
                    }
                    paste(command, T("이 명령을 입력줄로", "Paste this command into the input line"))
                }
                .padding(.vertical, 4)
            }
            if !cell.output.isEmpty {
                HStack(alignment: .top, spacing: 10) {
                    HighlightedText(text: cell.output).foregroundStyle(palette[.terminalFg]).frame(maxWidth: .infinity, alignment: .leading).padding(.vertical, 6)
                    paste(cell.output, T("이 출력을 입력줄로", "Paste this output into the input line"))
                }
                .padding(.leading, 12).overlay(alignment: .leading) { Rectangle().fill(palette[.outputGuide]).frame(width: 2) }.padding(.leading, 4)
            }
        }
        .font(font)
    }

    private func paste(_ text: String, _ name: String) -> some View {
        Button {
            guard !text.trimmed.isEmpty else { return }
            runner.draft = text.trimmed
            runner.focus()
        } label: { Image(systemName: "arrow.down.to.line").font(.system(size: 10)).foregroundStyle(palette[.textFaint]).padding(3).contentShape(Rectangle()) }
            .buttonStyle(.plain).named(name)
    }

    private var input: some View {
        HStack(alignment: .top, spacing: 10) {
            Text(verbatim: "\(runner.directory) ❯").font(.system(size: 12, weight: .medium)).foregroundStyle(palette[.accentBlue]).lineLimit(1).truncationMode(.head)
                .frame(maxWidth: 300, alignment: .leading).fixedSize(horizontal: true, vertical: false).help(T("현재 경로", "Current directory"))
            VStack(alignment: .leading, spacing: 3) {
                TextBox(text: $runner.draft, label: T("명령", "Command"), isMonospaced: true, isEnabled: ssh.isConnected, focusRequest: runner.focusRequest,
                        onFocus: runner.reloadSuggestions, onReturn: { line in
                    // A line that ends with \ or ` goes on.
                    let line = line.replacing(#/\s+$/#, with: "")
                    if line.hasSuffix("\\") || line.hasSuffix("`") { return false }
                    runner.runDraft()
                    return true
                }, onAccept: { isTab in
                    guard !isTab || settings.current.acceptSuggestionWithTab, let suggestion = runner.suggestion else { return false }
                    runner.draft = suggestion
                    return true
                })
                .overlay(alignment: .topLeading) {
                    if runner.draft.isEmpty {
                        Text(verbatim: T("Enter=실행 · Shift+Enter=줄바꿈", "Enter = run · Shift+Enter = new line")).font(.system(size: 12.5))
                            .foregroundStyle(palette[.textPlaceholder]).lineLimit(1).allowsHitTesting(false).accessibilityHidden(true)
                    }
                }
                if let suggestion = runner.suggestion {
                    HStack(spacing: 7) {
                        Image(systemName: "lightbulb").font(.system(size: 9)).foregroundStyle(palette[.accentViolet])
                        Text(verbatim: suggestion).font(font).foregroundStyle(palette[.textMuted]).lineLimit(2)
                        Text(verbatim: settings.current.acceptSuggestionWithTab ? T("→ / Tab으로 적용", "→ / Tab to accept") : T("→로 적용", "→ to accept")).font(.system(size: 10.5)).foregroundStyle(palette[.textFaint])
                    }
                }
            }
            Button { runner.runDraft() } label: { Text(verbatim: "⏎").font(.system(size: 10)).foregroundStyle(palette[.textFaint]) }
                .buttonStyle(.sutty(.standard, height: 24)).disabled(!ssh.isConnected).named(T("실행 (Enter)", "Run (Enter)"))
            Button(T("명령 팩", "Packs")) {
                isBusyWithPacks = true
                Task {
                    await CommandPacks.show(for: runner)
                    isBusyWithPacks = false
                }
            }
            .buttonStyle(.sutty(.standard, height: 28)).disabled(isBusyWithPacks)
            Button("AI") { model.open(.assistant) }.buttonStyle(.sutty(.standard, height: 28)).named(T("AI 채팅", "AI Chat"))
        }
        .padding(.horizontal, 18).padding(.top, 10).padding(.bottom, 12).overlay(alignment: .top) { Line(role: .divider) }
    }
}
