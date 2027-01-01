import SwiftUI

struct AssistantHeader: View {
    @ObservedObject var chats: Chats
    @Environment(\.palette) private var palette

    var body: some View {
        Image(systemName: "text.bubble").font(.system(size: 15)).foregroundStyle(palette[.accentTeal]).accessibilityHidden(true).padding(.leading, 6)
        Text(verbatim: T("AI 채팅", "AI Chat")).font(.system(size: 14, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(1)
        Spacer(minLength: 0)
        Button(T("+ 새 대화", "+ New chat")) { chats.open() }.buttonStyle(.sutty(.subtle, height: 28)).accessibilityIdentifier("chat.new")
        IconButton("gearshape", T("모델과 API 설정", "Model and API settings"), size: 32, fontSize: 13, isPlain: true) { chats.current?.toggleOptions() }
            .accessibilityIdentifier("chat.settings")
    }
}

struct AssistantView: View {
    @ObservedObject var chats: Chats
    @ObservedObject var workspace: Workspace
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            ScrollViewReader { scroll in
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 2) { ForEach(chats.chats) { tab($0) } }.padding(.horizontal, 8)
                }
                .frame(height: 34)
                .onChange(of: chats.selected) { scroll.scrollTo(chats.selected) }
            }
            if let chat = chats.current { ChatView(chat: chat, session: workspace.activeSession).id(chat.id) }
        }
        .onAppear { chats.current?.focus() }
        .onChange(of: chats.selected) { chats.current?.focus() }
    }

    private func tab(_ chat: Chat) -> some View {
        let isSelected = chat.id == chats.selected
        let name = T("대화 \(chat.number)", "Chat \(chat.number)")
        return HStack(spacing: 6) {
            Button { chats.selected = chat.id } label: {
                Text(verbatim: name).font(.system(size: 12, weight: isSelected ? .semibold : .regular)).foregroundStyle(palette[isSelected ? .textPrimary : .textMuted])
                    .padding(.leading, 10).frame(maxHeight: .infinity).contentShape(Rectangle())
            }
            .buttonStyle(.plain).accessibilityAddTraits(isSelected ? .isSelected : [])
            IconButton("xmark", T("\(name) 삭제", "Delete \(name)"), size: 22, fontSize: 9, isPlain: true) { chats.delete(chat) }.padding(.trailing, 5)
        }
        .frame(height: 32)
        .background(isSelected ? palette[.cardBg] : .clear, in: UnevenRoundedRectangle(topLeadingRadius: 8, topTrailingRadius: 8))
        .id(chat.id)
    }
}

private struct ChatView: View {
    @ObservedObject var chat: Chat
    let session: TerminalSession?
    @State private var isTyping = false
    @State private var isWarningOpen = false
    @FocusState private var editingServer: Bool
    @Environment(\.palette) private var palette

