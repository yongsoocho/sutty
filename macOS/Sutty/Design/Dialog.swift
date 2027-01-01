import SwiftUI

/// Asks one question at a time over the window, like the dialogs of Sutty for Windows. A question
/// asked while another is open waits for its turn.
@MainActor
final class DialogCenter: ObservableObject {
    static let shared = DialogCenter()

    enum Answer { case primary, secondary, close }

    struct Request: Identifiable {
        let id: UUID
        let title: String
        let content: AnyView
        let primary: String?
        let secondary: String?
        let close: String
        let standard: Answer
        let isPrimaryEnabled: () -> Bool
        let width: CGFloat
        /// The main button deletes something, so it is red.
        let isDangerous: Bool
        fileprivate let answer: (Answer) -> Void
    }

    @Published private(set) var requests: [Request] = []
    var current: Request? { requests.first }
    /// The window whose keyboard a question takes.
    var window: () -> NSWindow? = { NSApp.keyWindow }
    /// The terminal that had the keyboard when the first question opened. It gets it back after the last answer.
    private weak var interrupted: TerminalSurface?

    /// - Parameter standard: The button that Return presses. Risky questions keep it on close.
    func ask(
        _ title: String, primary: String? = nil, secondary: String? = nil, close: String? = nil, standard: Answer = .close,
        width: CGFloat = 440, isDangerous: Bool = false, isPrimaryEnabled: @escaping () -> Bool = { true }, @ViewBuilder content: () -> some View
    ) async -> Answer {
        let view = AnyView(content())
        let id = UUID()
        return await withTaskCancellationHandler {
            await withCheckedContinuation { continuation in
            guard !Task.isCancelled else { return continuation.resume(returning: .close) }
            // Typing must not reach the terminal behind the question.
            let target = self.window()
            if self.requests.isEmpty {
                self.interrupted = target?.firstResponder as? TerminalSurface
                self.interrupted?.commitComposition()
            }
            target?.makeFirstResponder(nil)
            requests.append(Request(id: id, title: title, content: view, primary: primary, secondary: secondary,
                                    close: close ?? (primary == nil ? "OK" : T("취소", "Cancel")), standard: standard,
                                    isPrimaryEnabled: isPrimaryEnabled, width: width, isDangerous: isDangerous) { continuation.resume(returning: $0) })
            }
        } onCancel: { Task { @MainActor in self.withdraw(id) } }
    }

    /// The reason for the question has gone, such as a connection that broke. Takes the safe answer.
    private func withdraw(_ id: UUID) {
        guard let index = requests.firstIndex(where: { $0.id == id }) else { return }
        let request = requests.remove(at: index)
        returnKeyboard()
        request.answer(.close)
    }

    /// Without this the terminal takes no key after an answer until it is clicked. It happens before the
    /// answer is given, so whoever asked can still move the keyboard elsewhere or close the terminal.
    private func returnKeyboard() {
        guard requests.isEmpty, let terminal = interrupted else { return }
        interrupted = nil
        guard let window = terminal.window, !terminal.isHiddenOrHasHiddenAncestor else { return }
        window.makeFirstResponder(terminal)
    }

    func ask(_ title: String, _ message: String, primary: String? = nil, secondary: String? = nil, close: String? = nil,
             standard: Answer = .close, isDangerous: Bool = false) async -> Answer {
        await ask(title, primary: primary, secondary: secondary, close: close, standard: standard, isDangerous: isDangerous) { DialogText(message) }
    }

    func tell(_ title: String, _ message: String) async { _ = await ask(title, message) }

    /// Return in a field of the question presses the main button, if that is the one that is marked for it.
    func submit() { if let current, current.standard == .primary, current.isPrimaryEnabled() { reply(.primary) } }

    func reply(_ answer: Answer) {
        guard !requests.isEmpty else { return }
        let request = requests.removeFirst()
        returnKeyboard()
        request.answer(answer)
    }

    /// Takes the safe answer for a question whose reason has gone, such as a closed connection.
    func cancelAll() { while !requests.isEmpty { reply(.close) } }
}

struct DialogText: View {
    let text: String
    @Environment(\.palette) private var palette
    init(_ text: String) { self.text = text }

    var body: some View {
        Text(verbatim: text).font(.system(size: 13)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading)
    }
}

struct DialogHost: View {
    @ObservedObject var dialogs: DialogCenter
    @Environment(\.palette) private var palette

    var body: some View {
        if let request = dialogs.current {
            ZStack {
                Color.black.opacity(0.42).contentShape(Rectangle()).onTapGesture {}
                DialogCard(dialogs: dialogs, request: request).id(request.id)
            }
            .transition(.opacity)
            .accessibilityAddTraits(.isModal)
        }
    }
}

private struct DialogCard: View {
    let dialogs: DialogCenter
    let request: DialogCenter.Request
    @Environment(\.palette) private var palette
    @FocusState private var hasFocus: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            VStack(alignment: .leading, spacing: 14) {
                Title(request.title, size: 18)
                // Each view directly in ViewThatFits is an alternative, and only one is shown. So all of the content has to be one view.
                let content = VStack(alignment: .leading, spacing: 10) { request.content }
                ViewThatFits(in: .vertical) {
                    content
                    ScrollView { content }
                }
            }
            .padding(24)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(palette[.cardBg])
            Line(role: .cardBorder)
            // The content redraws itself while the user types; the buttons have to follow it.
            TimelineView(.periodic(from: .now, by: 0.2)) { _ in buttons }
                .padding(20)
        }
        .background(palette[.panelBg])
        .clipShape(RoundedRectangle(cornerRadius: 10))
        .overlay(RoundedRectangle(cornerRadius: 10).strokeBorder(palette[.cardBorder]))
        .shadow(color: .black.opacity(0.35), radius: 24, y: 8)
        .frame(width: request.width)
        .frame(maxHeight: 640)
        .padding(24)
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("dialog")
    }

    private var buttons: some View {
        HStack(spacing: 8) {
            if let title = request.primary { button(title, .primary).disabled(!request.isPrimaryEnabled()) }
            if let title = request.secondary { button(title, .secondary) }
            button(request.close, .close)
        }
    }

    @ViewBuilder
    private func button(_ title: String, _ answer: DialogCenter.Answer) -> some View {
        let isStandard = request.standard == answer
        let button = Button(title) { dialogs.reply(answer) }
            .buttonStyle(.sutty(isStandard ? .accent : answer == .primary && request.isDangerous ? .danger : .standard, fills: true))
            .accessibilityIdentifier("dialog.\(answer)")
        if isStandard, answer == .close {
            // One button takes one key, so Escape is on a button nobody sees.
            button.keyboardShortcut(.defaultAction)
                .background(Button("") { dialogs.reply(.close) }.keyboardShortcut(.cancelAction).opacity(0).accessibilityHidden(true))
        } else if isStandard {
            button.keyboardShortcut(.defaultAction)
        } else if answer == .close {
            button.keyboardShortcut(.cancelAction)
        } else {
            button
        }
    }
}
