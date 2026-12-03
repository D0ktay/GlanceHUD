import Foundation

/// Which company's API answers. Chosen with the `provider` config field; everything provider-specific
/// (wire format, default model, effort mapping, key lookup, names in messages) hangs off this value.
public enum Provider: String, CaseIterable, Codable, Sendable {
    case claude, openai, gemini

    /// The config value, read case-insensitively and with a few familiar aliases; nil for anything else.
    public static func parse(_ raw: String) -> Provider? {
        switch raw.trimmed.lowercased() {
        case "claude", "anthropic": return .claude
        case "openai", "chatgpt", "gpt": return .openai
        case "gemini", "google": return .gemini
        default: return nil
        }
    }

    /// How the provider is named in user-facing text.
    public var displayName: String {
        switch self {
        case .claude: return "Claude"
        case .openai: return "ChatGPT"
        case .gemini: return "Gemini"
        }
    }

    /// Used when `model` is empty or names another provider's model.
    public var defaultModel: String {
        switch self {
        case .claude: return "claude-opus-5-5"
        case .openai: return "gpt-6.2-astra"
        case .gemini: return "gemini-4-carbon"
        }
    }

    /// Model ids that clearly belong to this provider start with one of these (compared lowercased).
    var modelPrefixes: [String] {
        switch self {
        case .claude: return ["claude-"]
        case .openai: return ["gpt-", "chatgpt-", "codex-", "o1", "o3", "o4"]
        case .gemini: return ["gemini-", "gemma-", "models/gemini-"]
        }
    }

    public func owns(model: String) -> Bool {
        let id = model.trimmed.lowercased()
        return modelPrefixes.contains { id.hasPrefix($0) }
    }

    /// The model to request: the configured one, unless it is empty or clearly another provider's, in which case
    /// this provider's default. An id no provider claims (a custom or future model) is passed through.
    public func resolvedModel(_ model: String) -> String {
        let model = model.trimmed
        if model.isEmpty { return defaultModel }
        if owns(model: model) { return model }
        let foreign = Provider.allCases.contains { $0 != self && $0.owns(model: model) }
        return foreign ? defaultModel : model
    }

    // MARK: API key lookup

    /// Checked in this order before the Keychain.
    public var environmentVariables: [String] {
        switch self {
        case .claude: return ["ANTHROPIC_API_KEY"]
        case .openai: return ["OPENAI_API_KEY"]
        case .gemini: return ["GEMINI_API_KEY", "GOOGLE_API_KEY"]
        }
    }

    /// Generic-password account under the Keychain service `GlanceHUD`.
    public var keychainAccount: String {
        switch self {
        case .claude: return "anthropic-api-key"
        case .openai: return "openai-api-key"
        case .gemini: return "gemini-api-key"
        }
    }

    /// The config-file field holding this provider's key, the last resort.
    public var configKeyField: String {
        switch self {
        case .claude: return "apiKey"
        case .openai: return "openaiApiKey"
        case .gemini: return "geminiApiKey"
        }
    }

    func configKey(in config: AppConfig) -> String? {
        switch self {
        case .claude: return config.apiKey
        case .openai: return config.openaiApiKey
        case .gemini: return config.geminiApiKey
        }
    }

    // MARK: Wire format

    /// Builds the request and reads the stream for this provider.
    public var api: any ChatAPI.Type {
        switch self {
        case .claude: return ClaudeAPI.self
        case .openai: return OpenAIAPI.self
        case .gemini: return GeminiAPI.self
        }
    }
}

/// One provider's wire format: the HTTP request for a screenshot, and a decoder for the streamed reply.
public protocol ChatAPI {
    static func makeRequest(imageJPEG: Data, config: AppConfig, apiKey: String) throws -> URLRequest
    /// A fresh decoder for one response; it may keep state between lines.
    static func makeDecoder() -> any StreamDecoder
}

/// Turns a provider's streamed response, one line at a time, into provider-neutral `StreamEvent`s.
public protocol StreamDecoder {
    mutating func events(fromLine line: String) -> [StreamEvent]
}

/// The one user-facing effort scale (`low` … `max`) and how it is fitted to what a model accepts.
public enum EffortScale {
    public static let levels = ["low", "medium", "high", "xhigh", "max"]

    /// `effort` moved down to the highest level in `supported` that does not exceed it (so `max` becomes the
    /// model's highest); the lowest supported level if all are higher. nil for an empty or unknown effort.
    public static func clamp(_ effort: String, to supported: [String]) -> String? {
        guard let wanted = levels.firstIndex(of: effort) else { return nil }
        let indexed = supported.compactMap { levels.firstIndex(of: $0) }.sorted()
        guard let lowest = indexed.first else { return nil }
        return levels[indexed.last { $0 <= wanted } ?? lowest]
    }
}