    var body: some View {
        GeometryReader { space in
            ZStack {
                VStack(spacing: 8) {
                    if space.size.height >= 300 {
                        Text(verbatim: address).font(.system(size: 12)).foregroundStyle(palette[.textMuted]).lineLimit(1).truncationMode(.tail)
                            .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 4).accessibilityIdentifier("chat.provider")
                    }
                    conversation.frame(maxWidth: .infinity, maxHeight: .infinity)
                    composer.frame(maxWidth: 760).frame(maxHeight: max(90, space.size.height * 0.65)).fixedSize(horizontal: false, vertical: true)
                }
                .padding(EdgeInsets(top: 6, leading: 10, bottom: 10, trailing: 10))
                .opacity(isCovered ? 0 : 1).allowsHitTesting(!isCovered).accessibilityHidden(isCovered)
                if chat.isShowingOptions { options.background(palette[.sidePanelBg]) }
                if let file = chat.preview { preview(file).background(palette[.sidePanelBg]) }
            }
        }
        .background(palette[.sidePanelBg])
    }

    private var isCovered: Bool { chat.isShowingOptions || chat.preview != nil }

    private var address: String {
        switch chat.provider {
        case .ollama: chat.provider.name + " · 127.0.0.1:11434"
        case .vllm: chat.provider.name + " · " + chat.server.authority
        case .lmStudio: chat.provider.name + " · 127.0.0.1:1234"
        default: chat.provider.name
        }
    }

    // MARK: Conversation

    @ViewBuilder private var conversation: some View {
        if chat.exchanges.isEmpty, chat.pending == nil { welcome } else {
            ScrollViewReader { scroll in
                ScrollView {
                    VStack(alignment: .leading, spacing: 24) {
                        ForEach(chat.exchanges) { exchange in
                            VStack(alignment: .leading, spacing: 10) {
                                prompt(exchange)
                                if let reply = exchange.reply {
                                    ReplyView(chat: chat, reply: reply, parts: exchange.parts, details: exchange.details).id(exchange.id)
                                }
                            }
                        }
                        if let pending = chat.pending {
                            VStack(alignment: .leading, spacing: 12) {
                                prompt(pending)
                                TypingDots().id("typing")
                            }
                        }
                    }
                    .padding(EdgeInsets(top: 8, leading: 4, bottom: 8, trailing: 12)).frame(maxWidth: 760).frame(maxWidth: .infinity)
                }
                .onAppear { if let last = chat.exchanges.last { scroll.scrollTo(last.id, anchor: .top) } }
                .onChange(of: chat.pending?.id) {
                    DispatchQueue.main.async {
                        if chat.pending != nil { scroll.scrollTo("typing", anchor: .bottom) } else if let last = chat.exchanges.last { scroll.scrollTo(last.id, anchor: .top) }
                    }
                }
            }
        }
    }

    private var welcome: some View {
        ViewThatFits(in: .vertical) {
            VStack(spacing: 8) {
                Image(systemName: "apple.terminal").font(.system(size: 24)).foregroundStyle(palette[.accentTeal]).accessibilityHidden(true)
                Text(verbatim: T("터미널 오류를 함께 살펴보세요", "Troubleshoot a terminal error")).font(.system(size: 16, weight: .semibold)).foregroundStyle(palette[.textPrimary])
                Group {
                    Text(verbatim: T("Return 전송 · ⌥Return 줄바꿈", "Return to send · ⌥Return for a new line"))
                    Text(verbatim: T("파일이나 화면을 첨부할 때는 비밀번호와 API 키가 보이지 않는지 확인하세요.", "Check files and screenshots for passwords and API keys before sending."))
                }
                .font(.system(size: 13)).foregroundStyle(palette[.textMuted])
            }
            .multilineTextAlignment(.center).frame(maxWidth: 300).fixedSize(horizontal: false, vertical: true)
            Color.clear
        }
    }

    /// The names of the files stand above the question, so that the bubble holds only what the user wrote.
    private func prompt(_ exchange: Chat.Exchange) -> some View {
        VStack(alignment: .trailing, spacing: 6) {
            ForEach(exchange.files) { file in
                HStack(spacing: 6) {
                    Image(systemName: file.isImage ? "photo" : "doc.text").font(.system(size: 12)).accessibilityHidden(true)
                    Text(verbatim: file.name).font(.system(size: 12)).lineLimit(1).truncationMode(.middle).frame(maxWidth: 200)
                }
                .foregroundStyle(palette[.textPrimary]).padding(.horizontal, 10).padding(.vertical, 5).fixedSize()
                .background(palette[.pillBg], in: RoundedRectangle(cornerRadius: 8)).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
                .help(file.name).accessibilityElement(children: .combine)
            }
            Text(verbatim: exchange.prompt).font(.system(size: 13.5)).lineSpacing(4).foregroundStyle(palette[.textPrimary]).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 14).padding(.vertical, 9).background(palette[.selectionBg], in: RoundedRectangle(cornerRadius: 14))
        }
        .padding(.leading, 32).frame(maxWidth: .infinity, alignment: .trailing)
    }

    // MARK: Composer

    private var composer: some View {
        VStack(spacing: 6) {
            if !chat.status.text.isEmpty { StatusLine(status: chat.status, showsIcon: true).padding(.horizontal, 4).accessibilityIdentifier("chat.status") }
            VStack(spacing: 7) {
                if !chat.files.isEmpty, chat.pending == nil {
                    ScrollView(.horizontal) { HStack(spacing: 6) { ForEach(chat.files) { chip($0) } }.padding(.bottom, 5) }.disabled(chat.isBusy)
                }
                TextBox(text: $chat.question, label: T("질문", "Question"), fontSize: 13.5, maximumHeight: 132, isEnabled: !chat.isBusy,
                        focusRequest: chat.focusRequest, breaksOnShift: false,
                        onFocus: { isTyping = true }, onBlur: { isTyping = false }, onReturn: { _ in chat.send(); return true })
                    .overlay(alignment: .topLeading) {
                        if chat.question.isEmpty {
                            Text(verbatim: chat.provider.isCloud
                                ? T("터미널에 대해 질문하세요\nAPI 요금이 부과될 수 있습니다.", "Ask about your terminal\nAPI charges may apply.")
                                : T("터미널에 대해 질문하세요", "Ask about your terminal"))
                                .font(.system(size: 13.5)).foregroundStyle(palette[.textMuted]).allowsHitTesting(false).accessibilityHidden(true)
                        }
                    }
                    .frame(minHeight: 44, alignment: .top).padding(.horizontal, 6).padding(.vertical, 4).accessibilityIdentifier("chat.question")
                HStack(spacing: 4) {
                    IconButton("plus", T("파일 첨부", "Attach files"), size: 32, fontSize: 15, isPlain: true) { chat.attachFiles() }.disabled(chat.isBusy)
                    CaptureButton(chat: chat, session: session)
                    Spacer(minLength: 0)
                    modelMenu
                    if chat.isBusy {
                        Button { chat.cancel() } label: { Image(systemName: "stop.fill").font(.system(size: 12, weight: .medium)) }
                            .buttonStyle(RoundButton(isAccent: false)).named(T("취소", "Cancel")).accessibilityIdentifier("chat.cancel")
                    } else {
                        Button { chat.send() } label: { Image(systemName: "arrow.up").font(.system(size: 14, weight: .semibold)) }
                            .buttonStyle(RoundButton()).disabled(!chat.canSend)
                            .help(T("전송 (Return)", "Send (Return)")).accessibilityLabel(T("전송", "Send")).accessibilityIdentifier("chat.send")
                    }
                }
            }
            .padding(8)
            .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 16))
            .overlay(RoundedRectangle(cornerRadius: 16).strokeBorder(palette[isTyping ? .accentTeal : .cardBorder]))
        }
    }

    private func chip(_ file: AIAttachment) -> some View {
        HStack(spacing: 0) {
            Button { chat.show(file) } label: {
                Group {
                    if let image = chat.images[file.id] { Image(decorative: image, scale: 1).resizable().scaledToFit().frame(maxWidth: 114).frame(height: 46) } else {
                        Text(verbatim: file.name).font(.system(size: 12)).foregroundStyle(palette[.textPrimary]).lineLimit(1).truncationMode(.middle).frame(maxWidth: 143)
                    }
                }
                .padding(6).contentShape(Rectangle())
            }
            .buttonStyle(.plain).named(file.name)
            Button { chat.remove(file) } label: { Text(verbatim: "×").font(.system(size: 14)).foregroundStyle(palette[.textPrimary]).frame(width: 26).frame(maxHeight: .infinity).contentShape(Rectangle()) }
                .buttonStyle(.plain).named(T("첨부 삭제 ", "Remove ") + file.name)
        }
        .fixedSize().background(palette[.pillBg], in: RoundedRectangle(cornerRadius: 8)).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
    }

    private var modelMenu: some View {
        Menu {
            Menu(T("모델", "Model") + " · " + AIModel.title(chat.model)) {
                ForEach(chat.models) { choice in
                    Toggle(AIModel.title(choice.id), isOn: Binding(get: { chat.model == choice.id }, set: { _ in chat.model = choice.id }))
                }
                Button(T("모델 검색 및 직접 입력…", "Discover or enter ID…")) { chat.showOptions(true) }
            }
            Divider()
            Section(T("추론 강도", "Reasoning effort")) {
                ForEach(chat.efforts, id: \.self) { effort in
                    Toggle(effort.name, isOn: Binding(get: { chat.effort == effort }, set: { _ in chat.effort = effort }))
                }
            }
            Divider()
            Button(T("공급자 및 API 키…", "Provider and API key…")) { chat.showOptions(true) }
        } label: {
            HStack(spacing: 6) {
                Text(verbatim: AIModel.title(chat.model)).font(.system(size: 13, weight: .semibold)).lineLimit(1)
                // The default alone is no choice, and the name of the model needs the room.
                if chat.efforts != [.standard] { Text(verbatim: chat.effort.name).font(.system(size: 12)).foregroundStyle(palette[.textMuted]).fixedSize() }
                Image(systemName: "chevron.down").font(.system(size: 9))
            }
        }
        // In a panel of 316 the words of both buttons have to fit beside each other, also in English.
        .menuStyle(.button).buttonStyle(.sutty(.subtle, height: 32, inset: 4)).menuIndicator(.hidden).disabled(chat.isBusy)
        .help(chat.model.trimmed.isEmpty ? T("모델과 추론 강도 선택", "Choose model and effort") : "\(chat.model) · \(chat.effort.name)")
        .accessibilityLabel(T("모델과 추론 강도 선택", "Choose model and effort")).accessibilityIdentifier("chat.model")
    }

    // MARK: Settings

    private var options: some View {
        VStack(spacing: 8) {
            ScrollView {
                VStack(alignment: .leading, spacing: 20) {
                    VStack(alignment: .leading, spacing: 2) {
                        Title(T("AI 설정", "AI settings"))
                        Note(T("이 대화에서 사용할 AI를 고릅니다.", "Choose the AI for this chat."), size: 12)
                    }
                    VStack(alignment: .leading, spacing: 10) {
                        Title(T("1. 연결", "1. Connection"), size: 13.5)
                        labeled(T("공급자", "Provider")) {
                            Choice(selection: $chat.provider, options: AIProvider.available.map { ($0, $0.name) }, label: T("공급자", "Provider"))
                        }
                        Note(T("공급자를 바꾸면 이 대화의 기록과 키가 지워집니다. 다른 대화를 유지하려면 새 대화를 여세요.",
                               "Changing provider clears this chat and key. Open a new chat to keep this one."), size: 12)
                        if chat.provider == .vllm {
                            labeled(T("서버 주소", "Server address")) {
                                Field(VLLMServer.standard.address, text: $chat.serverText) { chat.applyServer() }
                                    .focused($editingServer).accessibilityIdentifier("chat.server")
                                    .onChange(of: editingServer) { if !$1 { chat.applyServer() } }
                            }
                            Note(T("직접 운영하는 vLLM 서버의 주소입니다. 서버를 바꾸면 이 대화의 기록과 키가 지워집니다. http 주소로 보내는 질문과 키는 암호화되지 않습니다.",
                                   "The address of your own vLLM server. Changing it clears this chat and key. Messages and keys sent to an http address are not encrypted."), size: 12)
                        }
                        if chat.provider.usesKey {
                            let label = chat.provider == .vllm
                                ? T("API 키 (서버가 요구할 때만) · 메모리에만 유지", "API key (only if your server requires one) · in memory only")
                                : T("API 키 · 메모리에만 유지", "API key · in memory only")
                            labeled(label) {
                                Field(T("API 키", "API key"), text: $chat.key, isSecret: true).accessibilityIdentifier("chat.key")
                            }
                        }
                        if chat.provider.isCloud {
                            Expander(T("API 키 보관과 책임 안내", "API key storage and liability"), isOpen: $isWarningOpen) {
                                Note(T("Sutty는 API 키를 디스크나 서버에 저장하지 않고 이 대화의 메모리에만 보관합니다. 인증 시 선택한 공급자에 키를 보냅니다. 키를 질문이나 첨부에 넣지 마세요. 노출되면 즉시 폐기하고 재발급하세요. 법이 허용하는 범위에서 Sutty는 사용자의 부적절한 API 사용 또는 키 노출로 인한 손해와 요금에 책임을 지지 않습니다.",
                                       "Sutty keeps the API key only in memory for this chat. It never saves the key to disk or a server. The key is sent to the selected provider for authentication. Keep keys out of messages and attachments. Revoke and replace exposed keys immediately. To the extent permitted by law, Sutty disclaims liability for losses and charges caused by user misuse of the API or exposure of the key."), size: 12)
                            }
                        }
                    }
                    Rectangle().fill(palette[.divider]).frame(height: 1)
                    VStack(alignment: .leading, spacing: 10) {
                        Title(T("2. 모델", "2. Model"), size: 13.5)
                        Button(chat.provider.isCloud ? T("API 키로 모델 목록 가져오기", "Fetch models with API key") : T("로컬 서버에서 모델 찾기", "Find models on local server")) { chat.findModels() }
                            .buttonStyle(.sutty(.standard, fills: true)).accessibilityIdentifier("chat.findModels")
                        StatusLine(status: chat.catalogStatus ?? chat.catalogHint, showsIcon: false)
                        labeled(T("모델 선택 또는 ID 입력", "Choose a model or type its ID")) {
                            HStack(spacing: 6) {
                                Field(T("모델 ID", "Model ID"), text: $chat.model).accessibilityIdentifier("chat.modelID")
                                IconMenu(symbol: "chevron.down", name: T("모델 선택", "Choose model"), size: 34) {
                                    ForEach(chat.models) { choice in Button(choice.id) { chat.model = choice.id } }
                                }
                                .disabled(chat.models.isEmpty)
                            }
                        }
                        labeled(T("추론 강도", "Reasoning effort")) {
                            Choice(selection: $chat.effort, options: chat.efforts.map { ($0, $0.name) }, label: T("추론 강도", "Reasoning effort"))
                        }
                        if !chat.provider.isCloud { Note(T("로컬은 서버가 알린 추론 옵션만 표시합니다.", "Local effort options come from your server."), size: 12) }
                    }
                }
                .disabled(chat.isBusy)
                .padding(EdgeInsets(top: 8, leading: 4, bottom: 8, trailing: 12)).frame(maxWidth: 560).frame(maxWidth: .infinity)
            }
            if chat.isBusy {
                Button(T("취소", "Cancel")) { chat.cancel() }.buttonStyle(.sutty(.standard, fills: true)).frame(maxWidth: 560)
            } else {
                Button(T("완료", "Done")) { chat.toggleOptions() }.buttonStyle(.sutty(.accent, fills: true)).frame(maxWidth: 560).accessibilityIdentifier("chat.done")
            }
        }
        .padding(EdgeInsets(top: 6, leading: 10, bottom: 10, trailing: 10))
    }

    private func labeled(_ label: String, @ViewBuilder _ content: () -> some View) -> some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(verbatim: label).font(.system(size: 12.5)).foregroundStyle(palette[.textPrimary])
            content()
        }
    }

    // MARK: Preview

    private func preview(_ file: AIAttachment) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(verbatim: file.name).font(.system(size: 13, weight: .semibold)).foregroundStyle(palette[.textPrimary]).lineLimit(2).truncationMode(.middle)
            if let image = chat.images[file.id] { ZoomableImage(image: image, name: file.name) } else {
                ScrollView {
                    Text(verbatim: file.text ?? T("PDF 전체 전송 · \(file.data.count.formatted())바이트. 원본을 확인하세요.", "Entire PDF · \(file.data.count.formatted()) bytes. Check the original file."))
                        .font(.system(size: 12.5)).foregroundStyle(palette[.textPrimary]).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            HStack {
                Spacer()
                Button(T("돌아가기", "Back")) { chat.preview = nil; chat.focus() }.buttonStyle(.sutty).keyboardShortcut(.cancelAction)
            }
        }
        .padding(EdgeInsets(top: 6, leading: 10, bottom: 10, trailing: 10)).frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }
}

