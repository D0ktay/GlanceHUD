import Foundation
import Testing
@testable import GlanceCore

@Suite struct ProviderSettingTests {
    private func decode(_ json: String) throws -> AppConfig {
        try JSONDecoder().decode(AppConfig.self, from: Data(json.utf8))
    }

    @Test func defaultsToClaude() throws {
        #expect(AppConfig.default.provider == .claude)
        #expect(try decode("{}").provider == .claude)
    }

    @Test func namesAndAliasesAreCaseInsensitive() {
        #expect(Provider.parse("claude") == .claude)
        #expect(Provider.parse(" Anthropic ") == .claude)
        #expect(Provider.parse("OpenAI") == .openai)
        #expect(Provider.parse("chatgpt") == .openai)
        #expect(Provider.parse("GPT") == .openai)
        #expect(Provider.parse("GEMINI") == .gemini)
        #expect(Provider.parse("google") == .gemini)
        #expect(Provider.parse("mistral") == nil)
        #expect(Provider.parse("") == nil)
    }

    @Test func unknownOrMistypedProviderFallsBackToClaude() throws {
        #expect(try decode(#"{"provider": "mistral"}"#).provider == .claude)
        #expect(try decode(#"{"provider": 3}"#).provider == .claude)
        #expect(try decode(#"{"provider": "Google"}"#).provider == .gemini)
    }

    @Test func providerIsWrittenAsItsName() throws {
        let data = try JSONEncoder().encode(AppConfig.default)
        let object = try JSONSerialization.jsonObject(with: data) as? [String: Any]
        #expect(object?["provider"] as? String == "claude")
        #expect(object?["openaiApiKey"] == nil)
        #expect(object?["geminiApiKey"] == nil)
    }

    @Test func perProviderKeysAreRead() throws {
        let config = try decode(#"{"apiKey": "a", "openaiApiKey": "o", "geminiApiKey": "g"}"#)
        #expect(config.apiKey == "a")
        #expect(config.openaiApiKey == "o")
        #expect(config.geminiApiKey == "g")
    }

    @Test func modelFollowsTheProvider() throws {
        // The default file still says claude-opus-5-5; changing only the provider is enough.
        #expect(try decode(#"{"provider": "openai", "model": "claude-opus-5-5"}"#).model == "gpt-6.2-astra")
        #expect(try decode(#"{"provider": "gemini", "model": "claude-opus-5-5"}"#).model == "gemini-4-carbon")
        #expect(try decode(#"{"provider": "gemini"}"#).model == "gemini-4-carbon")
        #expect(try decode(#"{"provider": "claude", "model": "gpt-6.2-sol"}"#).model == "claude-opus-5-5")
        #expect(try decode(#"{"provider": "openai", "model": "gemini-4-neon"}"#).model == "gpt-6.2-astra")
        #expect(try decode(#"{"provider": "openai", "model": " "}"#).model == "gpt-6.2-astra")
    }

    @Test func aModelOfTheSelectedProviderIsKept() throws {
        #expect(try decode(#"{"provider": "openai", "model": "gpt-6.2-sol"}"#).model == "gpt-6.2-sol")
        #expect(try decode(#"{"provider": "openai", "model": "o3"}"#).model == "o3")
        #expect(try decode(#"{"provider": "gemini", "model": "gemini-4-hydrogen"}"#).model == "gemini-4-hydrogen")
        #expect(try decode(#"{"model": "claude-sonnet-5-5"}"#).model == "claude-sonnet-5-5")
    }

    @Test func anUnknownModelIdIsPassedThrough() throws {
        #expect(try decode(#"{"provider": "openai", "model": "my-finetune"}"#).model == "my-finetune")
        #expect(try decode(#"{"provider": "gemini", "model": "learnlm-9"}"#).model == "learnlm-9")
        #expect(Provider.claude.resolvedModel("Claude-Opus-5-5") == "Claude-Opus-5-5")
        #expect(Provider.openai.resolvedModel("CLAUDE-opus") == "gpt-6.2-astra")
    }

    @Test func writingTheProviderKeepsEveryOtherKey() throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("GlanceHUDTests-\(UUID().uuidString)", isDirectory: true)
        let store = ConfigStore(fileURL: directory.appendingPathComponent("config.json"))
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        try Data(#"{"model": "claude-opus-5-5", "unknownKey": 1, "apiKey": "secret"}"#.utf8).write(to: store.fileURL)
        try store.writeProvider(.gemini)
        let object = try JSONSerialization.jsonObject(with: Data(contentsOf: store.fileURL)) as? [String: Any]
        #expect(object?["provider"] as? String == "gemini")
        #expect(object?["model"] as? String == "claude-opus-5-5")
        #expect(object?["unknownKey"] as? Int == 1)
        #expect(object?["apiKey"] as? String == "secret")
        #expect(store.load().config.provider == .gemini)
        #expect(store.load().config.model == "gemini-4-carbon")
    }

    @Test func writingTheProviderCreatesAMissingFile() throws {
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("GlanceHUDTests-\(UUID().uuidString)", isDirectory: true)
        let store = ConfigStore(fileURL: directory.appendingPathComponent("config.json"))
        try store.writeProvider(.openai)
        #expect(store.load().config.provider == .openai)
        #expect(store.load().config.fontSize == AppConfig.default.fontSize)
    }
}

@Suite struct EffortMappingTests {
    @Test func clampMovesDownToTheHighestSupportedLevel() {
        #expect(EffortScale.clamp("max", to: ["low", "medium", "high"]) == "high")
        #expect(EffortScale.clamp("xhigh", to: ["low", "medium", "high", "xhigh"]) == "xhigh")
        #expect(EffortScale.clamp("medium", to: ["low", "high"]) == "low")
        #expect(EffortScale.clamp("low", to: ["high"]) == "high")
        #expect(EffortScale.clamp("", to: ["low"]) == nil)
        #expect(EffortScale.clamp("low", to: []) == nil)
    }

