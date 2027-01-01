import Foundation

enum AIProvider: Int, CaseIterable {
    case ollama, lmStudio, openAI, claude, gemini, vllm

    var isCloud: Bool { self == .openAI || self == .claude || self == .gemini }

    var usesKey: Bool { isCloud || self == .vllm }

    /// Set before the app starts, this hides the cloud providers and blocks every request to them.
    static var isLocalOnly: Bool { ProcessInfo.processInfo.environment["SUTTY_AI_LOCAL_ONLY"] == "1" }

    static var available: [AIProvider] { isLocalOnly ? [.ollama, .lmStudio, .vllm] : [.ollama, .lmStudio, .vllm, .openAI, .claude, .gemini] }

    @MainActor var name: String {
        switch self {
        case .ollama: T("로컬 · Ollama", "Local · Ollama")
        case .vllm: T("로컬 · vLLM", "Local · vLLM")
        case .lmStudio: T("로컬 · LM Studio", "Local · LM Studio")
        case .openAI: T("클라우드 · OpenAI GPT", "Cloud · OpenAI GPT")
        case .claude: T("클라우드 · Anthropic Claude", "Cloud · Anthropic Claude")
        case .gemini: T("클라우드 · Google Gemini", "Cloud · Google Gemini")
        }
    }

    /// The models offered before the user asks the provider for its own list.
    var presets: [String] {
        switch self {
        case .openAI: ["gpt-6.3-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna"]
        case .claude: ["claude-sonnet-5-5", "claude-opus-5-5", "claude-fable-5-2", "claude-haiku-5-5"]
        case .gemini: ["gemini-4-hydrogen", "gemini-4-neon", "gemini-4-carbon", "gemini-4-argon", "gemini-3.8-flash"]
        case .ollama, .lmStudio, .vllm: []
        }
    }

    func accepts(_ model: String) -> Bool {
        !model.isEmpty && model.utf16.count <= 128
            && model.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "._-:/".contains($0)) }
            && (self != .gemini || !model.contains("/"))
    }
}

/// How long a model may think before it answers. The names are those of the providers.
enum AIEffort: String, CaseIterable {
    case standard = "default", none, on, minimal, low, medium, high, xhigh, max

    @MainActor var name: String {
        switch self {
        case .standard: T("기본", "Default")
        case .none: T("끄기", "Off")
        case .on: T("켜기", "On")
        case .minimal: T("최소", "Minimal")
        case .low: T("낮음", "Low")
        case .medium: T("중간", "Medium")
        case .high: T("높음", "High")
        case .xhigh: T("매우 높음", "Extra high")
        case .max: T("최대", "Max")
        }
    }
}

struct AIModel: Equatable, Identifiable {
    let id: String
    var efforts: [AIEffort]

    /// The effort levels known for a model. Unknown models get only the default.
    static func efforts(_ provider: AIProvider, _ id: String) -> [AIEffort] {
        let basic: [AIEffort] = [.standard, .low, .medium, .high]
        switch provider {
        case .openAI:
            if id.hasPrefix("gpt-6.") || id.hasPrefix("gpt-6-") {
                return id.contains("terra") || id.contains("luna")
                    ? [.standard, .none, .low, .medium, .high, .xhigh, .max] : basic + [.xhigh, .max]
            }
            if id.hasPrefix("gpt-5.4") || id.hasPrefix("gpt-5.5") { return [.standard, .none, .low, .medium, .high, .xhigh] }
        case .claude:
            if provider.presets.contains(id) { return basic + [.xhigh, .max] }
        case .gemini:
            if ["gemini-4-neon", "gemini-4-hydrogen"].contains(id) { return basic + [.xhigh] }
            if ["gemini-4-carbon", "gemini-4-argon", "gemini-3.8-flash", "gemini-3.7-flash", "gemini-3.1-pro-preview"].contains(id) { return basic }
            if ["gemini-3.6-flash", "gemini-3.5-flash-lite", "gemini-3.1-flash-lite"].contains(id) {
                return [.standard, .minimal, .low, .medium, .high]
            }
        case .ollama, .lmStudio, .vllm: break
        }
        return [.standard]
    }

