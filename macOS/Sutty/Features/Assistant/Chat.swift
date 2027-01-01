import AppKit
import ImageIO
import SwiftUI
import UniformTypeIdentifiers

/// The open conversations. They live in memory only and end with the app.
@MainActor
final class Chats: ObservableObject {
    @Published private(set) var chats: [Chat] = []
    @Published var selected: Chat.ID?
    private let client: AIClient
    private let capture: () throws -> Data
    private var count = 0

    init(client: AIClient = AIClient(), capture: @escaping () throws -> Data) {
        (self.client, self.capture) = (client, capture)
        open()
    }

    var current: Chat? { chats.first { $0.id == selected } }

    /// The new conversation keeps the model of the current one, but not its key.
    func open() {
        count += 1
        let chat = Chat(number: count, client: client, previous: current, capture: capture)
        chats.append(chat)
        selected = chat.id
    }

    func delete(_ chat: Chat) {
        guard let index = chats.firstIndex(where: { $0.id == chat.id }) else { return }
        chat.close()
        chats.remove(at: index)
        if chats.isEmpty { open() } else if selected == chat.id { selected = chats[min(index, chats.count - 1)].id }
    }

    func close() { chats.forEach { $0.close() } }
}

@MainActor
final class Chat: ObservableObject, Identifiable {
    /// A question, and its answer once there is one.
    struct Exchange: Identifiable {
        let id = UUID()
        let prompt: String
        var files: [SentFile] = []
        var reply: AIReply?
        /// The reply read for display, once. The view is drawn again with every key in the question.
        var parts: [AIReplySegment.Part] = []
        var details = ""
    }

    /// Only the name: the conversation does not keep the file itself in memory.
    struct SentFile: Identifiable {
        let id = UUID()
        let name: String
        let isImage: Bool
    }

    struct Status {
        var message = Bilingual("")
        var isError = false
        @MainActor var text: String { message.text }
    }

    static let maximumExchanges = 60

    let id = UUID()
    let number: Int
    @Published var provider: AIProvider { didSet { if provider != oldValue { changeProvider() } } }
    @Published var key = ""
    @Published var serverText = ""
    @Published private(set) var server = VLLMServer.standard
    private let settings: SettingsStore
    @Published var model = "" { didSet { if model != oldValue { updateEfforts() } } }
    @Published private(set) var models: [AIModel] = []
    @Published private(set) var efforts: [AIEffort] = [.standard]
    @Published var effort = AIEffort.standard

    @Published var question = ""
    @Published private(set) var files: [AIAttachment] = []
    @Published private(set) var images: [AIAttachment.ID: CGImage] = [:]
    @Published private(set) var exchanges: [Exchange] = []
    @Published private(set) var status = Status()
    /// What came of the last look for models. Until then the hint is shown.
    @Published private(set) var catalogStatus: Status?
    @Published private(set) var isBusy = false
    /// The question that has no answer yet.
    @Published private(set) var pending: Exchange?
    @Published private(set) var focusRequest = 0
    @Published var isShowingOptions = false
    @Published var preview: AIAttachment?
    private(set) var history: [AITurn] = []

    private let client: AIClient
    private let capture: () throws -> Data
    private var task: Task<Void, Never>?
    private var isClosed = false

    init(number: Int, client: AIClient, previous: Chat? = nil, settings: SettingsStore? = nil, capture: @escaping () throws -> Data) {
        (self.number, self.client, self.capture) = (number, client, capture)
        let settings = settings ?? SettingsStore.shared
        self.settings = settings
        provider = previous?.provider ?? .ollama
        server = previous?.server ?? VLLMServer(settings.current.vllmServer) ?? .standard
        changeProvider()
        if let previous {
            setModels(previous.models, preferred: previous.model)
            model = previous.model
            if efforts.contains(previous.effort) { effort = previous.effort }
        }
    }

    func focus() { if !isClosed, !isShowingOptions, preview == nil { focusRequest += 1 } }

    func close() {
        isClosed = true
        task?.cancel()
        preview = nil
        key = ""
        clear()
    }

    private func clear() {
        history = []
        exchanges = []
        pending = nil
        question = ""
        status = Status()
        clearFiles()
    }

    private func clearFiles() { (files, images) = ([], [:]) }

    // MARK: Provider and model

