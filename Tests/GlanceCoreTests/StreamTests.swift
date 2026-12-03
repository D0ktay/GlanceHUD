import Foundation
import Testing
@testable import GlanceCore

/// Feeds `lines` through one decoder, as a single response would.
func decode<D: StreamDecoder>(_ decoder: D, _ lines: [String]) -> [StreamEvent] {
    var decoder = decoder
    return lines.flatMap { decoder.events(fromLine: $0) }
}

/// The events of each line on its own, through a fresh decoder.
func decodeLine<D: StreamDecoder>(_ decoder: D, _ line: String) -> [StreamEvent] {
    decode(decoder, [line])
}

@Suite struct ClaudeStreamDecoderTests {
    private func parse(_ line: String) -> [StreamEvent] { decodeLine(ClaudeStreamDecoder(), line) }

    @Test func messageStartCarriesModel() {
        let line = #"data: {"type":"message_start","message":{"id":"msg_1","type":"message","model":"claude-opus-5-5","content":[]}}"#
        #expect(parse(line) == [.model("claude-opus-5-5")])
    }

    @Test func textDeltaWithAndWithoutSpaceAfterColon() {
        #expect(parse(#"data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Merhaba"}}"#)
            == [.textDelta("Merhaba")])
        #expect(parse(#"data:{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"x"}}"#)
            == [.textDelta("x")])
    }

    @Test func thinkingAndSignatureDeltasAreIgnored() {
        #expect(parse(#"data: {"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":""}}"#).isEmpty)
        #expect(parse(#"data: {"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"abc"}}"#).isEmpty)
        #expect(parse(#"data: {"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}"#).isEmpty)
    }

    @Test func emptyTextBlockStartIsIgnored() {
        #expect(parse(#"data: {"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}"#).isEmpty)
    }

    @Test func fallbackBlockSwitchesTheModel() {
        let line = #"data: {"type":"content_block_start","index":0,"content_block":{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-4-8"}}}"#
        #expect(parse(line) == [.model("claude-opus-4-8")])
    }

    @Test func stopReasonDecidesTheFinishAtMessageStop() {
        let endTurn = #"data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":12}}"#
        let maxTokens = #"data: {"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null}}"#
        let stop = #"data: {"type":"message_stop"}"#
        // The delta alone is not terminal: without message_stop the stream is incomplete.
        #expect(parse(endTurn).isEmpty)
        #expect(decode(ClaudeStreamDecoder(), [endTurn, stop]) == [.finished(.normal)])
        #expect(decode(ClaudeStreamDecoder(), [maxTokens, stop]) == [.finished(.truncated)])
        #expect(parse(stop) == [.finished(.normal)])
    }

    @Test func refusalIsFinalAsSoonAsItIsAnnounced() {
        let refusal = #"data: {"type":"message_delta","delta":{"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber"}}}"#
        #expect(parse(refusal) == [.finished(.refused(category: "cyber"))])
        #expect(decode(ClaudeStreamDecoder(), [refusal, #"data: {"type":"message_stop"}"#])
            == [.finished(.refused(category: "cyber")), .finished(.refused(category: "cyber"))])
    }

    @Test func errorEvent() {
        #expect(parse(#"data: {"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"#)
            == [.error(type: "overloaded_error", message: "Overloaded")])
    }

    @Test func nonDataLinesPingsAndGarbageGiveNothing() {
        #expect(parse("event: content_block_delta").isEmpty)
        #expect(parse("").isEmpty)
        #expect(parse(": comment").isEmpty)
        #expect(parse(#"data: {"type": "ping"}"#).isEmpty)
        #expect(parse("data: {broken").isEmpty)
    }

    @Test func aMistypedKnownFieldMakesTheLineUnreadable() {
        #expect(parse(#"data: {"type":"message_start","message":{"model":5}}"#).isEmpty)
        #expect(parse(#"data: {"type":"message_stop","delta":"x"}"#).isEmpty)
        #expect(parse(#"data: {"message":{"model":"m"}}"#).isEmpty)
    }
}

@Suite struct StreamAccumulatorTests {
    private func run(_ events: [StreamEvent]) -> StreamAccumulator {
        var accumulator = StreamAccumulator()
        events.forEach { accumulator.apply($0) }
        return accumulator
    }