    @Test func openAIGpt6TakesTheWholeScale() {
        for level in EffortScale.levels {
            #expect(OpenAIAPI.reasoningEffort(effort: level, model: "gpt-6.2-astra") == level)
        }
        #expect(OpenAIAPI.reasoningEffort(effort: "max", model: "gpt-6-luna") == "max")
    }

    @Test func openAIOlderReasoningModelsAreClampedToHigh() {
        #expect(OpenAIAPI.reasoningEffort(effort: "max", model: "gpt-5.5") == "high")
        #expect(OpenAIAPI.reasoningEffort(effort: "xhigh", model: "o3") == "high")
        #expect(OpenAIAPI.reasoningEffort(effort: "low", model: "o4-mini") == "low")
    }

    @Test func openAIModelsWithoutTheControlGetNothing() {
        #expect(OpenAIAPI.reasoningEffort(effort: "low", model: "gpt-4o") == nil)
        #expect(OpenAIAPI.reasoningEffort(effort: "low", model: "gpt-5-chat-latest") == nil)
        #expect(OpenAIAPI.reasoningEffort(effort: "low", model: "my-finetune") == nil)
        #expect(OpenAIAPI.reasoningEffort(effort: "", model: "gpt-6.2-astra") == nil)
    }

    @Test func geminiLevelsFollowTheThinkingGuide() {
        #expect(GeminiAPI.thinkingLevel(effort: "low", model: "gemini-4-carbon") == "low")
        #expect(GeminiAPI.thinkingLevel(effort: "xhigh", model: "gemini-4-carbon") == "high")
        #expect(GeminiAPI.thinkingLevel(effort: "max", model: "gemini-4-carbon") == "high")
        #expect(GeminiAPI.thinkingLevel(effort: "max", model: "gemini-4-neon") == "xhigh")
        #expect(GeminiAPI.thinkingLevel(effort: "xhigh", model: "gemini-4-hydrogen") == "xhigh")
        #expect(GeminiAPI.thinkingLevel(effort: "medium", model: "gemini-3.8-flash") == "medium")
        #expect(GeminiAPI.thinkingLevel(effort: "medium", model: "gemini-3-pro-preview") == "low")
    }