private struct StatusLine: View {
    let status: Chat.Status
    let showsIcon: Bool
    @Environment(\.palette) private var palette

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            if showsIcon, status.isError { Image(systemName: "exclamationmark.circle").font(.system(size: 13)).foregroundStyle(palette[.statusRed]).accessibilityHidden(true) }
            Note(status.text, status.isError ? .statusRed : .textMuted, size: 12)
        }
    }
}

/// Follows the state of the terminal, as only an open one can be captured.
private struct CaptureButton: View {
    let chat: Chat
    let session: TerminalSession?

    var body: some View {
        if let session { Watching(chat: chat, session: session) } else { button(false) }
    }

    private struct Watching: View {
        @ObservedObject var chat: Chat
        @ObservedObject var session: TerminalSession
        var body: some View { CaptureButton.button(chat, isEnabled: session.state == .open && !chat.isBusy) }
    }

    private func button(_ isEnabled: Bool) -> some View { Self.button(chat, isEnabled: isEnabled) }

    fileprivate static func button(_ chat: Chat, isEnabled: Bool) -> some View {
        Button { chat.attachScreen() } label: {
            HStack(spacing: 6) {
                Image(systemName: "camera").font(.system(size: 13))
                Text(verbatim: T("캡처", "Capture")).font(.system(size: 13))
            }
        }
        .buttonStyle(.sutty(.subtle, height: 32, inset: 4)).disabled(!isEnabled).help(T("현재 터미널 화면 첨부", "Attach current terminal screenshot")).accessibilityIdentifier("chat.capture")
    }
}

