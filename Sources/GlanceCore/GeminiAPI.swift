import Foundation

/// Wire-level details of the Gemini API call (`models/{model}:streamGenerateContent?alt=sse`). Built from
/// Google's generateContent documentation and the API discovery document, not yet tried against the live service.
public enum GeminiAPI: ChatAPI {
    public static let baseURL = "https://generativelanguage.googleapis.com/v1beta/models/"

    /// `thinkingLevel` values each model family accepts, most specific prefix first (Gemini thinking guide).
    /// Models not listed (image models, Gemini 2.5 which rejects `thinkingLevel`, custom ids) get no
    /// `thinkingConfig` at all.
    static let thinkingLevels: [(prefix: String, levels: [String])] = [
        ("gemini-4-neon", ["low", "medium", "high", "xhigh"]),
        ("gemini-4-hydrogen", ["low", "medium", "high", "xhigh"]),
        ("gemini-4-", ["low", "medium", "high"]),
        ("gemini-3-pro", ["low", "high"]),
        ("gemini-3", ["low", "medium", "high"]),
    ]

    /// `generationConfig.thinkingConfig.thinkingLevel` for this model and user effort, or nil to leave it out.
    public static func thinkingLevel(effort: String, model: String) -> String? {
        let id = model.lowercased()
        guard !id.contains("image"),
              let entry = thinkingLevels.first(where: { id.hasPrefix($0.prefix) })
        else { return nil }
        return EffortScale.clamp(effort, to: entry.levels)
    }

    public static func endpoint(model: String) -> URL {
        var id = model
        if id.hasPrefix("models/") { id.removeFirst("models/".count) }
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._")
        let escaped = id.addingPercentEncoding(withAllowedCharacters: allowed) ?? id
        return URL(string: baseURL + escaped + ":streamGenerateContent?alt=sse")!
    }

    public static func makeRequest(imageJPEG: Data, config: AppConfig, apiKey: String) throws -> URLRequest {
        let model = Provider.gemini.resolvedModel(config.model)
        let level = thinkingLevel(effort: config.effort, model: model)
        let body = GenerateContentBody(
            systemInstruction: .init(role: nil, parts: [.init(text: ClaudeAPI.systemPrompt)]),
            contents: [
                .init(role: "user", parts: [
                    .init(inlineData: .init(mimeType: "image/jpeg", data: imageJPEG.base64EncodedString())),
                    .init(text: config.prompt),
                ]),
            ],
            generationConfig: .init(maxOutputTokens: config.maxTokens,
                                    thinkingConfig: level.map { .init(thinkingLevel: $0) })
        )
        var request = URLRequest(url: endpoint(model: model), timeoutInterval: 120)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "content-type")
        request.setValue("text/event-stream", forHTTPHeaderField: "accept")
        request.setValue(apiKey, forHTTPHeaderField: "x-goog-api-key")
        request.httpBody = try JSONEncoder().encode(body)
        return request
    }

    public static func makeDecoder() -> any StreamDecoder { GeminiStreamDecoder() }
}

/// Request body in the API's camelCase JSON names; nil fields are left out.
struct GenerateContentBody: Encodable {
    struct Blob: Encodable {
        let mimeType: String
        let data: String
    }

    struct Part: Encodable {
        var text: String? = nil
        var inlineData: Blob? = nil
    }

    struct Content: Encodable {
        let role: String?
        let parts: [Part]
    }

    struct ThinkingConfig: Encodable {
        let thinkingLevel: String
    }

    struct GenerationConfig: Encodable {
        let maxOutputTokens: Int
        let thinkingConfig: ThinkingConfig?
    }

    let systemInstruction: Content
    let contents: [Content]
    let generationConfig: GenerationConfig
}

/// Reads the `alt=sse` stream: each `data:` line is a whole `GenerateContentResponse`. The terminal signal is a
/// candidate's `finishReason` (or a prompt `blockReason`); an `{"error": …}` chunk is a mid-stream error.
public struct GeminiStreamDecoder: StreamDecoder {
    /// Finish reasons that mean a safety or policy system withheld the answer.
    static let refusalReasons: Set<String> = [
        "SAFETY", "RECITATION", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII",
        "IMAGE_SAFETY", "IMAGE_PROHIBITED_CONTENT", "IMAGE_RECITATION", "ESCALATION",
    ]

    private var model: String?

    public init() {}

    public mutating func events(fromLine line: String) -> [StreamEvent] {
        guard let chunk = SSE.object(fromLine: line) else { return [] }
        if let error = chunk.object("error") {
            let code = (error["code"] as? NSNumber).map { "\($0)" }
            return [.error(type: error.string("status") ?? code ?? "error", message: error.string("message") ?? "")]
        }

        var events: [StreamEvent] = []
        if let name = chunk.string("modelVersion"), !name.isEmpty, name != model {
            model = name
            events.append(.model(name))
        }
        if let blocked = chunk.object("promptFeedback")?.string("blockReason"),
           !blocked.isEmpty, blocked != "BLOCK_REASON_UNSPECIFIED" {
            return events + [.finished(.refused(category: blocked))]
        }
        guard let candidate = chunk.objects("candidates").first else { return events }
        for part in candidate.object("content")?.objects("parts") ?? [] where !part.isTrue("thought") {
            if let text = part.string("text"), !text.isEmpty { events.append(.textDelta(text)) }
        }
        if let reason = candidate.string("finishReason"), !reason.isEmpty, reason != "FINISH_REASON_UNSPECIFIED" {
            events.append(Self.finishEvent(reason: reason, message: candidate.string("finishMessage")))
        }
        return events
    }

    static func finishEvent(reason: String, message: String?) -> StreamEvent {
        switch reason {
        case "STOP": return .finished(.normal)
        // CONTINUATION: the per-request output cap was hit (only above 65,536 tokens).
        case "MAX_TOKENS", "CONTINUATION": return .finished(.truncated)
        case _ where refusalReasons.contains(reason): return .finished(.refused(category: reason))
        default: return .error(type: reason, message: message ?? "")
        }
    }
}
