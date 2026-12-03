import CoreGraphics
import Foundation
import Testing
@testable import GlanceCore

/// One real API request per provider through the app's own request/stream code, using a generated image (no
/// screen content). Off by default because each costs a fraction of a cent; a provider's test runs only when its
/// key is in the environment:
///   GLANCE_LIVE_TEST=1 ANTHROPIC_API_KEY=... swift test --filter LiveAPITests
///   GLANCE_LIVE_TEST=1 OPENAI_API_KEY=...    swift test --filter LiveAPITests
///   GLANCE_LIVE_TEST=1 GEMINI_API_KEY=...    swift test --filter LiveAPITests
@Suite(
    .enabled(if: ProcessInfo.processInfo.environment["GLANCE_LIVE_TEST"] == "1"),
    .timeLimit(.minutes(2))
)
struct LiveAPITests {
    private static func key(for provider: Provider) -> String? {
        let environment = ProcessInfo.processInfo.environment
        return provider.environmentVariables.lazy.compactMap { environment[$0] }.first { !$0.isEmpty }
    }

    @Test(.enabled(if: key(for: .claude) != nil)) func claudeStreamsAnAnswer() async throws {
        try await ask(.claude)
    }

    @Test(.enabled(if: key(for: .openai) != nil)) func openAIStreamsAnAnswer() async throws {
        try await ask(.openai)
    }

    @Test(.enabled(if: key(for: .gemini) != nil)) func geminiStreamsAnAnswer() async throws {
        try await ask(.gemini)
    }

    private func ask(_ provider: Provider) async throws {
        let apiKey = try #require(Self.key(for: provider))
        let context = try #require(CGContext(data: nil, width: 64, height: 64, bitsPerComponent: 8, bytesPerRow: 0,
                                             space: CGColorSpaceCreateDeviceRGB(),
                                             bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
        context.setFillColor(CGColor(red: 0.9, green: 0.05, blue: 0.05, alpha: 1))
        context.fill(CGRect(x: 0, y: 0, width: 64, height: 64))
        let jpeg = try JPEGEncoder.encode(try #require(context.makeImage()), quality: 0.85)

        var config = AppConfig.default
        config.provider = provider
        config.prompt = "Bu görüntü ne renk? Tek kelimeyle yanıtla."
        config = config.sanitized()

        var accumulator = StreamAccumulator()
        for try await event in APIClient().stream(imageJPEG: jpeg, config: config, apiKey: apiKey) {
            accumulator.apply(event)
        }
        print("LIVE \(provider.rawValue) model=\(accumulator.model ?? "?") outcome=\(accumulator.outcome)")
        guard case .completed(let text, _) = accumulator.outcome else {
            Issue.record("unexpected outcome: \(accumulator.outcome)")
            return
        }
        #expect(text.lowercased().contains("kırmızı"))
    }
}