/// The round button at the end of the composer: send, or stop while the reply is awaited.
private struct RoundButton: ButtonStyle {
    var isAccent = true
    @Environment(\.palette) private var palette
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .foregroundStyle(palette[isAccent ? .accentForeground : .textPrimary])
            .frame(width: 32, height: 32)
            .background(isAccent ? AnyShapeStyle(palette.accentGradient) : AnyShapeStyle(palette[configuration.isPressed ? .pillBg : .cardBg]), in: Circle())
            .overlay(Circle().strokeBorder(isAccent ? Color.clear : palette[.inputBorder]))
            .contentShape(Circle())
            .opacity(isEnabled ? 1 : 0.45)
    }
}

/// Copies and shows for a moment that it did.
private struct CopyButton: View {
    let name: String
    var size: CGFloat = 30
    let copy: () -> Void
    @State private var isCopied = false

    var body: some View {
        IconButton(isCopied ? "checkmark" : "doc.on.doc", name, size: size, fontSize: 12, isPlain: true, role: .textMuted) {
            guard !isCopied else { return }
            copy()
            isCopied = true
            Task { try? await Task.sleep(for: .seconds(1.5)); isCopied = false }
        }
    }
}

/// A reply with its headings, lists, tables and code. What is copied is always the text of the model, never what is drawn here.
private struct ReplyView: View {
    let chat: Chat
    let reply: AIReply
    let parts: [AIReplySegment.Part]
    let details: String
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if let limit = reply.limit {
                Text(verbatim: limit == .length
                    ? T("응답이 길이 제한으로 중단되었습니다. 아래는 부분 응답입니다.", "The response was truncated due to the length limit. Partial answer follows.")
                    : T("콘텐츠 필터로 인해 응답이 제한되었습니다. 아래는 부분 응답입니다.", "The response was restricted by the content filter. Partial answer follows."))
                    .font(.system(size: 13)).foregroundStyle(palette[.statusAmber]).fixedSize(horizontal: false, vertical: true)
            }
            ForEach(parts) { part in
                if part.segment.isCode { ReplyCode(chat: chat, segment: part.segment) } else { ReplyProse(blocks: part.blocks) }
            }
            HStack(spacing: 4) {
                CopyButton(name: T("답변 복사", "Copy response")) { chat.copy(reply) }.padding(.leading, -8).accessibilityIdentifier("chat.copyReply")
                Text(verbatim: details).font(.system(size: 12)).foregroundStyle(palette[.textMuted]).lineLimit(1).help(details)
            }
        }
    }
}