    @Test func normalCompletionJoinsTextAndTrims() {
        let accumulator = run([.model("claude-opus-5-5"), .textDelta("Mer"), .textDelta("haba\n"), .finished(.normal)])
        #expect(accumulator.text == "Merhaba\n")
        #expect(accumulator.model == "claude-opus-5-5")
        #expect(accumulator.outcome == .completed(text: "Merhaba", truncated: false))
    }

    @Test func truncationIsMarked() {
        #expect(run([.textDelta("uzun"), .finished(.truncated)]).outcome == .completed(text: "uzun", truncated: true))
    }

    @Test func refusalHidesPartialText() {
        #expect(run([.textDelta("yarım"), .finished(.refused(category: "bio"))]).outcome == .refused(category: "bio"))
    }

    @Test func aRefusalIsNotUndoneByALaterFinish() {
        #expect(run([.finished(.refused(category: "bio")), .finished(.normal)]).outcome == .refused(category: "bio"))
    }

    @Test func aLaterModelReplacesTheEarlierOne() {
        let accumulator = run([.model("claude-opus-5-5"), .textDelta("Başlangıç "), .model("claude-opus-4-8"),
                               .textDelta("devamı"), .finished(.normal)])
        #expect(accumulator.model == "claude-opus-4-8")
        #expect(accumulator.outcome == .completed(text: "Başlangıç devamı", truncated: false))
    }

    @Test func errorEventFails() {
        let outcome = run([.textDelta("a"), .error(type: "overloaded_error", message: "Overloaded")]).outcome
        #expect(outcome == .failed(.stream(type: "overloaded_error", message: "Overloaded"), partialText: "a"))
    }

    @Test func missingTerminalEventIsIncomplete() {
        #expect(run([.textDelta("a")]).outcome == .incomplete(partialText: "a"))
    }
}

@Suite struct GlanceErrorTests {
    @Test func parsesClaudeErrorBody() {
        let body = Data(#"{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"#.utf8)
        #expect(GlanceError.fromHTTP(status: 401, body: body)
            == .http(status: 401, type: "authentication_error", message: "invalid x-api-key"))
        #expect(GlanceError.fromHTTP(status: 502, body: Data("<html>".utf8)) == .http(status: 502, type: nil, message: nil))
    }

