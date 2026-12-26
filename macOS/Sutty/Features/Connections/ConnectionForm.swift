import SwiftUI
import UniformTypeIdentifiers

struct ConnectionForm: View {
    @State var draft: ConnectionDraft
    let connect: (TerminalSession.Kind) -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(spacing: 0) {
            Form {
                Picker("Connection", selection: $draft.service) {
                    Text("SSH").tag(ConnectionDraft.Service.ssh)
                    Text("Telnet").tag(ConnectionDraft.Service.telnet)
                }
                .pickerStyle(.segmented)
                if draft.service == .ssh {
                    LoginFields(login: $draft.target, name: "ssh")
                    Section {
                        Toggle("Connect through a jump host", isOn: $draft.usesJump)
                            .accessibilityIdentifier("usesJump")
                        if draft.usesJump { LoginFields(login: $draft.jump, name: "jump") }
                    }
                } else {
                    Section {
                        TextField("Host", text: $draft.target.host).accessibilityIdentifier("telnet.host")
                        TextField("Port", text: $draft.telnetPort).accessibilityIdentifier("telnet.port")
                    } footer: {
                        Label("""
                            Telnet is not encrypted. Anyone on the network can read or change everything, \
                            including your password. Use it only on a network you trust.
                            """, systemImage: "exclamationmark.triangle.fill")
                            .foregroundStyle(.orange)
                    }
                }
            }
            .formStyle(.grouped)
            HStack {
                Spacer()
                Button("Cancel", role: .cancel) { dismiss() }
                    .keyboardShortcut(.cancelAction)
                Button("Connect") {
                    draft.target.splitHost()
                    if let kind = draft.kind { connect(kind) }
                }
                .keyboardShortcut(.defaultAction)
                .disabled(!isComplete)
                .accessibilityIdentifier("connect")
            }
            .padding()
        }
        .frame(width: 460)
        .frame(minHeight: 380, maxHeight: 640)
    }

    private var isComplete: Bool {
        var complete = draft
        complete.target.splitHost()
        return complete.kind != nil
    }
}

private struct LoginFields: View {
    @Binding var login: ConnectionDraft.Login
    let name: String
    @State private var choosesKey = false

    var body: some View {
        TextField("Host", text: $login.host, prompt: Text(verbatim: "server.example"))
            .onSubmit { login.splitHost() }
            .accessibilityIdentifier("\(name).host")
        TextField("Port", text: $login.port).accessibilityIdentifier("\(name).port")
        TextField("User", text: $login.user).accessibilityIdentifier("\(name).user")
        Picker("Sign in with", selection: $login.method) {
            Text("Password").tag(ConnectionDraft.Method.password)
            Text("Private key").tag(ConnectionDraft.Method.key)
            Text("SSH agent").tag(ConnectionDraft.Method.agent)
            Text("Questions from the server").tag(ConnectionDraft.Method.interactive)
        }
        .accessibilityIdentifier("\(name).method")
        switch login.method {
        case .password:
            SecureField("Password", text: $login.password).accessibilityIdentifier("\(name).password")
        case .key:
            HStack {
                TextField("Key file", text: $login.keyPath, prompt: Text(verbatim: "~/.ssh/id_ed25519"))
                    .accessibilityIdentifier("\(name).key")
                Button("Choose…") { choosesKey = true }
            }
            .fileImporter(isPresented: $choosesKey, allowedContentTypes: [.item]) { result in
                if case .success(let file) = result { login.keyPath = file.path }
            }
            .fileDialogBrowserOptions(.includeHiddenFiles)
            SecureField("Passphrase, if the key has one", text: $login.passphrase).accessibilityIdentifier("\(name).passphrase")
        case .agent, .interactive:
            EmptyView()
        }
    }
}
