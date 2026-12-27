import SwiftUI

/// A question about one connection, shown inside its own pane. Other sessions stay usable, and
/// it is always clear which server is asking.
struct QuestionCard: View {
    let question: TerminalSession.Question
    let isActive: Bool

    var body: some View {
        Group {
            switch question {
            case .hostKey(let key, let endpoint, let reply): HostKeyCard(key: key, endpoint: endpoint, reply: reply, isActive: isActive)
            case .prompts(let title, let prompts, let reply): PromptCard(title: title, prompts: prompts, reply: reply, isActive: isActive)
            }
        }
        .padding(20)
        .frame(maxWidth: 440)
        .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
        .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(.separator))
        .padding()
    }
}

private struct HostKeyCard: View {
    let key: HostKey
    let endpoint: Endpoint
    let reply: (HostKeyDecision) -> Void
    let isActive: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("Unknown SSH host").font(.headline)
            Text("This server's host key is not saved yet. Check the fingerprint with the server's administrator.")
            VStack(alignment: .leading, spacing: 4) {
                Text(verbatim: endpoint.description).bold()
                Text(verbatim: key.type).foregroundStyle(.secondary)
                Text(verbatim: key.fingerprint).accessibilityIdentifier("fingerprint")
            }
            .font(.callout.monospaced())
            .textSelection(.enabled)
            HStack {
                Button("Cancel", role: .cancel) { reply(.cancel) }
                    .keyboardShortcut(isActive ? .defaultAction : nil) // Return must not trust a server by accident.
                Spacer()
                Button("Connect once") { reply(.once) }
                Button("Trust and save") { reply(.save) }
            }
        }
        .accessibilityElement(children: .contain)
        .accessibilityIdentifier("hostKeyQuestion")
    }
}

private struct PromptCard: View {
    let title: String
    let prompts: [SignInPrompt]
    let reply: ([String]?) -> Void
    let isActive: Bool
    @State private var answers: [String]
    @FocusState private var focused: Int?

    init(title: String, prompts: [SignInPrompt], reply: @escaping ([String]?) -> Void, isActive: Bool) {
        self.isActive = isActive
        self.title = title
        self.prompts = prompts
        self.reply = reply
        _answers = State(initialValue: prompts.map { _ in "" })
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            Text("The server asks").font(.headline)
            // This text comes from the server, so it is shown as plain text and marked as its words.
            if !title.isEmpty { Text(verbatim: title).foregroundStyle(.secondary).lineLimit(6) }
            ForEach(prompts.indices, id: \.self) { index in
                Text(verbatim: prompts[index].text).lineLimit(3)
                Group {
                    if prompts[index].isSecret {
                        SecureField("Answer", text: $answers[index])
                    } else {
                        TextField("Answer", text: $answers[index])
                    }
                }
                .labelsHidden()
                .textFieldStyle(.roundedBorder)
                .focused($focused, equals: index)
                .accessibilityIdentifier("answer\(index)")
            }
            HStack {
                Button("Cancel", role: .cancel) { reply(nil) }
                    .keyboardShortcut(isActive ? .cancelAction : nil)
                Spacer()
                Button("Continue") { reply(answers) }
                    .keyboardShortcut(isActive ? .defaultAction : nil)
            }
        }
        .onChange(of: isActive, initial: true) { _, active in
            focused = active && !prompts.isEmpty ? 0 : nil
        }
    }
}