/// A fenced block: the name of its language, a button that copies only this code, and the code as it came.
private struct ReplyCode: View {
    let chat: Chat
    let segment: AIReplySegment
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 8) {
                Text(verbatim: segment.language.isEmpty ? T("코드", "Code") : segment.language).font(.system(size: 11)).foregroundStyle(palette[.textMuted]).lineLimit(1)
                Spacer(minLength: 0)
                CopyButton(name: T("코드 복사", "Copy code"), size: 28) { chat.copy(code: segment.text) }.accessibilityIdentifier("chat.copyCode")
            }
            .padding(EdgeInsets(top: 2, leading: 12, bottom: 2, trailing: 4))
            Rectangle().fill(palette[.cardBorder]).frame(height: 1)
            Text(verbatim: segment.text).font(.system(size: 13, design: .monospaced)).lineSpacing(3).foregroundStyle(palette[.textPrimary])
                .textSelection(.enabled).fixedSize(horizontal: false, vertical: true)
                .padding(EdgeInsets(top: 8, leading: 12, bottom: 10, trailing: 12)).frame(maxWidth: .infinity, alignment: .leading)
        }
        .background(palette[.inputBg], in: RoundedRectangle(cornerRadius: 8)).overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
    }
}

/// The prose between two pieces of code, block by block.
private struct ReplyProse: View {
    let blocks: [AIReplyBlock]
    @Environment(\.palette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(Array(blocks.enumerated()), id: \.offset) { index, block in
                view(block).padding(.top, index == 0 ? 0 : block.kind == .heading ? 16 : block.kind == .listItem ? 5 : 10)
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    @ViewBuilder
    private func view(_ block: AIReplyBlock) -> some View {
        switch block.kind {
        case .paragraph:
            prose(block.inlines, size: 13.5)
        case .heading:
            prose(block.inlines, size: block.level == 1 ? 18 : block.level == 2 ? 16 : 15, weight: .semibold).accessibilityAddTraits(.isHeader)
        case .listItem:
            // The marker hangs to the left of the wrapped lines.
            HStack(alignment: .firstTextBaseline, spacing: 6) {
                Text(verbatim: block.marker).font(.system(size: 13.5)).monospacedDigit().foregroundStyle(palette[.textPrimary]).fixedSize()
                prose(block.inlines, size: 13.5)
            }
            .padding(.leading, CGFloat(18 * min(block.level, 4)))
        case .quote:
            prose(block.inlines, size: 13.5).padding(.leading, 12)
                .overlay(alignment: .leading) { Rectangle().fill(palette[.accentTeal]).frame(width: 2) }
        case .rule:
            Rectangle().fill(palette[.cardBorder]).frame(height: 1).padding(.vertical, 4)
        case .table:
            ReplyTable(rows: block.rows)
        }
    }

    private func prose(_ inlines: [AIReplyInline], size: CGFloat, weight: Font.Weight = .regular) -> some View {
        ReplyText.of(inlines, size: size, weight: weight, palette: palette).lineSpacing(4).textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true).frame(maxWidth: .infinity, alignment: .leading)
    }
}

private enum ReplyText {
    /// Bold as bold and code in its own font and color. The line breaks of the model stay.
    static func of(_ inlines: [AIReplyInline], size: CGFloat, weight: Font.Weight, palette: Palette) -> Text {
        var text = AttributedString()
        for inline in inlines {
            var run = AttributedString(inline.text)
            let runWeight: Font.Weight = inline.isBold ? .semibold : weight
            run.swiftUI.font = inline.isCode ? Font.system(size: size - 0.5, weight: runWeight, design: .monospaced) : Font.system(size: size, weight: runWeight)
            run.swiftUI.foregroundColor = palette[inline.isCode ? .accentTeal : .textPrimary]
            text.append(run)
        }
        return Text(text)
    }
}

/// Wider text gets more room, but no column takes everything in a narrow panel.
private struct ReplyTable: View {
    let rows: [[[AIReplyInline]]]
    @Environment(\.palette) private var palette

