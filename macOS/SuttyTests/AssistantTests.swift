import Foundation
import Testing
@testable import Sutty

struct AIClientTests {
    private let key = "synthetic-key-123"
    private func body(_ request: URLRequest) throws -> [String: Any] { try #require(try JSONSerialization.jsonObject(with: request.httpBody ?? Data()) as? [String: Any]) }

    @Test func localProvidersStayOnThisMac() throws {
        for (provider, port) in [(AIProvider.ollama, 11434), (.lmStudio, 1234)] {
            let request = try AIClient.request(provider, model: "local", question: "why?", key: "", isConfirmed: false, history: [AITurn(question: "a", answer: "b")])
            #expect(request.url?.host == "127.0.0.1" && request.url?.port == port)
            #expect(request.value(forHTTPHeaderField: "Authorization") == nil)
            #expect((try body(request)["messages"] as? [Any])?.count == 3)
        }
    }

    @Test func selfHostedAddressesAndLocalOnly() throws {
        for (typed, expected) in [
            (" localhost:8000/ ", "http://localhost:8000"), ("http://[::1]:8000/v1", "http://[::1]:8000"),
            ("https://gpu.example.test/team/v1//", "https://gpu.example.test/team"), ("https://gpu.example.test/v1beta", "https://gpu.example.test/v1beta")
        ] { #expect(VLLMServer(typed)?.address == expected) }
        for bad in ["", "http://", "ftp://gpu", "file:///tmp", "http://name:pass@gpu", "gpu/?key=1", "gpu/#v1", "gpu:70000"] {
            #expect(VLLMServer(bad) == nil)
        }
        for host in ["localhost", "127.0.0.1", "[::1]"] {
            let server = try #require(VLLMServer(host))
            #expect(try server.endpoint("models", localOnly: true) == "http://\(host)/v1/models")
        }
        for host in ["localhost.example.test", "127.0.0.1.example.test", "192.0.2.1"] {
            let server = try #require(VLLMServer(host))
            for path in ["models", "chat/completions"] {
                #expect(throws: AIFailure.consent) { try server.endpoint(path, localOnly: true) }
            }
        }
    }

    @Test func selfHostedRequestsKeepTheKeyOutOfMessagesAndResults() async throws {
        let plain = try AIClient.request(.vllm, model: "m", question: "q", key: "", isConfirmed: false)
        #expect(plain.url?.absoluteString == "http://127.0.0.1:8000/v1/chat/completions")
        #expect(plain.value(forHTTPHeaderField: "Authorization") == nil)
        #expect(throws: AIFailure.invalidInput) { try AIClient.request(.vllm, model: "m", question: key, key: key, isConfirmed: false) }
        let server = try #require(VLLMServer("localhost:8800/team/v1/"))
        let client = AIClient { [key] request, _, _ in
            #expect(request.value(forHTTPHeaderField: "Authorization") == "Bearer " + key)
            if request.httpMethod == "GET" {
                #expect(request.httpBody == nil && request.url?.absoluteString == "http://localhost:8800/team/v1/models")
                return Data(#"{"data":[{"id":"group/model"},{"id":"\#(key)"}]}"#.utf8)
            }
            #expect(request.url?.absoluteString == "http://localhost:8800/team/v1/chat/completions")
            let text = String(decoding: request.httpBody ?? Data(), as: UTF8.self)
            #expect(!text.contains(key) && !text.contains("reasoning_effort"))
            return Data(#"{"choices":[{"message":{"content":"echo \#(key)"}}]}"#.utf8)
        }
        let models = try await client.models(.vllm, key: key, isConfirmed: false, server: server)
        #expect(models == [AIModel(id: "group/model", efforts: [.standard])])
        let reply = try await client.ask(.vllm, model: "group/model", question: "q", key: key, isConfirmed: false, server: server)
        #expect(reply.text == "echo [redacted]")
    }

    /// macOS itself can block http to a domain. This one does not exist, so any other outcome shows that the request may leave.
    @Test func httpToADomainIsNotBlocked() async throws {
        let session = WebClient.session(timeout: 5)
        defer { session.invalidateAndCancel() }
        do { _ = try await session.data(from: #require(URL(string: "http://vllm.sutty.invalid:8000/v1/models"))) } catch let error as URLError {
            #expect(error.code != .appTransportSecurityRequiresSecureConnection)
        }
    }

    /// Even a 307 that asks to resend the entire request must not reach the second listener.
    @Test func selfHostedRedirectsStayAtTheOriginalServer() async throws {
        let other = try PlainServer(greeting: "HTTP/1.1 401 Unauthorized\r\nContent-Length: 0\r\n\r\n")
        let location = "http://127.0.0.1:\(other.port)/unexpected"
        let first = try PlainServer(greeting: "HTTP/1.1 307 Temporary Redirect\r\nLocation: \(location)\r\nContent-Length: 0\r\nConnection: close\r\n\r\n")
        defer { first.hangUp(); other.hangUp() }
        let server = try #require(VLLMServer("127.0.0.1:\(first.port)"))
        let client = AIClient()
        await #expect(throws: AIFailure.server) { try await client.models(.vllm, key: key, isConfirmed: false, server: server) }
        await #expect(throws: AIFailure.server) {
            try await client.ask(.vllm, model: "m", question: "q", key: key, isConfirmed: false, server: server)
        }
        #expect(first.count >= 2 && other.count == 0)
    }

    @Test func cloudProvidersNeedConsentAndKeepTheKeyInTheHeader() throws {
        for (provider, header, model) in [(AIProvider.claude, "x-api-key", "claude-x"), (.gemini, "x-goog-api-key", "gemini-x"), (.openAI, "Authorization", "gpt-x")] {
            #expect(throws: AIFailure.consent) { try AIClient.request(provider, model: model, question: "q", key: key, isConfirmed: false) }
            #expect(throws: AIFailure.invalidInput) { try AIClient.request(provider, model: model, question: "my key is \(key)", key: key, isConfirmed: true) }
            #expect(throws: AIFailure.invalidInput) { try AIClient.request(provider, model: model, question: "q", key: "", isConfirmed: true) }
            let request = try AIClient.request(provider, model: model, question: "q", key: key, isConfirmed: true)
            #expect(request.url?.scheme == "https" && request.value(forHTTPHeaderField: header)?.contains(key) == true)
            #expect(!request.url!.absoluteString.contains(key) && !String(decoding: request.httpBody!, as: UTF8.self).contains(key))
        }
        #expect(throws: AIFailure.invalidInput) { try AIClient.request(.gemini, model: "../x?y", question: "q", key: key, isConfirmed: true) }
        #expect(throws: AIFailure.invalidInput) { try AIClient.request(.ollama, model: "m", question: String(repeating: "x", count: 16_001), key: "", isConfirmed: false) }
    }

    @Test func readsEachAnswerFormat() throws {
        func reply(_ provider: AIProvider, _ json: String) throws -> AIReply? { try AIClient.reply(provider, Data(json.utf8)) }
        #expect(try reply(.ollama, #"{"choices":[{"message":{"content":"hi"},"finish_reason":"length"}],"usage":{"prompt_tokens":3,"completion_tokens":4}}"#)
            == AIReply(text: "hi", inputTokens: 3, outputTokens: 4, limit: .length))
        #expect(try reply(.claude, #"{"content":[{"type":"thinking","thinking":"x"},{"type":"text","text":"a"},{"type":"text","text":"b"}],"usage":{"input_tokens":1,"output_tokens":2}}"#)?.text == "a\nb")
        #expect(try reply(.gemini, #"{"candidates":[{"content":{"parts":[{"text":"think","thought":true},{"text":"ok"}]}}]}"#)?.text == "ok")
        #expect(try reply(.lmStudio, #"{"output":[{"type":"reasoning","content":"x"},{"type":"message","content":"ok"}],"stats":{"input_tokens":5}}"#)?.text == "ok")
        #expect(throws: AIFailure.contentFilter) { try reply(.claude, #"{"content":[],"stop_reason":"refusal"}"#) }
        #expect(try reply(.ollama, "not json") == nil && reply(.ollama, #"{"choices":[]}"#) == nil)
    }

    @Test func errorsAndAnEchoedKey() async throws {
        func client(_ load: @escaping (URLRequest) throws -> Data) -> AIClient { AIClient(load: { request, _, _ in try load(request) }) }
        for (code, failure) in [(URLError.Code.timedOut, AIFailure.timeout), (.cannotConnectToHost, .offline)] {
            await #expect(throws: failure) { try await client { _ in throw URLError(code) }.ask(.ollama, model: "m", question: "q", key: "", isConfirmed: false) }
        }
        let echo = client { [key] _ in Data(#"{"content":[{"type":"text","text":"key \#(key)"}]}"#.utf8) }
        #expect(try await echo.ask(.claude, model: "claude-x", question: "q", key: key, isConfirmed: true).text == "key [redacted]")
        let models = try await client { _ in Data(#"{"data":[{"id":"nomic-embed-text"},{"id":"qwen3"},{"id":"qwen3"}]}"#.utf8) }.models(.ollama, key: "", isConfirmed: false)
        #expect(models.map(\.id) == ["qwen3"])
        await #expect(throws: AIFailure.consent) { try await client { _ in Data() }.models(.openAI, key: key, isConfirmed: false) }
    }

    @Test func attachmentsAreJudgedByContent() throws {
        #expect(try AIAttachment(name: "a.txt", data: Data([137, 80, 78, 71, 13, 10, 26, 10, 0])).type == "image/png")
        #expect(try AIAttachment(name: "a.png", data: Data("\u{FEFF}hello".utf8)).text == "hello")
        for (name, data) in [("../a", Data("x".utf8)), ("a", Data()), ("a", Data([0, 1, 2])), ("a", Data(repeating: 65, count: 65_537))] {
            #expect(throws: AIAttachment.Unusable.self) { try AIAttachment(name: name, data: data) }
        }
        let pdf = try AIAttachment(name: "a.pdf", data: Data("%PDF-1".utf8))
        #expect(throws: AIAttachment.Unusable.self) { try AIAttachment.check([pdf], for: .ollama) }
        #expect(throws: Never.self) { try AIAttachment.check([pdf], for: .claude) }
    }

    @Test func codeBlocksAreSeparate() {
        let parts = AIReplySegment.split("Try:\n```bash\nls -la\n```\nDone\n````\n```\n````")
        #expect(parts.map(\.isCode) == [false, true, false, true] && parts[1].text == "ls -la" && parts[1].language == "bash" && parts[3].text == "```")
    }
}

/// How a reply is read for display (R24). The cases are those of Sutty for Windows.
struct ReplyMarkdownTests {
    @Test func boldCodeAndLinks() {
        func inline(_ text: String, _ expected: AIReplyInline...) { #expect(AIReplyMarkdown.inlines(text) == expected, "\(text)") }
        inline("**없어요.** 저는", .init(text: "없어요.", isBold: true), .init(text: " 저는"))
        inline("모델은 **굵게**는", .init(text: "모델은 "), .init(text: "굵게", isBold: true), .init(text: "는"))
        inline("`multipass .\\Links\\`는", .init(text: "multipass .\\Links\\", isCode: true), .init(text: "는"))
        inline("**use `a ** b` now**", .init(text: "use ", isBold: true), .init(text: "a ** b", isBold: true, isCode: true), .init(text: " now", isBold: true))
        inline("``a`b``", .init(text: "a`b", isCode: true))
        // The address stays visible, and only a web address is taken for a link.
        inline("[docs](https://a.example/x)", .init(text: "docs (https://a.example/x)"))
        inline("[https://a.example](https://a.example)", .init(text: "https://a.example"))
        inline("a<br>b", .init(text: "a<br>b"))
    }

    /// Terminal text that only looks like Markdown keeps every character.
    @Test func terminalTextStaysAsItIs() {
        for literal in ["rm *.log *.tmp", "__init__.py", "lib/**/a and lib/**/b", "2**3 and 4**5", "**open", "`open", "a ** b ** c", "arr[0](x)",
                        "[x](javascript:1)", "C:\\*\\x"] {
            #expect(AIReplyMarkdown.inlines(literal) == [AIReplyInline(text: literal)], "\(literal)")
        }
        // A spaced row of stars is a schedule, and a file mode is not a list.
        for literal in ["* * * * * /bin/backup", "* * * * *", "-rw-r--r-- 1 root", "ps | grep x", ""] {
            let blocks = AIReplyMarkdown.parse(literal)
            #expect(blocks.count == 1 && blocks[0].kind == .paragraph && blocks[0].text == literal, "\(literal)")
        }
    }

    @Test func headingsListsRulesAndQuotes() {
        let blocks = AIReplyMarkdown.parse("## 확인\n1. 첫째\n   - 안쪽\n     이어짐\n2. 둘째\n\n끝\n둘째 줄\n---\n> 인용\n> 계속")
        #expect(blocks.map(\.kind) == [.heading, .listItem, .listItem, .listItem, .paragraph, .rule, .quote])
        #expect(blocks.map(\.level) == [2, 0, 1, 0, 0, 0, 0] && blocks.map(\.marker) == ["", "1.", "•", "2.", "", "", ""])
        #expect(blocks.map(\.text) == ["확인", "첫째", "안쪽\n이어짐", "둘째", "끝\n둘째 줄", "", "인용\n계속"])
        #expect(AIReplyMarkdown.parse("a\r\n\r\n# b\r\n").map(\.text) == ["a", "b"], "Lines that end as on Windows")
    }

    @Test func tables() {
        var table = AIReplyMarkdown.parse("| 이름 | 명령 |\n|---|:-:|\n| a | `x | y` |\n| b |\n| c | d | e |\n뒤")
        func cell(_ row: Int, _ column: Int) -> String { table[0].rows[row][column].map(\.text).joined() }
        #expect(table.map(\.kind) == [.table, .paragraph] && table[0].rows.count == 4)
        #expect(cell(1, 1) == "x | y" && cell(2, 1) == "" && cell(3, 1) == "d | e")

        // Models break a line inside a cell with <br>. Elsewhere, and in code, it is text like any other.
        table = AIReplyMarkdown.parse("| 이름 | IPv4 |\n|---|---|\n| k8s | 172.28.81.191<br>10.244.0.0 <BR /> **a<br/>b** |\n| `x<br>y` | <broken> |")
        #expect(cell(1, 1) == "172.28.81.191\n10.244.0.0\na\nb" && cell(2, 0) == "x<br>y" && cell(2, 1) == "<broken>")
        #expect(AIReplyMarkdown.longestLine(table[0].rows[1][1]) == 13 && AIReplyMarkdown.longestLine(table[0].rows[0][0]) == 4)
        #expect(AIReplyMarkdown.longestLine([]) == 0)
    }

    /// A reply of the maximum size must not stall the window.
    @Test func aLargeReplyIsReadQuickly() {
        let start = Date()
        for part in ["**a ", "`a ``b ", "[a", "| ", "- ", "**a `b** "] {
            _ = AIReplyMarkdown.parse(String(repeating: part, count: AIClient.maximumReply / part.count))
        }
        #expect(Date().timeIntervalSince(start) < 10)
    }
}

@MainActor
struct ChatTests {
    @Test func modelLookupErrorsFollowTheLanguage() {
        let language = SettingsStore.shared.current.language
        defer { SettingsStore.shared.change { $0.language = language } }
        let chat = Chat(number: 1, client: AIClient { _, _, _ in
            Issue.record("An empty key must not make a request")
            return Data()
        }) { Data() }
        chat.provider = .openAI
        SettingsStore.shared.change { $0.language = "ko" }
        chat.findModels()
        #expect(chat.catalogStatus?.text == "API 키를 입력하세요.")
        SettingsStore.shared.change { $0.language = "en" }
        #expect(chat.catalogStatus?.text == "Enter an API key." && chat.catalogStatus?.isError == true)
        chat.question = "draft"
        chat.send()
        SettingsStore.shared.change { $0.language = "ko" }
        #expect(chat.status.text == "질문, 모델 ID와 API 키를 확인하세요.")
        #expect(chat.catalogStatus?.text == "모델 ID와 API 키를 확인하세요." && chat.question == "draft")
        chat.provider = .ollama
        #expect(chat.catalogStatus == nil)
    }

    @Test func aNewServerNeverInheritsThePreviousKeyOrHistory() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let file = folder.appendingPathComponent("settings.json")
        let settings = SettingsStore(file: file)
        let client = AIClient { _, _, _ in Data(#"{"choices":[{"message":{"content":"answer"}}]}"#.utf8) }
        let chat = Chat(number: 1, client: client, settings: settings) { Data() }
        chat.provider = .vllm
        chat.model = "group/model"
        chat.key = "synthetic-key"
        chat.question = "first"
        chat.send()
        await chat.finish()
        #expect(chat.history.count == 1)
        #expect(settings.save())
        let stored = try Data(contentsOf: file)
        #expect(!String(decoding: stored, as: UTF8.self).contains("synthetic-key"))
        let restored = try #require(AppSettings.read(stored))
        #expect(restored.vllmServer == VLLMServer.standard.address && restored.vllmModel == "group/model")
        chat.serverText = VLLMServer.standard.address + "/v1/"
        #expect(chat.applyServer())
        #expect(!chat.key.isEmpty && chat.history.count == 1)
        chat.question = "draft"
        chat.serverText = "localhost:8000/other"
        #expect(chat.applyServer())
        #expect(chat.key.isEmpty && chat.history.isEmpty && chat.exchanges.isEmpty)
        #expect(chat.question == "draft" && chat.model == "group/model")
        chat.serverText = "localhost:8000/?invalid"
        chat.findModels()
        #expect(!chat.isBusy && chat.catalogStatus?.isError == true)
        chat.close()
    }

    @Test func remembersTurnsAndRestoresTheQuestionAfterAFailure() async {
        var requests: [Data] = []
        var fails = false
        let client = AIClient(load: { request, _, _ in
            requests.append(request.httpBody ?? Data())
            if fails { throw URLError(.cannotConnectToHost) }
            return Data(#"{"choices":[{"message":{"content":"answer"}}]}"#.utf8)
        })
        let chat = Chat(number: 1, client: client) { Data() }
        chat.model = "local"
        chat.question = "first"
        chat.send()
        #expect(chat.isBusy && chat.question.isEmpty)
        await chat.finish()
        #expect(chat.exchanges.count == 1 && chat.exchanges[0].reply?.text == "answer")
        fails = true
        chat.question = "second"
        chat.send()
        await chat.finish()
        #expect(chat.question == "second" && chat.status.isError && chat.exchanges.count == 1)
        #expect(String(decoding: requests[1], as: UTF8.self).contains("first"), "The next question carries the conversation")
        chat.close()
        #expect(chat.exchanges.isEmpty && chat.key.isEmpty)
    }

    @Test func aQuestionThatIsTooLongIsKept() async {
        let chat = Chat(number: 1, client: AIClient(load: { _, _, _ in
            Issue.record("Something was sent")
            return Data()
        })) { Data() }
        (chat.model, chat.question) = ("m", String(repeating: "x", count: AIClient.maximumPrompt + 1))
        chat.send()
        await chat.finish()
        #expect(chat.status.isError && chat.status.text == AIFailure.size.text && chat.question.count == AIClient.maximumPrompt + 1)
    }

    /// The bubble holds the question alone, and the reply is read once for display. Copying still gives the original.
    @Test func nothingToSendAndAReplyInParts() async {
        let chat = Chat(number: 1, client: AIClient(load: { _, _, _ in
            Data(#"{"choices":[{"message":{"content":"**ok**\n```sh\nls\n```"}}]}"#.utf8)
        })) { Data() }
        chat.model = "local"
        #expect(!chat.canSend)
        chat.question = "  \n"
        #expect(!chat.canSend)
        chat.send()
        #expect(!chat.isBusy && chat.exchanges.isEmpty)
        chat.question = "why?"
        #expect(chat.canSend)
        chat.send()
        await chat.finish()
        let exchange = chat.exchanges[0]
        #expect(exchange.prompt == "why?" && exchange.files.isEmpty && exchange.reply?.text.hasPrefix("**ok**") == true)
        #expect(exchange.parts.map(\.segment.isCode) == [false, true] && exchange.parts[1].segment.text == "ls" && exchange.parts[1].segment.language == "sh")
        #expect(exchange.parts[0].blocks.map(\.inlines) == [[AIReplyInline(text: "ok", isBold: true)]])
    }

    /// A cloud provider without a key sends nothing.
    @Test func nothingIsSentWithoutAKey() async {
        let chat = Chat(number: 1, client: AIClient(load: { _, _, _ in
            Issue.record("Something was sent")
            return Data()
        })) { Data() }
        chat.provider = .claude
        chat.question = "q"
        chat.send()
        await chat.finish()
        #expect(chat.status.isError && chat.question == "q" && chat.isShowingOptions)
    }
}

@MainActor
struct CommandTests {
    @Test func theCaptureReadsBetweenTheMarksOnly() async {
        let capture = BroadcastCapture(id: "x")
        let input = capture.input("uptime\n")
        #expect(input == "echo __SUTTY_BROADCAST_''BEGIN_x__; eval 'uptime'; echo __SUTTY_BROADCAST_''END_x__\r")
        // The terminal echoes what is typed before it shows any result.
        let screen = "$ \(input)\n__SUTTY_BROADCAST_BEGIN_x__\r\n\u{1B}[32m한글 up\u{1B}[0m\r\nno newline__SUTTY_BROADCAST_END_x__\r\n$ "
        for byte in screen.utf8 { capture.feed([byte]) }
        #expect(capture.isDone)
        #expect(await capture.wait() == "한글 up\nno newline")
        let ended = BroadcastCapture()
        ended.finish(nil)
        #expect(await ended.wait() == nil)
    }

    /// Neither the prompt nor what was typed is part of the result, in the shells of a Mac.
    @Test(.timeLimit(.minutes(1)), arguments: ["", "bash --norc", "sh", "dash"])
    func aTerminalGivesOnlyTheOutput(_ shell: String) async throws {
        let session = TerminalSession(.local)
        session.start()
        while session.view.visibleText.isEmpty { try await Task.sleep(for: .milliseconds(50)) }
        if !shell.isEmpty {
            // What is typed does not contain the new prompt itself.
            #expect(session.type("exec env PS1='shell-''ready> ' \(shell)\r"))
            while !session.view.visibleText.contains("shell-ready>") { try await Task.sleep(for: .milliseconds(50)) }
        }
        #expect(try await MultiCommand.execute("echo result-$((6*7))", on: session).output == "result-42")
        #expect(try await MultiCommand.execute("for name in a b; do\n  echo \"it's $name\" # note\ndone\nprintf end", on: session).output == "it's a\nit's b\nend")
        // It runs in the shell itself, as if typed.
        _ = try await MultiCommand.execute("cd /usr/lib", on: session)
        #expect(try await MultiCommand.execute("pwd", on: session).output == "/usr/lib")
        // More than is kept, in many pieces.
        let long = try await MultiCommand.execute("head -c 400000 /dev/zero | tr '\\0' x", on: session).output
        #expect(long.hasPrefix("xxx") && long.hasSuffix("[output truncated by Sutty]") && long.count < 300_000)
        await #expect(throws: InvalidValue.self, "The terminal ended before the command did") { try await MultiCommand.execute("exit", on: session) }
        await session.close()
    }

    @Test func builtInCommandsQuoteTheirValues() throws {
        let command = SavedCommand(id: -1, name: "Search", text: "ps -ef | grep -i -- $1")
        #expect(command.parameters == [1])
        #expect(command.filledSafely([1: "a'; rm -rf /"]) == "ps -ef | grep -i -- 'a'\\''; rm -rf /'")
        #expect(command.filledSafely([:]) == nil && command.filledSafely([1: "a\nb"]) == nil)
        #expect(SavedCommand(id: 5, name: "Mine", text: "echo $1 $2").filled([1: "x"]) == "echo x $2")
        #expect(CommandLibrary.builtIn.count == 28 && Set(CommandLibrary.builtIn.map(\.id)).count == 28)
    }

    @Test func packs() throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: folder) }
        let packs = CommandPacks(folder: folder)
        func json(_ version: Int, _ extra: String = "") -> Data { Data(#"{"Id":"disk-tools","Name":"Disk","Version":\#(version),"Api":1,"Permission":"preview","Commands":["df -h"]\#(extra)}"#.utf8) }
        let first = try CommandPacks.parse(json(1)), second = try CommandPacks.parse(json(2))
        #expect(throws: (any Error).self) { try CommandPacks.parse(json(1, #","Script":"x""#)) }
        #expect(throws: (any Error).self) { try CommandPacks.parse(json(1), expected: PackEntry(id: "disk-tools", name: "Disk", version: 1, api: 1, permission: "preview", sha256: String(repeating: "A", count: 64))) }
        try packs.install(first)
        try packs.install(second)
        #expect(throws: (any Error).self, "An older version is not installed over a newer one") { try packs.install(first) }
        try packs.toggle("disk-tools")
        #expect(packs.installed().map(\.isEnabled) == [false] && packs.installed().first?.current == second)
        try packs.restore("disk-tools")
        #expect(packs.installed().first?.current == first && packs.installed().first?.previous == nil)
        #expect(throws: (any Error).self) { try packs.remove("../x") }
        try packs.remove("disk-tools")
        #expect(packs.installed().isEmpty)
    }
}
