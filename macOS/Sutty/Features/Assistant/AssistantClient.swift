import Foundation

/// Talks to the AI providers. A self-hosted server is chosen explicitly. Nothing goes to a cloud
/// provider unless the caller says that the user agreed.
struct AIClient {
    static let maximumPrompt = 16_000
    static let maximumTurns = 6
    static let maximumHistory = 32_000
    static let maximumReply = 262_144

    /// Sends a request with a time limit in seconds and a size limit for the answer.
    var load: (URLRequest, TimeInterval, Int) async throws -> Data = { request, seconds, limit in
        try await WebClient(timeout: seconds, limit: limit, isDirect: true).send(request)
    }

    // MARK: Asking

    func ask(
        _ provider: AIProvider, model: String, question: String, key: String, isConfirmed: Bool,
        effort: AIEffort = .standard, history: [AITurn] = [], files: [AIAttachment] = [], server: VLLMServer = .standard
    ) async throws -> AIReply {
        let request = try Self.request(provider, model: model, question: question, key: key, isConfirmed: isConfirmed, effort: effort, history: history, files: files, server: server)
        let data = try await answer(request, seconds: 90, limit: Self.maximumReply)
        guard var reply = try Self.reply(provider, data) else { throw AIFailure.invalidResponse }
        try Task.checkCancellation()
        if provider.usesKey, !key.isEmpty { reply.text = reply.text.replacingOccurrences(of: key, with: "[redacted]") }
        return reply
    }

    private func answer(_ request: URLRequest, seconds: TimeInterval, limit: Int) async throws -> Data {
        do { return try await load(request, seconds, limit) } catch let failure as WebClient.Failure {
            throw switch failure.status {
            case 401, 403: AIFailure.unauthorized
            case 429: AIFailure.rateLimit
            default: AIFailure.server
            }
        } catch is WebClient.TooLarge { throw AIFailure.size } catch let error as URLError {
            if error.code == .cancelled || Task.isCancelled { throw CancellationError() }
            throw error.code == .timedOut ? AIFailure.timeout : AIFailure.offline
        }
    }

    static func request(
        _ provider: AIProvider, model: String, question: String, key: String, isConfirmed: Bool,
        effort: AIEffort = .standard, history: [AITurn] = [], files: [AIAttachment] = [], server: VLLMServer = .standard
    ) throws -> URLRequest {
        guard !provider.isCloud || (isConfirmed && !AIProvider.isLocalOnly) else { throw AIFailure.consent }
        guard provider.accepts(model) else { throw AIFailure.invalidInput }
        if provider == .openAI, AIModel.isIncompatible(model) { throw AIFailure.incompatibleModel }
        guard !question.trimmed.isEmpty, question.utf16.count <= maximumPrompt else { throw AIFailure.invalidInput }
        guard history.count <= maximumTurns, history.reduce(0, { $0 + $1.length }) <= maximumHistory else { throw AIFailure.size }
        guard provider.isCloud || !files.contains(where: { $0.type == "application/pdf" }) else { throw AIFailure.invalidInput }
        do { try AIAttachment.check(files, for: provider) } catch { throw AIFailure.size }
        if provider.isCloud || (provider == .vllm && !key.isEmpty) {
            // The key belongs in the header. In a message it would stay in the provider's records.
            let texts = [model, question] + history.flatMap { [$0.question, $0.answer] } + files.flatMap { [$0.name, $0.text ?? ""] }
            guard isKey(key), !texts.contains(where: { $0.contains(key) }) else { throw AIFailure.invalidInput }
        }

        let prompt = files.reduce(question) { text, file in file.text.map { "\(text)\n\n--- \(file.name) ---\n\($0)" } ?? text }
        let isNativeStudio = provider == .lmStudio && effort != .standard
        let isGemini = provider == .gemini
        var messages: [[String: Any]] = history.flatMap { turn -> [[String: Any]] in
            isGemini ? [["role": "user", "parts": [["text": turn.question]]], ["role": "model", "parts": [["text": turn.answer]]]]
                : [["role": "user", "content": turn.question], ["role": "assistant", "content": turn.answer]]
        }
        var parts: [[String: Any]] = []
        if isNativeStudio {
            if !history.isEmpty {
                let turns = try JSONSerialization.data(withJSONObject: history.map { ["Question": $0.question, "Answer": $0.answer] }, options: .sortedKeys)
                parts.append(["type": "text", "content": "Prior conversation (JSON):\n" + String(decoding: turns, as: UTF8.self)])
            }
            parts.append(["type": "text", "content": prompt])
        } else { parts.append(isGemini ? ["text": prompt] : ["type": "text", "text": prompt]) }
        parts += files.filter { $0.text == nil }.map { $0.part(for: provider, isNativeStudio: isNativeStudio) }
        messages.append(isGemini ? ["role": "user", "parts": parts] : ["role": "user", "content": parts.count == 1 ? prompt as Any : parts])

        let level = switch (effort, provider) {
        case (.on, .ollama): "medium"
        case (.none, .lmStudio): "off"
        default: effort.rawValue
        }
        let limit = switch effort {
        case .xhigh, .max: 32_768
        case .standard where !provider.isCloud: 2_048
        default: 8_192
        }
        var body: [String: Any]
        if isNativeStudio {
            body = ["model": model, "input": parts, "reasoning": level, "max_output_tokens": limit, "store": false, "stream": false]
        } else if isGemini {
            var configuration: [String: Any] = ["maxOutputTokens": limit]
            if effort != .standard { configuration["thinkingConfig"] = ["thinkingLevel": level.uppercased()] }
            body = ["contents": messages, "generationConfig": configuration]
        } else {
            body = ["model": model, "messages": messages, provider == .openAI ? "max_completion_tokens" : "max_tokens": limit]
            if provider == .openAI { body["store"] = false }
            if provider != .claude { body["stream"] = false }
            if effort != .standard && provider != .vllm {
                if provider == .claude { body["output_config"] = ["effort": level] } else { body["reasoning_effort"] = level }
            }
        }
        let data = try JSONSerialization.data(withJSONObject: body, options: [.sortedKeys, .withoutEscapingSlashes])
        guard data.count <= 65_536 + (history.isEmpty ? 0 : 196_608) + (files.isEmpty ? 0 : 9 * 1024 * 1024) else { throw AIFailure.size }

        let address = switch provider {
        case .vllm: try server.endpoint("chat/completions")
        case .ollama: "http://127.0.0.1:11434/v1/chat/completions"
        case .lmStudio: isNativeStudio ? "http://127.0.0.1:1234/api/v1/chat" : "http://127.0.0.1:1234/v1/chat/completions"
        case .openAI: "https://api.openai.com/v1/chat/completions"
        case .claude: "https://api.anthropic.com/v1/messages"
        case .gemini: "https://generativelanguage.googleapis.com/v1beta/models/\(model):generateContent"
        }
        guard let url = URL(string: address) else { throw AIFailure.invalidInput }
        var request = URLRequest(url: url)
        request.httpMethod = "POST"
        request.httpBody = data
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        try authenticate(&request, provider, key)
        return request
    }

