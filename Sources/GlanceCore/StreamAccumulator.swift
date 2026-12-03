import Foundation

public enum StreamOutcome: Equatable, Sendable {
    case completed(text: String, truncated: Bool)
    /// A safety system declined (after any server-side fallback). Partial text must not be shown.
    case refused(category: String?)
    case failed(GlanceError, partialText: String)
    /// The connection ended without the provider's terminal event.
    case incomplete(partialText: String)
}

/// Folds stream events into the text shown so far and, at the end, an outcome.
public struct StreamAccumulator: Sendable {
    public private(set) var text = ""
    public private(set) var model: String?
    private var finish: StreamFinish?
    private var streamError: GlanceError?

    public init() {}

    public mutating func apply(_ event: StreamEvent) {
        switch event {
        case .model(let name):
            model = name
        case .textDelta(let delta):
            text += delta
        case .finished(let newFinish):
            // A refusal is final; a later terminal event does not turn it back into an answer.
            if case .refused = finish { return }
            finish = newFinish
        case .error(let type, let message):
            streamError = .stream(type: type, message: message)
        }
    }

    public var outcome: StreamOutcome {
        if let streamError { return .failed(streamError, partialText: text) }
        switch finish {
        case .refused(let category): return .refused(category: category)
        case nil: return .incomplete(partialText: text)
        case .normal: return .completed(text: text.trimmed, truncated: false)
        case .truncated: return .completed(text: text.trimmed, truncated: true)
        }
    }
}