    @Test func parsesOpenAIErrorBody() {
        let body = Data(#"{"error":{"message":"Incorrect API key provided: sk-abc.","type":"invalid_request_error","param":null,"code":"invalid_api_key"}}"#.utf8)
        #expect(GlanceError.fromHTTP(status: 401, body: body)
            == .http(status: 401, type: "invalid_request_error", message: "Incorrect API key provided: sk-abc."))
        let codeOnly = Data(#"{"error":{"message":"m","param":null,"code":"rate_limit_exceeded"}}"#.utf8)
        #expect(GlanceError.fromHTTP(status: 429, body: codeOnly) == .http(status: 429, type: "rate_limit_exceeded", message: "m"))
    }

    @Test func parsesGeminiErrorBody() {
        // The example from the Gemini "API errors" page.
        let invalidKey = Data("""
            {"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT",
            "details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com",
            "metadata":{"service":"generativelanguage.googleapis.com"}},
            {"@type":"type.googleapis.com/google.rpc.LocalizedMessage","locale":"en-US","message":"API key not valid. Please pass a valid API key."}]}}
            """.utf8)
        let error = GlanceError.fromHTTP(status: 400, body: invalidKey)
        #expect(error == .http(status: 400, type: "API_KEY_INVALID", message: "API key not valid. Please pass a valid API key."))
        #expect(error.userMessage(for: .gemini).hasPrefix("Gemini API anahtarı geçersiz (400)."))

        let busy = Data(#"{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}"#.utf8)
        let busyError = GlanceError.fromHTTP(status: 503, body: busy)
        #expect(busyError == .http(status: 503, type: "UNAVAILABLE", message: "The model is overloaded."))
        #expect(busyError.userMessage(for: .gemini).hasPrefix("Gemini şu an çok yoğun (503)."))
    }

    @Test func aMistypedTypeOrMessageDropsBoth() {
        let body = Data(#"{"error":{"type":5,"message":"x"}}"#.utf8)
        #expect(GlanceError.fromHTTP(status: 400, body: body) == .http(status: 400, type: nil, message: nil))
    }

    @Test func statusCodesGetSpecificTurkishMessages() {
        #expect(GlanceError.http(status: 401, type: nil, message: nil).userMessage(for: .claude).contains("API anahtarı geçersiz"))
        #expect(GlanceError.http(status: 404, type: nil, message: nil).userMessage(for: .claude).contains("\"model\""))
        #expect(GlanceError.http(status: 429, type: nil, message: nil).userMessage(for: .claude).contains("429"))
        #expect(GlanceError.http(status: 529, type: nil, message: nil).userMessage(for: .claude).contains("yoğun"))
        // A 503 without Gemini's status stays a plain server error.
        #expect(GlanceError.http(status: 503, type: nil, message: nil).userMessage(for: .claude).hasPrefix("Sunucu hatası (503)."))
        let withDetail = GlanceError.http(status: 400, type: "invalid_request_error", message: "bad field").userMessage(for: .claude)
        #expect(withDetail.contains("invalid_request_error: bad field"))
    }

    @Test func messagesNameTheActiveProvider() {
        let invalid = GlanceError.http(status: 401, type: nil, message: nil)
        #expect(invalid.userMessage(for: .claude).hasPrefix("Claude API anahtarı geçersiz (401)."))
        #expect(invalid.userMessage(for: .openai).hasPrefix("ChatGPT API anahtarı geçersiz (401)."))
        #expect(GlanceError.http(status: 529, type: nil, message: nil).userMessage(for: .claude).hasPrefix("Claude şu an çok yoğun (529)."))
        #expect(GlanceError.stream(type: "overloaded_error", message: "").userMessage(for: .claude)
            == "Claude şu an çok yoğun. Biraz sonra yeniden deneyin.")
        #expect(GlanceError.stream(type: "UNAVAILABLE", message: "").userMessage(for: .gemini)
            == "Gemini şu an çok yoğun. Biraz sonra yeniden deneyin.")
        #expect(GlanceError.stream(type: "server_error", message: "boom").userMessage(for: .openai)
            == "Yanıt sırasında hata (server_error): boom")
        #expect(UIText.refused(category: "SAFETY", provider: .gemini).hasPrefix("Gemini bu isteği yanıtlamadı"))
        #expect(UIText.refused(category: nil, provider: .openai).hasPrefix("ChatGPT bu isteği yanıtlamadı"))
    }

    @Test func missingKeyMessageGivesTheProvidersKeychainCommand() {
        #expect(GlanceError.missingAPIKey.userMessage(for: .claude) == """
            Claude API anahtarı bulunamadı. Anahtar Zinciri'ne eklemek için Terminal'de:
            security add-generic-password -s GlanceHUD -a anthropic-api-key -w
            (ya da ayar dosyasına "apiKey" alanını yazın)
            """)
        #expect(GlanceError.missingAPIKey.userMessage(for: .openai).contains("-a openai-api-key -w"))
        #expect(GlanceError.missingAPIKey.userMessage(for: .openai).contains("\"openaiApiKey\""))
        #expect(GlanceError.missingAPIKey.userMessage(for: .gemini).hasPrefix("Gemini API anahtarı bulunamadı."))
        #expect(GlanceError.missingAPIKey.userMessage(for: .gemini).contains("-a gemini-api-key -w"))
        #expect(GlanceError.missingAPIKey.userMessage(for: .gemini).contains("\"geminiApiKey\""))
    }

    @Test func cancellationIsNormalised() {
        #expect(GlanceError.wrap(URLError(.cancelled)) is CancellationError)
        #expect(GlanceError.wrap(CancellationError()) is CancellationError)
        let offline = GlanceError.wrap(URLError(.notConnectedToInternet)) as? GlanceError
        #expect(offline?.userMessage(for: .claude) == "İnternet bağlantısı yok ya da koptu.")
        #expect(GlanceError.wrap(GlanceError.missingAPIKey) as? GlanceError == .missingAPIKey)
    }
}