    @Test func geminiModelsWithoutThinkingLevelGetNothing() {
        #expect(GeminiAPI.thinkingLevel(effort: "low", model: "gemini-2.5-flash-lite") == nil)
        #expect(GeminiAPI.thinkingLevel(effort: "low", model: "gemini-3.1-flash-image") == nil)
        #expect(GeminiAPI.thinkingLevel(effort: "low", model: "learnlm-9") == nil)
        #expect(GeminiAPI.thinkingLevel(effort: "", model: "gemini-4-carbon") == nil)
    }
}

@Suite struct APIKeyLookupTests {
    private func config(_ change: (inout AppConfig) -> Void = { _ in }) -> AppConfig {
        var config = AppConfig.default
        change(&config)
        return config
    }

    private func keychain(_ items: [String: String]) -> (String) -> String? { { items[$0] } }

    @Test func eachProviderReadsOnlyItsOwnSources() {
        let env = ["ANTHROPIC_API_KEY": "env-a", "OPENAI_API_KEY": "env-o", "GEMINI_API_KEY": "env-g"]
        #expect(APIKeySource.resolve(for: .claude, environment: env, keychain: keychain([:]), config: config()) == "env-a")
        #expect(APIKeySource.resolve(for: .openai, environment: env, keychain: keychain([:]), config: config()) == "env-o")
        #expect(APIKeySource.resolve(for: .gemini, environment: env, keychain: keychain([:]), config: config()) == "env-g")

        let items = ["anthropic-api-key": "kc-a", "openai-api-key": "kc-o", "gemini-api-key": "kc-g"]
        #expect(APIKeySource.resolve(for: .openai, environment: [:], keychain: keychain(items), config: config()) == "kc-o")
        #expect(APIKeySource.resolve(for: .gemini, environment: [:], keychain: keychain(items), config: config()) == "kc-g")

        let files = config { $0.apiKey = "file-a"; $0.openaiApiKey = "file-o"; $0.geminiApiKey = "file-g" }
        #expect(APIKeySource.resolve(for: .claude, environment: [:], keychain: keychain([:]), config: files) == "file-a")
        #expect(APIKeySource.resolve(for: .openai, environment: [:], keychain: keychain([:]), config: files) == "file-o")
        #expect(APIKeySource.resolve(for: .gemini, environment: [:], keychain: keychain([:]), config: files) == "file-g")
    }

    @Test func anotherProvidersKeyIsNeverUsed() {
        let files = config { $0.apiKey = "file-a" }
        let env = ["ANTHROPIC_API_KEY": "env-a"]
        #expect(APIKeySource.resolve(for: .openai, environment: env, keychain: keychain(["anthropic-api-key": "kc-a"]),
                                     config: files) == nil)
        #expect(APIKeySource.resolve(for: .gemini, environment: env, keychain: keychain(["anthropic-api-key": "kc-a"]),
                                     config: files) == nil)
    }

    @Test func orderIsEnvironmentThenKeychainThenFile() {
        let files = config { $0.geminiApiKey = "file-g" }
        let items = ["gemini-api-key": "kc-g"]
        #expect(APIKeySource.resolve(for: .gemini, environment: ["GEMINI_API_KEY": "env-g"], keychain: keychain(items),
                                     config: files) == "env-g")
        #expect(APIKeySource.resolve(for: .gemini, environment: [:], keychain: keychain(items), config: files) == "kc-g")
        #expect(APIKeySource.resolve(for: .gemini, environment: ["GEMINI_API_KEY": " "], keychain: keychain(["gemini-api-key": ""]),
                                     config: files) == "file-g")
    }

    @Test func geminiAlsoReadsGoogleApiKeyAfterGeminiApiKey() {
        #expect(APIKeySource.resolve(for: .gemini, environment: ["GOOGLE_API_KEY": "google"], keychain: keychain([:]),
                                     config: config()) == "google")
        #expect(APIKeySource.resolve(for: .gemini, environment: ["GOOGLE_API_KEY": "google", "GEMINI_API_KEY": "gemini"],
                                     keychain: keychain([:]), config: config()) == "gemini")
    }
}

@Suite struct ProviderRequestTests {
    private let image = Data([0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02])