    @MainActor static func title(_ id: String) -> String {
        let parts = id.split(separator: "-", omittingEmptySubsequences: false)
        if parts.count == 3, parts[0] == "gpt", let first = parts[2].first {
            return "GPT-\(parts[1]) \(first.uppercased())\(parts[2].dropFirst())"
        }
        return id.trimmed.isEmpty ? T("모델 선택", "Choose model") : id
    }

    /// OpenAI models that cannot hold a conversation through this interface.
    static func isIncompatible(_ model: String) -> Bool {
        let id = model.lowercased()
        return id.wholeMatch(of: #/gpt-5\.4-pro(-\d{4}-\d{2}-\d{2})?/#) != nil
            || ["omni-moderation", "text-moderation", "dall-e", "whisper", "tts-"].contains(where: id.hasPrefix)
            || ["embedding", "-image", "-transcribe", "-tts"].contains(where: id.contains)
    }
}

struct AITurn: Equatable {
    let question: String
    let answer: String
    var length: Int { question.utf16.count + answer.utf16.count }
}

struct AIReply: Equatable {
    enum Limit { case length, contentFilter }
    var text: String
    var inputTokens: Int?
    var outputTokens: Int?
    var limit: Limit?
}

enum AIFailure: Error, Equatable {
    case invalidInput, consent, unauthorized, rateLimit, server, offline, timeout, invalidResponse, size, incompatibleModel, contentFilter

    @MainActor var text: String { reason.text }

    var reason: Bilingual {
        switch self {
        case .incompatibleModel: Bilingual("이 모델은 Chat Completions를 지원하지 않습니다. 다른 모델을 선택하세요.", "This model does not support Chat Completions. Select another model.")
        case .contentFilter: Bilingual("콘텐츠 필터로 인해 응답이 제한되었습니다.", "The response was restricted by the content filter.")
        case .invalidInput: Bilingual("질문, 모델 ID와 API 키를 확인하세요.", "Check the question, model ID and API key.")
        case .unauthorized: Bilingual("API 인증 또는 접근 권한을 확인하세요.", "Check API credentials and permissions.")
        case .rateLimit: Bilingual("요청 한도에 도달했습니다.", "Request limit reached.")
        case .timeout: Bilingual("90초 안에 응답하지 않았습니다.", "Request timed out after 90 seconds.")
        case .offline: Bilingual("네트워크 또는 로컬 서버를 확인하세요.", "Check the network or local server.")
        case .size: Bilingual("요청 또는 답변이 너무 큽니다.", "Request or response is too large.")
        case .invalidResponse: Bilingual("텍스트 답변을 읽을 수 없습니다.", "Unable to read a text answer.")
        case .server, .consent: Bilingual("모델 ID와 이미지·추론 강도 지원 여부를 확인하세요.", "Check the model ID and its vision and reasoning support.")
        }
    }
}

/// A file or a picture of the terminal that goes along with one question.
struct AIAttachment: Identifiable, Equatable {
    static let maximumFiles = 6
    static let maximumBytes = 3 * 1024 * 1024
    static let maximumText = 64 * 1024
    static let maximumTotal = 5 * 1024 * 1024

    struct Unusable: Error {}

    let id = UUID()
    let name: String
    let type: String
    let data: Data
    /// Set for text files. Their content becomes part of the question.
    let text: String?
    var isImage: Bool { type.hasPrefix("image/") }