    private static func isKey(_ key: String) -> Bool { (1...4096).contains(key.utf8.count) && key.utf8.allSatisfy { $0 > 32 && $0 < 127 } }

    private static func authenticate(_ request: inout URLRequest, _ provider: AIProvider, _ key: String) throws {
        guard provider.usesKey, provider.isCloud || !key.isEmpty else { return }
        guard isKey(key) else { throw AIFailure.invalidInput }
        switch provider {
        case .claude:
            request.setValue(key, forHTTPHeaderField: "x-api-key")
            request.setValue("2026-10-21", forHTTPHeaderField: "anthropic-version")
        case .gemini: request.setValue(key, forHTTPHeaderField: "x-goog-api-key")
        default: request.setValue("Bearer \(key)", forHTTPHeaderField: "Authorization")
        }
    }

    /// Nil if the answer has no text.
    static func reply(_ provider: AIProvider, _ data: Data) throws -> AIReply? {
        guard data.count <= maximumReply, let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { return nil }
        func first(_ name: String) -> [String: Any]? { (root[name] as? [[String: Any]])?.first }
        let output = provider == .lmStudio ? root["output"] as? [[String: Any]] : nil
        let reason = switch provider {
        case .claude: root["stop_reason"] as? String
        case .gemini: first("candidates")?["finishReason"] as? String
        default: first("choices")?["finish_reason"] as? String
        }
        let limit: AIReply.Limit? = switch reason {
        case "length", "max_tokens", "model_context_window_exceeded", "MAX_TOKENS": .length
        case "content_filter", "refusal", "SAFETY", "RECITATION", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII": .contentFilter
        default: nil
        }
        func join(_ texts: [String]?) -> String? { texts?.joined(separator: "\n") }
        let text: String? = if let output {
            join(output.filter { $0["type"] as? String == "message" }.compactMap { $0["content"] as? String })
        } else {
            switch provider {
            case .claude: join((root["content"] as? [[String: Any]])?.filter { $0["type"] as? String == "text" }.compactMap { $0["text"] as? String })
            case .gemini:
                join(((first("candidates")?["content"] as? [String: Any])?["parts"] as? [[String: Any]])?
                    .filter { $0["thought"] as? Bool != true }.compactMap { $0["text"] as? String })
            default: (first("choices")?["message"] as? [String: Any])?["content"] as? String
            }
        }
        guard let text, !text.trimmed.isEmpty else {
            if limit == .contentFilter { throw AIFailure.contentFilter }
            return nil
        }
        let usage = root[output != nil ? "stats" : provider == .gemini ? "usageMetadata" : "usage"] as? [String: Any]
        func count(_ name: String) -> Int? { (usage?[name] as? Int).flatMap { $0 >= 0 ? $0 : nil } }
        let names = switch provider {
        case .gemini: ("promptTokenCount", "candidatesTokenCount")
        case .lmStudio where output != nil: ("input_tokens", "total_output_tokens")
        case .claude: ("input_tokens", "output_tokens")
        default: ("prompt_tokens", "completion_tokens")
        }
        return AIReply(text: text, inputTokens: count(names.0), outputTokens: count(names.1), limit: limit)
    }