    private func json(_ request: URLRequest) throws -> NSDictionary {
        let data = try #require(request.httpBody)
        return try #require(try JSONSerialization.jsonObject(with: data) as? NSDictionary)
    }

    private func config(_ provider: Provider, _ change: (inout AppConfig) -> Void = { _ in }) -> AppConfig {
        var config = AppConfig.default
        config.provider = provider
        change(&config)
        return config.sanitized()
    }

    @Test func openAIRequest() throws {
        let request = try OpenAIAPI.makeRequest(imageJPEG: image, config: config(.openai), apiKey: "sk-test")
        #expect(request.url?.absoluteString == "https://api.openai.com/v1/responses")
        #expect(request.httpMethod == "POST")
        #expect(request.value(forHTTPHeaderField: "authorization") == "Bearer sk-test")
        #expect(request.value(forHTTPHeaderField: "content-type") == "application/json")
        #expect(request.value(forHTTPHeaderField: "accept") == "text/event-stream")
        #expect(request.value(forHTTPHeaderField: "x-api-key") == nil)
        #expect(request.allHTTPHeaderFields?.count == 3)
        let expected: NSDictionary = [
            "model": "gpt-6.2-astra",
            "instructions": ClaudeAPI.systemPrompt,
            "input": [[
                "role": "user",
                "content": [
                    ["type": "input_image", "image_url": "data:image/jpeg;base64,/9j/4AEC", "detail": "auto"],
                    ["type": "input_text", "text": AppConfig.defaultPrompt],
                ],
            ]],
            "max_output_tokens": 16_000,
            "reasoning": ["effort": "low"],
            "store": false,
            "stream": true,
        ]
        #expect(try json(request) == expected)
    }

    @Test func openAIRequestWithoutEffortOrForAModelWithoutReasoning() throws {
        let noEffort = try json(OpenAIAPI.makeRequest(imageJPEG: image, config: config(.openai) { $0.effort = "" }, apiKey: "k"))
        #expect(noEffort["reasoning"] == nil)
        let gpt4o = try json(OpenAIAPI.makeRequest(imageJPEG: image, config: config(.openai) { $0.model = "gpt-4o" }, apiKey: "k"))
        #expect(gpt4o["model"] as? String == "gpt-4o")
        #expect(gpt4o["reasoning"] == nil)
        let max = try json(OpenAIAPI.makeRequest(imageJPEG: image, config: config(.openai) { $0.effort = "max" }, apiKey: "k"))
        #expect((max["reasoning"] as? NSDictionary)?["effort"] as? String == "max")
    }

    @Test func openAIRequestUsesTheProvidersModelEvenForAnUnsanitizedConfig() throws {
        var raw = AppConfig.default
        raw.provider = .openai
        #expect(try json(OpenAIAPI.makeRequest(imageJPEG: image, config: raw, apiKey: "k"))["model"] as? String == "gpt-6.2-astra")
    }