    /// The space around the text counts too, or a short column would get less than its word needs.
    private var weights: [CGFloat] {
        let columns = rows.first?.count ?? 0
        return (0..<columns).map { (column: Int) -> CGFloat in
            let longest = rows.map { AIReplyMarkdown.longestLine($0[column]) }.max() ?? 0
            return CGFloat(min(max(longest, 4), 24) * 8 + 21)
        }
    }

    var body: some View {
        ReplyTableLayout(weights: weights) {
            ForEach(Array(rows.enumerated()), id: \.offset) { row, cells in
                ForEach(Array(cells.enumerated()), id: \.offset) { column, cell in
                    self.cell(cell, row: row, column: column)
                }
            }
        }
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(palette[.cardBorder]))
    }

    private func cell(_ inlines: [AIReplyInline], row: Int, column: Int) -> some View {
        ReplyText.of(inlines, size: 13, weight: row == 0 ? .semibold : .regular, palette: palette).lineSpacing(3).textSelection(.enabled)
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 10).padding(.vertical, 6)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .overlay(alignment: .top) { if row > 0 { Rectangle().fill(palette[.cardBorder]).frame(height: 1) } }
            .overlay(alignment: .leading) { if column > 0 { Rectangle().fill(palette[.cardBorder]).frame(width: 1) } }
    }
}