    private func changeProvider() {
        let draft = question
        clear()
        question = draft
        key = ""
        catalogStatus = nil
        serverText = server.address
        let last = settings.current.vllmModel
        let defaults = provider == .vllm && !last.isEmpty && settings.current.vllmServer == server.address ? [last] : provider.presets
        setModels(defaults.map { AIModel(id: $0, efforts: AIModel.efforts(provider, $0)) }, preferred: "")
    }

    /// Made when it is shown, so that it follows the language.
    var catalogHint: Status {
        Status(message: provider.isCloud
            ? Bilingual("목록 조회에는 인증 키만 사용합니다. 질문과 첨부는 보내지 않습니다.", "Discovery uses your key only. No messages or files are sent.")
            : Bilingual("서버를 시작한 후 목록을 가져오거나 설치한 모델 ID를 입력하세요.", "Start your server and fetch models or enter an installed model ID."))
    }

    private func setModels(_ list: [AIModel], preferred: String) {
        models = list
        model = (list.first { $0.id == preferred } ?? list.first)?.id ?? ""
        updateEfforts()
    }

    private func updateEfforts() {
        let id = model.trimmed
        efforts = models.first { $0.id == id }?.efforts ?? AIModel.efforts(provider, id)
        effort = .standard
    }

    /// Changing the destination discards everything scoped to the old server except the draft and model ID.
    @discardableResult
    func applyServer() -> Bool {
        guard provider == .vllm else { return true }
        guard !isBusy, !isClosed else { return false }
        guard let next = VLLMServer(serverText) else {
            catalogStatus = Status(message: Bilingual("서버 주소를 확인하세요. 예: http://127.0.0.1:8000", "Check the server address, for example http://127.0.0.1:8000"), isError: true)
            return false
        }
        guard !AIProvider.isLocalOnly || next.isLoopback else {
            catalogStatus = Status(message: Bilingual("이 Mac의 서버만 사용할 수 있습니다(SUTTY_AI_LOCAL_ONLY).",
                                           "Only servers on this Mac can be used (SUTTY_AI_LOCAL_ONLY)."), isError: true)
            return false
        }
        if next != server {
            let chosen = model
            server = next
            changeProvider()
            model = chosen
        }
        serverText = next.address
        return true
    }

    private func rememberServer() {
        guard provider == .vllm else { return }
        let chosen = model.trimmed
        guard key.trimmed.isEmpty || (!chosen.contains(key.trimmed) && !server.address.contains(key.trimmed)) else { return }
        settings.change {
            $0.vllmServer = server.address
            $0.vllmModel = chosen
        }
    }

    func findModels() {
        guard !isClosed, !isBusy, applyServer() else { return }
        guard !provider.isCloud || !key.trimmed.isEmpty else {
            catalogStatus = Status(message: Bilingual("API 키를 입력하세요.", "Enter an API key."), isError: true)
            return
        }
        run { [self] in
            catalogStatus = Status(message: Bilingual("모델을 찾고 있습니다…", "Finding models…"))
            do {
                let isConfirmed = try await confirmCloud(T("모델 목록만 조회합니다. 질문, 대화와 첨부는 보내지 않습니다.",
                                                           "Model discovery only. No questions, history or files are sent."))
                let found = try await client.models(provider, key: key.trimmed, isConfirmed: isConfirmed, server: server)
                try Task.checkCancellation()
                guard !found.isEmpty else { throw AIFailure.invalidResponse }
                setModels(found, preferred: model)
                catalogStatus = Status(message: Bilingual("모델 \(found.count)개를 가져왔습니다.", "Found \(found.count) models."))
            } catch is CancellationError {
                catalogStatus = Status(message: Bilingual("조회가 중단됐습니다.", "Lookup stopped."))
            } catch {
                catalogStatus = Status(message: error as? AIFailure == .unauthorized
                    ? Bilingual("API 키와 권한을 확인하세요.", "Check key and permissions.")
                    : Bilingual("목록을 가져오지 못했습니다. 서버를 확인하거나 ID를 입력하세요.", "Check your server or type a model ID."), isError: true)
            }
        }
    }