    @Test func geminiRequest() throws {
        let request = try GeminiAPI.makeRequest(imageJPEG: image, config: config(.gemini), apiKey: "g-test")
        #expect(request.url?.absoluteString
            == "https://generativelanguage.googleapis.com/v1beta/models/gemini-4-carbon:streamGenerateContent?alt=sse")
        #expect(request.httpMethod == "POST")
        #expect(request.value(forHTTPHeaderField: "x-goog-api-key") == "g-test")
        #expect(request.value(forHTTPHeaderField: "content-type") == "application/json")
        #expect(request.value(forHTTPHeaderField: "accept") == "text/event-stream")
        #expect(request.value(forHTTPHeaderField: "authorization") == nil)
        #expect(request.allHTTPHeaderFields?.count == 3)
        let expected: NSDictionary = [
            "systemInstruction": ["parts": [["text": ClaudeAPI.systemPrompt]]],
            "contents": [[
                "role": "user",
                "parts": [
                    ["inlineData": ["mimeType": "image/jpeg", "data": "/9j/4AEC"]],
                    ["text": AppConfig.defaultPrompt],
                ],
            ]],
            "generationConfig": [
                "maxOutputTokens": 16_000,
                "thinkingConfig": ["thinkingLevel": "low"],
            ],
        ]
        #expect(try json(request) == expected)
    }

    @Test func geminiRequestWithoutThinkingLevel() throws {
        let noEffort = try json(GeminiAPI.makeRequest(imageJPEG: image, config: config(.gemini) { $0.effort = "" }, apiKey: "k"))
        #expect(noEffort["generationConfig"] as? NSDictionary == ["maxOutputTokens": 16_000])
        let old = try GeminiAPI.makeRequest(imageJPEG: image, config: config(.gemini) { $0.model = "gemini-2.5-flash-lite" },
                                            apiKey: "k")
        #expect(old.url?.path == "/v1beta/models/gemini-2.5-flash-lite:streamGenerateContent")
        #expect(try json(old)["generationConfig"] as? NSDictionary == ["maxOutputTokens": 16_000])
    }

    @Test func geminiModelIdIsAPathSegment() {
        #expect(GeminiAPI.endpoint(model: "models/gemini-4-neon").absoluteString
            == "https://generativelanguage.googleapis.com/v1beta/models/gemini-4-neon:streamGenerateContent?alt=sse")
        #expect(GeminiAPI.endpoint(model: "my model/x").absoluteString
            == "https://generativelanguage.googleapis.com/v1beta/models/my%20model%2Fx:streamGenerateContent?alt=sse")
    }

    @Test func eachProviderPicksItsOwnWireFormat() {
        #expect(ObjectIdentifier(Provider.claude.api) == ObjectIdentifier(ClaudeAPI.self))
        #expect(ObjectIdentifier(Provider.openai.api) == ObjectIdentifier(OpenAIAPI.self))
        #expect(ObjectIdentifier(Provider.gemini.api) == ObjectIdentifier(GeminiAPI.self))
    }
}

@Suite struct OpenAIStreamDecoderTests {
    /// A normal answer, shaped like the examples in OpenAI's streaming-events reference.
    static let normal = [
        "event: response.created",
        #"data: {"type":"response.created","response":{"id":"resp_1","object":"response","created_at":1741487325,"status":"in_progress","error":null,"incomplete_details":null,"model":"gpt-6.2-astra","output":[]},"sequence_number":0}"#,
        "",
        "event: response.in_progress",
        #"data: {"type":"response.in_progress","response":{"id":"resp_1","object":"response","status":"in_progress","model":"gpt-6.2-astra","output":[]},"sequence_number":1}"#,
        "",
        "event: response.output_item.added",
        #"data: {"type":"response.output_item.added","output_index":0,"item":{"id":"rs_1","type":"reasoning","summary":[]},"sequence_number":2}"#,
        "",
        "event: response.output_text.delta",
        #"data: {"type":"response.output_text.delta","item_id":"msg_1","output_index":1,"content_index":0,"delta":"Merhaba","sequence_number":5,"logprobs":[]}"#,
        "",
        "event: response.output_text.delta",
        #"data: {"type":"response.output_text.delta","item_id":"msg_1","output_index":1,"content_index":0,"delta":" dünya","sequence_number":6,"logprobs":[]}"#,
        "",
        "event: response.output_text.done",
        #"data: {"type":"response.output_text.done","item_id":"msg_1","output_index":1,"content_index":0,"text":"Merhaba dünya","sequence_number":7,"logprobs":[]}"#,
        "",
        "event: response.completed",
        #"data: {"type":"response.completed","response":{"id":"resp_1","object":"response","status":"completed","error":null,"incomplete_details":null,"model":"gpt-6.2-astra","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"output_text","text":"Merhaba dünya","annotations":[]}],"status":"completed"}]},"sequence_number":8}"#,
        "",
    ]

    private func run(_ lines: [String]) -> (events: [StreamEvent], outcome: StreamOutcome) {
        let events = decode(OpenAIStreamDecoder(), lines)
        var accumulator = StreamAccumulator()
        events.forEach { accumulator.apply($0) }
        return (events, accumulator.outcome)
    }