    /// The kind comes from the content, never from the name.
    init(name: String, data: Data) throws {
        guard !name.trimmed.isEmpty, name.utf16.count <= 255, !name.contains(where: { "/\\:".contains($0) }), !name.hasControlCharacters,
              !data.isEmpty, data.count <= Self.maximumBytes else { throw Unusable() }
        (self.name, self.data) = (name, data)
        let bytes = [UInt8](data.prefix(12))
        if bytes.starts(with: [137, 80, 78, 71, 13, 10, 26, 10]) { (type, text) = ("image/png", nil) }
        else if bytes.starts(with: [255, 216, 255]) { (type, text) = ("image/jpeg", nil) }
        else if bytes.count == 12, bytes.starts(with: Array("RIFF".utf8)), Array(bytes[8...]) == Array("WEBP".utf8) { (type, text) = ("image/webp", nil) }
        else if bytes.starts(with: Array("%PDF-".utf8)) { (type, text) = ("application/pdf", nil) }
        else {
            guard data.count <= Self.maximumText, !data.contains(0), var content = String(data: data, encoding: .utf8) else { throw Unusable() }
            if content.hasPrefix("\u{FEFF}") { content.removeFirst() }
            guard !content.trimmed.isEmpty else { throw Unusable() }
            (type, text) = ("text/plain", content)
        }
    }

    static func check(_ files: [AIAttachment], for provider: AIProvider) throws {
        guard files.count <= maximumFiles, files.reduce(0, { $0 + $1.data.count }) <= maximumTotal,
              files.filter({ $0.text != nil }).reduce(0, { $0 + $1.data.count }) <= maximumText else { throw Unusable() }
        guard provider.isCloud || !files.contains(where: { $0.type == "application/pdf" }) else { throw Unusable() }
    }

    fileprivate var address: String { "data:\(type);base64,\(data.base64EncodedString())" }

    func part(for provider: AIProvider, isNativeStudio: Bool) -> [String: Any] {
        if isNativeStudio { return ["type": "image", "data_url": address] }
        switch provider {
        case .claude:
            return ["type": isImage ? "image" : "document", "source": ["type": "base64", "media_type": type, "data": data.base64EncodedString()]]
        case .gemini: return ["inlineData": ["mimeType": type, "data": data.base64EncodedString()]]
        case .openAI where !isImage: return ["type": "file", "file": ["filename": name, "file_data": address]]
        default: return ["type": "image_url", "image_url": ["url": address]]
        }
    }
}

/// A piece of an answer: prose, or the inside of a fenced code block.
struct AIReplySegment: Equatable {
    let text: String
    var isCode = false
    var language = ""

    static func split(_ reply: String) -> [AIReplySegment] {
        var segments: [AIReplySegment] = []
        var lines: [Substring] = []
        var fence = 0
        var language = ""
        func finish(isCode: Bool) {
            let text = lines.joined(separator: "\n").trimmingCharacters(in: CharacterSet(charactersIn: "\n"))
            lines = []
            if !text.trimmed.isEmpty { segments.append(AIReplySegment(text: text, isCode: isCode, language: isCode ? language : "")) }
        }
        for line in reply.replacingOccurrences(of: "\r\n", with: "\n").split(separator: "\n", omittingEmptySubsequences: false) {
            let trimmed = String(line).trimmed
            let ticks = trimmed.prefix { $0 == "`" }.count
            let info = String(trimmed.dropFirst(ticks)).trimmed
            if fence == 0, ticks >= 3, !info.contains("`") {
                finish(isCode: false)
                fence = ticks
                language = info.split(separator: " ").first.map(String.init) ?? ""
            } else if fence > 0, ticks >= fence, info.isEmpty {
                finish(isCode: true)
                fence = 0
            } else { lines.append(line) }
        }
        finish(isCode: fence > 0)
        return segments.isEmpty ? [AIReplySegment(text: reply)] : segments
    }

    /// A piece of a reply as it is drawn: code as it came, or prose read into blocks.
    struct Part: Identifiable {
        let id: Int
        let segment: AIReplySegment
        let blocks: [AIReplyBlock]
    }

    static func parts(_ reply: String) -> [Part] {
        split(reply).enumerated().map { Part(id: $0.offset, segment: $0.element, blocks: $0.element.isCode ? [] : AIReplyMarkdown.parse($0.element.text)) }
    }
}