    // MARK: Finding models

    func models(_ provider: AIProvider, key: String, isConfirmed: Bool, server: VLLMServer = .standard) async throws -> [AIModel] {
        guard !provider.isCloud || (isConfirmed && !AIProvider.isLocalOnly) else { throw AIFailure.consent }
        let address = switch provider {
        case .openAI: "https://api.openai.com/v1/models"
        case .claude: "https://api.anthropic.com/v1/models?limit=100"
        case .gemini: "https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000"
        case .lmStudio: "http://127.0.0.1:1234/api/v1/models"
        case .vllm: try server.endpoint("models")
        case .ollama: "http://127.0.0.1:11434/v1/models"
        }
        let end = Date.now.addingTimeInterval(15)
        func fetch(_ request: URLRequest) async throws -> Data {
            let left = end.timeIntervalSinceNow
            guard left > 0 else { throw AIFailure.timeout }
            return try await answer(request, seconds: left, limit: 2 * 1024 * 1024)
        }
        guard let url = URL(string: address) else { throw AIFailure.invalidInput }
        var request = URLRequest(url: url)
        try Self.authenticate(&request, provider, key)
        guard var models = Self.models(provider, try await fetch(request)) else { throw AIFailure.invalidResponse }
        if provider == .ollama {
            for index in models.indices.prefix(32) {
                var show = URLRequest(url: URL(string: "http://127.0.0.1:11434/api/show")!)
                show.httpMethod = "POST"
                show.setValue("application/json", forHTTPHeaderField: "Content-Type")
                show.httpBody = try JSONSerialization.data(withJSONObject: ["model": models[index].id])
                do {
                    let details = try JSONSerialization.jsonObject(with: try await fetch(show)) as? [String: Any]
                    if let values = (details?["thinking"] as? [String: Any])?["values"] as? [Any] { models[index].efforts = Self.localEfforts(values) }
                } catch let error as CancellationError { throw error } catch AIFailure.timeout { throw AIFailure.timeout } catch {
                    // Older versions list models without telling whether they can think.
                }
            }
        }
        return models.filter { !provider.usesKey || key.isEmpty || !$0.id.contains(key) }
    }

    private static func localEfforts(_ values: [Any]) -> [AIEffort] {
        var efforts: [AIEffort] = [.standard]
        for value in values {
            // JSON numbers and booleans are the same class here, so the text decides.
            let name = (value as? String ?? (value as? Bool).map { $0 ? "true" : "false" } ?? "").lowercased()
            let effort: AIEffort? = switch name {
            case "false", "off": AIEffort.none
            case "true": .on
            default: AIEffort(rawValue: name)
            }
            if let effort, !efforts.contains(effort) { efforts.append(effort) }
        }
        return efforts
    }

    static func models(_ provider: AIProvider, _ data: Data) -> [AIModel]? {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let list = root[provider == .gemini || provider == .lmStudio ? "models" : "data"] as? [[String: Any]] else { return nil }
        var result: [AIModel] = []
        for item in list {
            guard var id = item[provider == .gemini ? "name" : provider == .lmStudio ? "key" : "id"] as? String else { continue }
            if provider == .gemini {
                if id.hasPrefix("models/") { id.removeFirst(7) }
                if let methods = item["supportedGenerationMethods"] as? [String], !methods.contains("generateContent") { continue }
            }
            guard provider.accepts(id), !id.lowercased().contains("embed"), !result.contains(where: { $0.id == id }) else { continue }
            if provider == .openAI {
                let others = ["realtime", "audio", "image", "transcribe", "tts", "codex", "search-api"]
                if AIModel.isIncompatible(id) || !(id.hasPrefix("gpt-") || id.hasPrefix("o")) || others.contains(where: id.contains) { continue }
            }
            if provider == .lmStudio, let type = item["type"] as? String, type != "llm" { continue }
            var efforts = AIModel.efforts(provider, id)
            let abilities = item["capabilities"] as? [String: Any]
            if provider == .lmStudio, let options = (abilities?["reasoning"] as? [String: Any])?["allowed_options"] as? [Any] { efforts = localEfforts(options) }
            if provider == .claude, let effort = abilities?["effort"] as? [String: Any] {
                efforts = AIEffort.allCases.filter { $0 == .standard || (effort[$0.rawValue] as? [String: Any])?["supported"] as? Bool == true }
            }
            result.append(AIModel(id: id, efforts: efforts))
        }
        let presets = provider.presets
        func rank(_ model: AIModel) -> Int { presets.firstIndex(of: model.id) ?? .max }
        return Array(result.sorted { (rank($0), $1.id) < (rank($1), $0.id) }.prefix(256))
    }
}