    /// True if the user agreed. Local providers need no question.
    private func confirmCloud(_ scope: String) async throws -> Bool {
        let asked = provider
        guard asked.isCloud else { return false }
        let answer = await DialogCenter.shared.ask(
            T("클라우드 전송 확인", "Confirm cloud request"),
            "\(asked.name)\n\(scope)\n\n" + T("인증에 이 대화의 API 키를 사용합니다. 요금이 발생할 수 있습니다. 민감한 정보를 확인하세요.",
                                             "Uses this chat’s API key for authentication. Charges may apply. Check for sensitive data."),
            primary: T("이번만 전송", "Send once"))
        guard answer == .primary, !isClosed, provider == asked else { throw CancellationError() }
        try Task.checkCancellation()
        return true
    }

    func toggleOptions() {
        guard !isClosed, !isBusy, preview == nil else { return }
        showOptions(!isShowingOptions)
    }

    func showOptions(_ isOpen: Bool) {
        if !isOpen && isShowingOptions {
            guard applyServer() else { return }
            rememberServer()
        }
        isShowingOptions = isOpen
        if !isOpen { focus() }
    }

    // MARK: Attachments

    func attachFiles() {
        guard !isClosed, !isBusy else { return }
        showOptions(false)
        run { [self] in
            await add(isCapture: false) {
                let panel = NSOpenPanel()
                panel.allowsMultipleSelection = true
                panel.canChooseDirectories = false
                panel.message = T("AI에 첨부할 파일을 선택하세요.", "Choose files to attach for the AI.")
                guard await panel.begin() == .OK else { return nil }
                guard files.count + panel.urls.count <= AIAttachment.maximumFiles else { throw AIAttachment.Unusable() }
                let urls = panel.urls
                return try await Task.detached { try urls.map { try Self.read($0) } }.value
            }
        }
    }

    func attachScreen() {
        guard !isClosed, !isBusy else { return }
        showOptions(false)
        run { [self] in await add(isCapture: true) { [try AIAttachment(name: "terminal.png", data: capture())] } }
    }

    private nonisolated static func read(_ url: URL) throws -> AIAttachment {
        let values = try url.resourceValues(forKeys: [.isRegularFileKey, .fileSizeKey])
        guard values.isRegularFile == true, let size = values.fileSize, (1...AIAttachment.maximumBytes).contains(size) else { throw AIAttachment.Unusable() }
        return try AIAttachment(name: url.lastPathComponent, data: Data(contentsOf: url))
    }

    /// The picture, at most 2048 points long, so that a small file cannot fill the memory.
    private nonisolated static func image(_ data: Data) throws -> CGImage {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
              let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = properties[kCGImagePropertyPixelWidth] as? Int, let height = properties[kCGImagePropertyPixelHeight] as? Int,
              width > 0, height > 0, width.multipliedReportingOverflow(by: height).overflow == false, width * height <= 48_000_000,
              let image = CGImageSourceCreateThumbnailAtIndex(source, 0, [
                  kCGImageSourceCreateThumbnailFromImageAlways: true, kCGImageSourceCreateThumbnailWithTransform: true,
                  kCGImageSourceThumbnailMaxPixelSize: min(2048, max(width, height)),
              ] as CFDictionary) else { throw AIAttachment.Unusable() }
        return image
    }

    private func add(isCapture: Bool, _ load: () async throws -> [AIAttachment]?) async {
        status = Status()
        do {
            guard files.count < AIAttachment.maximumFiles else { throw AIAttachment.Unusable() }
            guard let batch = try await load() else { return }
            try AIAttachment.check(files + batch, for: provider)
            let pictures = batch.filter(\.isImage)
            let decoded = try await Task.detached { try pictures.map { ($0.id, try Self.image($0.data)) } }.value
            try Task.checkCancellation()
            guard !isClosed else { return }
            for (id, image) in decoded { images[id] = image }
            files += batch
            status = Status(message: Bilingual("첨부를 눌러 민감한 정보를 확인하세요.", "Check attachments for secrets before sending."))
        } catch is CancellationError {
            status = Status(message: Bilingual("첨부가 중단됐습니다.", "Attachment cancelled."))
        } catch {
            status = Status(message: !isCapture
                ? Bilingual("UTF-8 텍스트 64 KiB, PNG·JPEG·WebP 또는 클라우드 PDF만 지원합니다. 최대 6개, 각 3 MiB, 총 5 MiB입니다.",
                    "Use UTF-8 text up to 64 KiB, PNG, JPEG, WebP or cloud PDF. Limit 6 files, 3 MiB each, 5 MiB total.")
                : error is AIAttachment.Unusable
                ? Bilingual("캡처가 너무 큽니다. 터미널 크기나 첨부 개수를 줄이세요.", "Reduce the terminal size or number of files.")
                : Bilingual("SSH 또는 로컬 터미널 탭을 열고 다시 시도하세요.", "Open an SSH or local terminal and retry."), isError: true)
        }
    }

