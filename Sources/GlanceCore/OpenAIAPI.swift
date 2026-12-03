import Foundation

/// Wire-level details of the OpenAI Responses API call (`POST /v1/responses`, streamed). Built from OpenAI's
/// API reference and OpenAPI spec, not yet tried against the live service.
public enum OpenAIAPI: ChatAPI {
    public static let endpoint = URL(string: "https://api.openai.com/v1/responses")!

    /// Effort levels each model family accepts in `reasoning.effort`, most specific prefix first. The GPT-6
    /// models (6.2 Astra and Sol, 6.1 Terra, 6 Luna) take `low` … `max`; for older reasoning models only the
    /// levels every one of them has are sent. Models not listed (GPT-4o, GPT-4.1, chat models, custom ids) get
    /// no `reasoning` field at all.
    static let effortLevels: [(prefix: String, levels: [String])] = [
        ("gpt-6", ["low", "medium", "high", "xhigh", "max"]),
        ("gpt-5", ["low", "medium", "high"]),
        ("o3", ["low", "medium", "high"]),
        ("o4", ["low", "medium", "high"]),
    ]

    /// `reasoning.effort` for this model and user effort, or nil to leave `reasoning` out.
    public static func reasoningEffort(effort: String, model: String) -> String? {
        let id = model.lowercased()
        // `gpt-5-chat-latest` and friends are not reasoning-configurable.
        guard !id.contains("chat"),
              let entry = effortLevels.first(where: { id.hasPrefix($0.prefix) })
        else { return nil }
        return EffortScale.clamp(effort, to: entry.levels)
    }

    public static func makeRequest(imageJPEG: Data, config: AppConfig, apiKey: String) throws -> URLRequest {
        let model = Provider.openai.resolvedModel(config.model)
        let body = ResponsesBody(
            model: model,
            instructions: ClaudeAPI.systemPrompt,
            input: [
                .init(role: "user", content: [
                    // `detail` is required by the schema; `auto` is its documented default.
                    .init(type: "input_image", imageUrl: "data:image/jpeg;base64," + imageJPEG.base64EncodedString(),
                          detail: "auto"),
                    .init(type: "input_text", text: config.prompt),
                ]),
            ],
            maxOutputTokens: config.maxTokens,
            reasoning: reasoningEffort(effort: config.effort, model: model).map { .init(effort: $0) },
            // Screenshots are not kept on OpenAI's side for later retrieval (the default would store them).
            store: false,
            stream: true
        )
        let encoder = JSONEncoder()
        encoder.keyEncodingStrategy = .convertToSnakeCase

        var request = URLRequest(url: endpoint, timeoutInterval: 120)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "content-type")
        request.setValue("text/event-stream", forHTTPHeaderField: "accept")
        request.setValue("Bearer \(apiKey)", forHTTPHeaderField: "authorization")
        request.httpBody = try encoder.encode(body)
        return request
    }

    public static func makeDecoder() -> any StreamDecoder { OpenAIStreamDecoder() }
}

/// Request body; keys are converted to snake_case when encoded, and nil fields are left out.
struct ResponsesBody: Encodable {
    struct Part: Encodable {
        let type: String
        var text: String? = nil
        var imageUrl: String? = nil
        var detail: String? = nil
    }

    struct InputMessage: Encodable {
        let role: String
        let content: [Part]
    }

    struct Reasoning: Encodable {
        let effort: String
    }

    let model: String
    let instructions: String
    let input: [InputMessage]
    let maxOutputTokens: Int
    let reasoning: Reasoning?
    let store: Bool
    let stream: Bool
}

/// Reads the Responses API event stream. Terminal events: `response.completed`, `response.incomplete`
/// (`max_output_tokens` → truncated, `content_filter` → refused), `response.failed` and `error`.
/// A model refusal arrives as a `refusal` content part instead of `output_text`.
public struct OpenAIStreamDecoder: StreamDecoder {
    private var model: String?
    private var sawRefusal = false

    public init() {}

    public mutating func events(fromLine line: String) -> [StreamEvent] {
        guard let event = SSE.object(fromLine: line) else { return [] }
        switch event.string("type") {
        case "response.created", "response.in_progress":
            return modelEvent(event.object("response"))
        case "response.output_text.delta":
            guard let delta = event.string("delta"), !delta.isEmpty else { return [] }
            return [.textDelta(delta)]
        case "response.refusal.delta", "response.refusal.done":
            sawRefusal = true
            return []
        case "response.completed":
            let response = event.object("response")
            if let response, Self.containsRefusal(response) { sawRefusal = true }
            return modelEvent(response) + [.finished(sawRefusal ? .refused(category: nil) : .normal)]
        case "response.incomplete":
            let response = event.object("response")
            let finish: StreamFinish = response?.object("incomplete_details")?.string("reason") == "content_filter"
                ? .refused(category: "content_filter")
                : .truncated
            return modelEvent(response) + [.finished(finish)]
        case "response.failed":
            let error = event.object("response")?.object("error")
            return [.error(type: error?.string("code") ?? "response_failed", message: error?.string("message") ?? "")]
        case "error":
            // The documented shape has `code` and `message` at the top level; the SDK also accepts a nested `error`.
            let nested = event.object("error")
            return [.error(type: event.string("code") ?? nested?.string("code") ?? nested?.string("type") ?? "error",
                           message: event.string("message") ?? nested?.string("message") ?? "")]
        case nil:
            guard let error = event.object("error") else { return [] }
            return [.error(type: error.string("code") ?? error.string("type") ?? "error",
                           message: error.string("message") ?? "")]
        default:
            return []
        }
    }

    private mutating func modelEvent(_ response: [String: Any]?) -> [StreamEvent] {
        guard let name = response?.string("model"), !name.isEmpty, name != model else { return [] }
        model = name
        return [.model(name)]
    }

    private static func containsRefusal(_ response: [String: Any]) -> Bool {
        response.objects("output").contains { item in
            item.objects("content").contains { $0.string("type") == "refusal" }
        }
    }
}