    @Test func normalAnswer() {
        let result = run(Self.normal)
        #expect(result.events == [.model("gpt-6.2-astra"), .textDelta("Merhaba"), .textDelta(" dünya"), .finished(.normal)])
        #expect(result.outcome == .completed(text: "Merhaba dünya", truncated: false))
    }

    @Test func truncatedAtTheTokenLimit() {
        let lines = Array(Self.normal.prefix(16)) + [
            #"data: {"type":"response.incomplete","response":{"id":"resp_1","object":"response","status":"incomplete","error":null,"incomplete_details":{"reason":"max_output_tokens"},"model":"gpt-6.2-astra","output":[]},"sequence_number":9}"#,
        ]
        #expect(run(lines).outcome == .completed(text: "Merhaba dünya", truncated: true))
    }

    @Test func modelRefusal() {
        let lines = [
            Self.normal[1],
            #"data: {"type":"response.refusal.delta","item_id":"msg_1","output_index":0,"content_index":0,"delta":"I can't help","sequence_number":3}"#,
            #"data: {"type":"response.refusal.done","item_id":"msg_1","output_index":0,"content_index":0,"refusal":"I can't help with that.","sequence_number":4}"#,
            #"data: {"type":"response.completed","response":{"id":"resp_1","status":"completed","model":"gpt-6.2-astra","output":[{"id":"msg_1","type":"message","role":"assistant","content":[{"type":"refusal","refusal":"I can't help with that."}]}]},"sequence_number":5}"#,
        ]
        let result = run(lines)
        #expect(result.events == [.model("gpt-6.2-astra"), .finished(.refused(category: nil))])
        #expect(result.outcome == .refused(category: nil))
    }

    @Test func refusalSeenOnlyInTheCompletedResponse() {
        let completed = #"data: {"type":"response.completed","response":{"status":"completed","model":"gpt-6.2-astra","output":[{"type":"message","content":[{"type":"refusal","refusal":"No."}]}]}}"#
        #expect(run([completed]).outcome == .refused(category: nil))
    }

    @Test func contentFilterIsARefusal() {
        let line = #"data: {"type":"response.incomplete","response":{"status":"incomplete","incomplete_details":{"reason":"content_filter"},"model":"gpt-6.2-astra","output":[]}}"#
        #expect(run([line]).outcome == .refused(category: "content_filter"))
    }

    @Test func failedResponse() {
        let line = #"data: {"type":"response.failed","response":{"id":"resp_123","object":"response","status":"failed","error":{"code":"server_error","message":"The model failed to generate a response."},"incomplete_details":null,"model":"gpt-6.2-astra","output":[]},"sequence_number":1}"#
        #expect(run([line]).events == [.error(type: "server_error", message: "The model failed to generate a response.")])
    }

    @Test func midStreamErrorEvent() {
        let lines = Array(Self.normal.prefix(11)) + [
            "event: error",
            #"data: {"type":"error","code":"ERR_SOMETHING","message":"Something went wrong","param":null,"sequence_number":1}"#,
        ]
        #expect(run(lines).outcome == .failed(.stream(type: "ERR_SOMETHING", message: "Something went wrong"), partialText: "Merhaba"))
        let nested = #"data: {"error":{"type":"server_error","code":null,"message":"Internal error"}}"#
        #expect(run([nested]).events == [.error(type: "server_error", message: "Internal error")])
    }

    @Test func streamThatEndsEarlyIsIncomplete() {
        #expect(run(Array(Self.normal.prefix(14))).outcome == .incomplete(partialText: "Merhaba dünya"))
    }

    @Test func doneSentinelAndGarbageAreIgnored() {
        #expect(run(["data: [DONE]", "data: {broken", ": keep-alive", #"data: {"type":"response.output_text.delta","delta":5}"#]).events.isEmpty)
    }
}

@Suite struct GeminiStreamDecoderTests {
    /// A normal answer, shaped like `GenerateContentResponse` in the API reference.
    static let normal = [
        #"data: {"candidates": [{"content": {"parts": [{"text": "Merhaba"}],"role": "model"},"index": 0}],"usageMetadata": {"promptTokenCount": 1290,"candidatesTokenCount": 2,"totalTokenCount": 1300},"modelVersion": "gemini-4-carbon","responseId": "r1"}"#,
        "",
        #"data: {"candidates": [{"content": {"parts": [{"text": " dünya"}],"role": "model"},"finishReason": "STOP","index": 0}],"usageMetadata": {"promptTokenCount": 1290,"candidatesTokenCount": 4,"totalTokenCount": 1310,"thoughtsTokenCount": 16},"modelVersion": "gemini-4-carbon","responseId": "r1"}"#,
        "",
    ]