    func remove(_ file: AIAttachment) {
        guard !isBusy else { return }
        files.removeAll { $0.id == file.id }
        images[file.id] = nil
        if files.isEmpty { status = Status() }
    }

    func show(_ file: AIAttachment) { if !isBusy, !isClosed { preview = file } }

    // MARK: Asking

    /// Whether there is a question or a file to send.
    var canSend: Bool { !question.trimmed.isEmpty || !files.isEmpty }

    func send() {
        guard !isBusy, !isClosed, preview == nil, !isShowingOptions, canSend else { return }
        guard applyServer() else { showOptions(true); return }
        let id = model.trimmed
        guard !id.isEmpty, !provider.isCloud || !key.trimmed.isEmpty else {
            showOptions(true)
            catalogStatus = Status(message: Bilingual("모델 ID와 API 키를 확인하세요.", "Check model ID and API key."), isError: true)
            status = Status(message: AIFailure.invalidInput.reason, isError: true)
            return
        }
        guard question.utf16.count <= AIClient.maximumPrompt else { return status = Status(message: AIFailure.size.reason, isError: true) }
        let draft = question
        let asked = !draft.trimmed.isEmpty ? draft : files.allSatisfy { $0.name == "terminal.png" }
            ? T("이 터미널 화면의 오류 원인과 안전한 해결 방법을 설명해 주세요.", "Explain the error in this terminal screenshot and suggest safe steps to resolve it.")
            : T("첨부 파일을 분석하고 주요 문제와 해결 방법을 알려 주세요.", "Analyze the attachments and explain any issues and solutions.")
        var exchange = Exchange(prompt: asked, files: files.map { SentFile(name: $0.name, isImage: $0.isImage) })
        question = ""
        status = Status()
        pending = exchange
        run { [self] in
            do {
                // Pressing send is the consent: the address of a cloud provider stands above the conversation.
                let reply = try await client.ask(provider, model: id, question: asked, key: key.trimmed, isConfirmed: provider.isCloud,
                                                 effort: effort, history: history, files: files, server: server)
                try Task.checkCancellation()
                guard !isClosed else { return }
                rememberServer()
                exchange.reply = reply
                exchange.parts = AIReplySegment.parts(reply.text)
                exchange.details = AIModel.title(id)
                if let input = reply.inputTokens, let output = reply.outputTokens {
                    exchange.details += T(" · 입력 \(input.formatted()) · 출력 \(output.formatted()) 토큰", " · \(input.formatted()) in · \(output.formatted()) out tokens")
                }
                pending = nil
                exchanges.append(exchange)
                if exchanges.count > Self.maximumExchanges { exchanges.removeFirst() }
                // An answer that was cut off would mislead the next one.
                if reply.limit == nil { history.append(AITurn(question: asked, answer: reply.text)) }
                while history.count > AIClient.maximumTurns || history.reduce(0, { $0 + $1.length }) > AIClient.maximumHistory { history.removeFirst() }
                clearFiles()
                status = Status(message: Bilingual("다음 요청에 최근 대화 \(history.count)개 포함 · 첨부 제외", "Next request includes \(history.count) recent turns · text only"))
                return
            } catch is CancellationError {
                status = Status(message: Bilingual("취소했습니다.", "Cancelled."))
            } catch let failure as AIFailure {
                status = Status(message: failure.reason, isError: true)
            } catch {
                status = Status(message: Bilingual("요청을 완료하지 못했습니다.", "Could not complete the request."), isError: true)
            }
            guard !isClosed else { return }
            pending = nil
            question = draft
        }
    }

    func cancel() { task?.cancel() }

    private func run(_ work: @escaping () async -> Void) {
        isBusy = true
        task = Task {
            await work()
            task = nil
            isBusy = false
            focus()
        }
    }

    /// Waits for what is running. For tests.
    func finish() async { await task?.value }

    /// The reply as the model wrote it, not as it is drawn.
    func copy(_ reply: AIReply) { Clipboard.copyPrivately(reply.text) }

    /// One code block of a reply, without its fence.
    func copy(code: String) { Clipboard.copyPrivately(code) }
}