/// Columns share the width by their weights, and a row is as high as its highest cell.
private struct ReplyTableLayout: Layout {
    let weights: [CGFloat]

    private func widths(_ width: CGFloat) -> [CGFloat] {
        let total = max(weights.reduce(0, +), 1)
        return weights.map { width * $0 / total }
    }

    private func heights(_ widths: [CGFloat], _ subviews: Subviews) -> [CGFloat] {
        guard !widths.isEmpty else { return [] }
        return stride(from: 0, to: subviews.count, by: widths.count).map { (first: Int) -> CGFloat in
            var height = CGFloat.zero
            for index in first..<min(first + widths.count, subviews.count) {
                height = max(height, subviews[index].sizeThatFits(ProposedViewSize(width: widths[index - first], height: nil)).height)
            }
            return height
        }
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        // Without a width, as when the size is only asked for, the table is as wide as a narrow panel.
        let width = proposal.width.flatMap { $0.isFinite ? $0 : nil } ?? 300
        return CGSize(width: width, height: heights(widths(width), subviews).reduce(0, +))
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let columns = widths(bounds.width)
        var y = bounds.minY
        for (row, height) in heights(columns, subviews).enumerated() {
            var x = bounds.minX
            for column in columns.indices where row * columns.count + column < subviews.count {
                subviews[row * columns.count + column].place(at: CGPoint(x: x, y: y), proposal: ProposedViewSize(width: columns[column], height: height))
                x += columns[column]
            }
            y += height
        }
    }
}

