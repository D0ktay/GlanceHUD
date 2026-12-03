import Foundation

/// What the HUD needs from any provider's stream. Each provider's `StreamDecoder` produces these; reasoning
/// output, pings and bookkeeping events are dropped there.
public enum StreamEvent: Equatable, Sendable {
    /// The model that is answering. A later one replaces an earlier one (Claude's server-side fallback: text
    /// already received stays valid, the fallback model continues from it).
    case model(String)
    case textDelta(String)
    /// The provider's terminal signal. A stream that ends without one is incomplete.
    case finished(StreamFinish)
    case error(type: String, message: String)
}

public enum StreamFinish: Equatable, Sendable {
    case normal
    /// Stopped at the output-token limit.
    case truncated
    /// A safety system declined. Partial text must not be shown.
    case refused(category: String?)
}

/// Server-sent events framing shared by all three providers: every event carries its whole JSON payload on one
/// `data:` line, so the other lines (`event:`, comments, blanks) carry nothing the decoders need.
enum SSE {
    static func data(fromLine line: some StringProtocol) -> Substring? {
        guard line.hasPrefix("data:") else { return nil }
        return Substring(line.dropFirst(5).drop(while: { $0 == " " }))
    }

    /// The payload as a JSON object, or nil (not a data line, `[DONE]`, not JSON, not an object).
    static func object(fromLine line: some StringProtocol) -> [String: Any]? {
        guard let payload = data(fromLine: line) else { return nil }
        return (try? JSONSerialization.jsonObject(with: Data(payload.utf8))) as? [String: Any]
    }
}

/// Lenient readers for the OpenAI and Gemini decoders: a missing or wrongly typed field is nil.
extension Dictionary where Key == String, Value == Any {
    func string(_ key: String) -> String? { self[key] as? String }
    func object(_ key: String) -> [String: Any]? { self[key] as? [String: Any] }
    func objects(_ key: String) -> [[String: Any]] { (self[key] as? [Any])?.compactMap { $0 as? [String: Any] } ?? [] }
    /// True only for a JSON `true` (JSONSerialization would also turn the number 1 into a Bool).
    func isTrue(_ key: String) -> Bool { (self[key] as AnyObject) === kCFBooleanTrue }
}