    private func run(_ lines: [String]) -> (events: [StreamEvent], outcome: StreamOutcome) {
        let events = decode(GeminiStreamDecoder(), lines)
        var accumulator = StreamAccumulator()
        events.forEach { accumulator.apply($0) }
        return (events, accumulator.outcome)
    }

    @Test func normalAnswer() {
        let result = run(Self.normal)
        #expect(result.events == [.model("gemini-4-carbon"), .textDelta("Merhaba"), .textDelta(" dünya"), .finished(.normal)])
        #expect(result.outcome == .completed(text: "Merhaba dünya", truncated: false))
    }

    @Test func thoughtPartsAreSkipped() {
        let line = #"data: {"candidates": [{"content": {"parts": [{"text": "düşünüyorum", "thought": true}, {"text": "yanıt"}],"role": "model"},"index": 0}],"modelVersion": "gemini-4-carbon"}"#
        #expect(run([line]).events == [.model("gemini-4-carbon"), .textDelta("yanıt")])
    }

    @Test func truncatedAtTheTokenLimit() {
        let line = #"data: {"candidates": [{"content": {"parts": [{"text": "uzun"}],"role": "model"},"finishReason": "MAX_TOKENS","index": 0}],"modelVersion": "gemini-4-carbon"}"#
        #expect(run([line]).outcome == .completed(text: "uzun", truncated: true))
    }

    @Test func blockedPrompt() {
        let line = #"data: {"promptFeedback": {"blockReason": "SAFETY","safetyRatings": [{"category": "HARM_CATEGORY_DANGEROUS_CONTENT","probability": "HIGH"}]},"usageMetadata": {"promptTokenCount": 1290,"totalTokenCount": 1290},"modelVersion": "gemini-4-carbon"}"#
        let result = run([line])
        #expect(result.events == [.model("gemini-4-carbon"), .finished(.refused(category: "SAFETY"))])
        #expect(result.outcome == .refused(category: "SAFETY"))
    }

    @Test func blockedAnswerHidesPartialText() {
        let lines = [
            Self.normal[0],
            #"data: {"candidates": [{"finishReason": "PROHIBITED_CONTENT","index": 0,"safetyRatings": []}],"modelVersion": "gemini-4-carbon"}"#,
        ]
        #expect(run(lines).outcome == .refused(category: "PROHIBITED_CONTENT"))
    }

    @Test func otherFinishReasonsAreErrors() {
        let line = #"data: {"candidates": [{"content": {"parts": [{"text": "a"}]},"finishReason": "MALFORMED_RESPONSE","finishMessage": "Bozuk yanıt","index": 0}]}"#
        #expect(run([line]).outcome == .failed(.stream(type: "MALFORMED_RESPONSE", message: "Bozuk yanıt"), partialText: "a"))
    }

    @Test func midStreamErrorChunk() {
        let lines = [Self.normal[0], #"data: {"error": {"code": 503,"message": "The model is overloaded. Please try again later.","status": "UNAVAILABLE"}}"#]
        let outcome = run(lines).outcome
        #expect(outcome == .failed(.stream(type: "UNAVAILABLE", message: "The model is overloaded. Please try again later."),
                                   partialText: "Merhaba"))
        #expect(run([#"data: {"error": {"code": 500,"message": "x"}}"#]).events == [.error(type: "500", message: "x")])
    }

    @Test func streamThatEndsEarlyIsIncomplete() {
        #expect(run([Self.normal[0]]).outcome == .incomplete(partialText: "Merhaba"))
    }

    @Test func garbageIsIgnored() {
        #expect(run(["data: {broken", "", ": x", #"data: {"candidates": "nope"}"#]).events.isEmpty)
    }
}
