using System.Net.Http;

namespace GlanceCore;

/// <summary>
/// Which company's API answers; the counterpart of Provider.swift. Chosen with the <c>provider</c> config field;
/// everything provider-specific (wire format, default model, effort mapping, key lookup, names in messages) hangs
/// off this value through <see cref="ProviderInfo"/>.
/// </summary>
public enum Provider
{
    Claude,
    OpenAI,
    Gemini,
}

public static class ProviderInfo
{
    public static IReadOnlyList<Provider> All { get; } = [Provider.Claude, Provider.OpenAI, Provider.Gemini];

    /// <summary>
    /// The config value, read case-insensitively and with a few familiar aliases; null for anything else.
    /// ToLowerInvariant: with a Turkish culture ToLower() would turn "GEMINI" into "gemını".
    /// </summary>
    public static Provider? Parse(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        "claude" or "anthropic" => Provider.Claude,
        "openai" or "chatgpt" or "gpt" => Provider.OpenAI,
        "gemini" or "google" => Provider.Gemini,
        _ => null,
    };

    /// <summary>The name written to the config file (and accepted by <c>--set-provider</c>).</summary>
    public static string Id(this Provider provider) => provider switch
    {
        Provider.OpenAI => "openai",
        Provider.Gemini => "gemini",
        _ => "claude",
    };

    /// <summary>How the provider is named in user-facing text.</summary>
    public static string DisplayName(this Provider provider) => provider switch
    {
        Provider.OpenAI => "ChatGPT",
        Provider.Gemini => "Gemini",
        _ => "Claude",
    };

    /// <summary>Used when <c>model</c> is empty or names another provider's model.</summary>
    public static string DefaultModel(this Provider provider) => provider switch
    {
        Provider.OpenAI => "gpt-6.2-astra",
        Provider.Gemini => "gemini-4-carbon",
        _ => "claude-opus-5-5",
    };

    /// <summary>Model ids that clearly belong to this provider start with one of these (compared lowercased).</summary>
    internal static string[] ModelPrefixes(this Provider provider) => provider switch
    {
        Provider.OpenAI => ["gpt-", "chatgpt-", "codex-", "o1", "o3", "o4"],
        Provider.Gemini => ["gemini-", "gemma-", "models/gemini-"],
        _ => ["claude-"],
    };

    public static bool Owns(this Provider provider, string model)
    {
        var id = model.Trim().ToLowerInvariant();
        return provider.ModelPrefixes().Any(prefix => id.StartsWith(prefix, StringComparison.Ordinal));
    }

    /// <summary>
    /// The model to request: the configured one, unless it is empty or clearly another provider's, in which case
    /// this provider's default. An id no provider claims (a custom or future model) is passed through.
    /// </summary>
    public static string ResolvedModel(this Provider provider, string model)
    {
        model = model.Trim();
        if (model.Length == 0) return provider.DefaultModel();
        if (provider.Owns(model)) return model;
        var foreign = All.Any(other => other != provider && other.Owns(model));
        return foreign ? provider.DefaultModel() : model;
    }

    // --- API key lookup ---

    /// <summary>Checked in this order before Credential Manager.</summary>
    public static string[] EnvironmentVariables(this Provider provider) => provider switch
    {
        Provider.OpenAI => ["OPENAI_API_KEY"],
        Provider.Gemini => ["GEMINI_API_KEY", "GOOGLE_API_KEY"],
        _ => ["ANTHROPIC_API_KEY"],
    };

    /// <summary>Generic credential target name, as in <c>cmdkey /generic:GlanceHUD-OpenAI</c>.</summary>
    public static string CredentialTarget(this Provider provider) => provider switch
    {
        Provider.OpenAI => "GlanceHUD-OpenAI",
        Provider.Gemini => "GlanceHUD-Gemini",
        _ => "GlanceHUD",
    };

    /// <summary>The user name the instructions suggest (the macOS Keychain account); only informative.</summary>
    public static string CredentialUser(this Provider provider) => provider switch
    {
        Provider.OpenAI => "openai-api-key",
        Provider.Gemini => "gemini-api-key",
        _ => "anthropic-api-key",
    };

    /// <summary>The config-file field holding this provider's key, the last resort.</summary>
    public static string ConfigKeyField(this Provider provider) => provider switch
    {
        Provider.OpenAI => "openaiApiKey",
        Provider.Gemini => "geminiApiKey",
        _ => "apiKey",
    };

    internal static string? ConfigKey(this Provider provider, AppConfig config) => provider switch
    {
        Provider.OpenAI => config.OpenAIApiKey,
        Provider.Gemini => config.GeminiApiKey,
        _ => config.ApiKey,
    };

    // --- Wire format ---

    /// <summary>Builds the request and reads the stream for this provider.</summary>
    public static IChatApi Api(this Provider provider) => provider switch
    {
        Provider.OpenAI => OpenAIChatApi.Instance,
        Provider.Gemini => GeminiChatApi.Instance,
        _ => ClaudeChatApi.Instance,
    };
}

/// <summary>One provider's wire format: the HTTP request for a screenshot, and a decoder for the streamed reply.</summary>
public interface IChatApi
{
    HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey);

    /// <summary>A fresh decoder for one response; it may keep state between lines.</summary>
    IStreamDecoder NewDecoder();
}

/// <summary>Turns a provider's streamed response, one line at a time, into provider-neutral <see cref="StreamEvent"/>s.</summary>
public interface IStreamDecoder
{
    IReadOnlyList<StreamEvent> Decode(string line);
}

/// <summary>The one user-facing effort scale (<c>low</c> … <c>max</c>) and how it is fitted to what a model accepts.</summary>
public static class EffortScale
{
    public static IReadOnlyList<string> Levels { get; } = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>
    /// <paramref name="effort"/> moved down to the highest level in <paramref name="supported"/> that does not exceed
    /// it (so <c>max</c> becomes the model's highest); the lowest supported level if all are higher. Null for an
    /// empty or unknown effort.
    /// </summary>
    public static string? Clamp(string effort, IReadOnlyList<string> supported)
    {
        var wanted = IndexOf(effort);
        if (wanted < 0) return null;
        var indexed = supported.Select(IndexOf).Where(i => i >= 0).Order().ToList();
        if (indexed.Count == 0) return null;
        var fitting = indexed.Where(i => i <= wanted).ToList();
        return Levels[fitting.Count > 0 ? fitting[^1] : indexed[0]];
    }

    private static int IndexOf(string level)
    {
        for (var i = 0; i < Levels.Count; i++)
        {
            if (Levels[i] == level) return i;
        }
        return -1;
    }
}