private struct TypingDots: View {
    @Environment(\.palette) private var palette
    @Environment(\.accessibilityReduceMotion) private var isStill

    var body: some View {
        HStack(spacing: 5) {
            TimelineView(.animation(minimumInterval: 0.05, paused: isStill)) { time in
                let phase = time.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 1.2)
                HStack(spacing: 5) {
                    ForEach(0..<3, id: \.self) { index in
                        // Each dot brightens and fades within 0.64 s, one after the other.
                        let place = (phase - Double(index) * 0.16) / 0.32
                        let glow = place > 0 && place < 2 ? 1 - abs(place - 1) : 0
                        Circle().fill(palette[.accentTeal]).frame(width: 6, height: 6).opacity(0.35 + 0.65 * glow)
                    }
                }
            }
            Text(verbatim: T("답변 작성 중", "Writing a reply")).font(.system(size: 12)).foregroundStyle(palette[.textMuted]).padding(.leading, 5)
        }
        .frame(height: 20).accessibilityElement().accessibilityLabel(T("AI가 답변을 작성하고 있습니다.", "AI is typing."))
    }
}

/// A picture that a pinch enlarges, up to eight times.
private struct ZoomableImage: NSViewRepresentable {
    let image: CGImage
    let name: String

    final class Scroll: NSScrollView {
        let picture = NSImageView()
        var fitted = CGFloat.zero

        override func layout() {
            super.layout()
            let width = contentSize.width
            guard width > 0, width != fitted, let size = picture.image?.size, size.width > 0 else { return }
            fitted = width
            let scale = min(1, width / size.width)
            picture.setFrameSize(NSSize(width: size.width * scale, height: size.height * scale))
        }
    }

    func makeNSView(context: Context) -> Scroll {
        let scroll = Scroll()
        scroll.drawsBackground = false
        scroll.allowsMagnification = true
        (scroll.minMagnification, scroll.maxMagnification) = (1, 8)
        (scroll.hasVerticalScroller, scroll.hasHorizontalScroller, scroll.autohidesScrollers) = (true, true, true)
        scroll.picture.imageScaling = .scaleProportionallyUpOrDown
        scroll.picture.image = NSImage(cgImage: image, size: NSSize(width: image.width, height: image.height))
        scroll.picture.setAccessibilityLabel(name)
        scroll.documentView = scroll.picture
        return scroll
    }

    func updateNSView(_ scroll: Scroll, context: Context) {}
}
