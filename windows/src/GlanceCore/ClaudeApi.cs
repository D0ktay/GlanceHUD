using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GlanceCore;

/// <summary>
/// Wire-level details of the Claude Messages API call, copied from the macOS app's ClaudeAPI.swift
/// (raw HTTP, no SDK). Keep the two in step.
/// </summary>
public static class ClaudeApi
{
    public static readonly Uri Endpoint = new("https://api.anthropic.com/v1/messages");
    public const string ApiVersion = "2026-10-21";
    /// <summary>
    /// Gates <c>fallbacks: "default"</c>: after a safety-classifier decline the API retries on a recommended model
    /// inside the same call instead of returning the refusal.
    /// </summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    public const string SystemPrompt =
        "You are a screen assistant. The user pressed a hotkey to send you a screenshot of their main display, " +
        "and your reply is shown in a small floating overlay in a monospace font that cannot be scrolled. " +
        "Work out what on the screen they most likely want help with and answer it directly. " +
        "Write plain text only: no Markdown headings, bold, tables or code fences; use simple \"-\" lists, " +
        "and put code on plain lines. Keep it short, usually under 120 words, unless the task needs more " +
        "(for example code). Reply in the same language as the user's instruction.";

    /// <summary>Models that accept <c>fallbacks: "default"</c>; other models would reject the parameter.</summary>
    internal static readonly string[] FallbackModelPrefixes =
        ["claude-opus-5", "claude-fable-5", "claude-mythos-5", "claude-sonnet-5-5"];

    public static bool SupportsServerFallback(string model) =>
        FallbackModelPrefixes.Any(prefix => model.StartsWith(prefix, StringComparison.Ordinal));

    /// <summary>
    /// The request body: snake_case keys, and fields the Swift encoder would leave out as nil
    /// (<c>output_config</c> without an effort, <c>fallbacks</c> for other models) are not written at all.
    /// </summary>
    public static byte[] BuildBody(ReadOnlySpan<byte> imageJpeg, AppConfig config)
    {
        var fallback = SupportsServerFallback(config.Model);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("model", config.Model);
            w.WriteNumber("max_tokens", config.MaxTokens);
            w.WriteBoolean("stream", true);
            w.WriteString("system", SystemPrompt);
            if (config.Effort.Length > 0)
            {
                w.WriteStartObject("output_config");
                w.WriteString("effort", config.Effort);
                w.WriteEndObject();
            }
            if (fallback) w.WriteString("fallbacks", "default");
            w.WriteStartArray("messages");
            w.WriteStartObject();
            w.WriteString("role", "user");
            w.WriteStartArray("content");

            w.WriteStartObject();
            w.WriteString("type", "image");
            w.WriteStartObject("source");
            w.WriteString("type", "base64");
            w.WriteString("media_type", "image/jpeg");
            w.WriteString("data", Convert.ToBase64String(imageJpeg));
            w.WriteEndObject();
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "text");
            w.WriteString("text", config.Prompt);
            w.WriteEndObject();

            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    public static HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey)
    {
        var content = new ByteArrayContent(BuildBody(imageJpeg, config));
        // Exactly "application/json", as the Swift client sends it (StringContent would append a charset).
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = content };
        request.Headers.TryAddWithoutValidation("accept", "text/event-stream");
        request.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        request.Headers.TryAddWithoutValidation("anthropic-version", ApiVersion);
        if (SupportsServerFallback(config.Model))
            request.Headers.TryAddWithoutValidation("anthropic-beta", FallbackBeta);
        return request;
    }
}

internal sealed class ClaudeChatApi : IChatApi
{
    public static readonly ClaudeChatApi Instance = new();

    public HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey) =>
        ClaudeApi.MakeRequest(imageJpeg, config, apiKey);

    public IStreamDecoder NewDecoder() => new ClaudeStreamDecoder();
}

/// <summary>
/// Reads the Messages API event stream. The stop reason arrives in <c>message_delta</c>; <c>message_stop</c> is
/// the terminal event. A refusal counts as soon as it is announced, even if <c>message_stop</c> never follows.
/// </summary>
public sealed class ClaudeStreamDecoder : IStreamDecoder
{
    private string? _stopReason;
    private string? _refusalCategory;

    public IReadOnlyList<StreamEvent> Decode(string line)
    {
        if (Sse.Data(line) is not { } payload) return [];
        RawEvent raw;
        try
        {
            raw = RawEvent.Parse(payload);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            return [];
        }

        switch (raw.Type)
        {
            case "message_start":
                return raw.MessageModel is { } model ? [new StreamEvent.Model(model)] : [];
            case "content_block_start":
                switch (raw.BlockType)
                {
                    case "fallback":
                        // A server-side fallback took over after a safety decline; the new model continues the text.
                        return raw.BlockToModel is { } to ? [new StreamEvent.Model(to)] : [];
                    case "text":
                        return string.IsNullOrEmpty(raw.BlockText) ? [] : [new StreamEvent.TextDelta(raw.BlockText)];
                    default:
                        return [];
                }
            case "content_block_delta":
                if (raw.DeltaType != "text_delta" || raw.DeltaText is null) return [];
                return [new StreamEvent.TextDelta(raw.DeltaText)];
            case "message_delta":
                if (raw.DeltaStopReason is { } reason) _stopReason = reason;
                if ((raw.DeltaStopCategory ?? raw.StopCategory) is { } category) _refusalCategory = category;
                return _stopReason == "refusal" ? [new StreamEvent.Finished(Finish)] : [];
            case "message_stop":
                return [new StreamEvent.Finished(Finish)];
            case "error":
                return [new StreamEvent.Error(raw.ErrorType ?? "unknown_error", raw.ErrorMessage ?? "")];
            default:
                return [];
        }
    }

    private StreamFinish Finish => _stopReason switch
    {
        "refusal" => new StreamFinish.Refused(_refusalCategory),
        "max_tokens" => new StreamFinish.Truncated(),
        _ => new StreamFinish.Normal(),
    };

    /// <summary>
    /// The event fields the decoder reads. Like the Swift Decodable it mirrors, every known field is checked on
    /// every event: a field present with the wrong JSON type makes the whole line unreadable.
    /// Unknown fields are ignored; missing or null ones are null.
    /// </summary>
    private sealed record RawEvent(
        string Type,
        string? MessageModel,
        string? BlockType, string? BlockText, string? BlockFromModel, string? BlockToModel,
        string? DeltaType, string? DeltaText, string? DeltaStopReason, string? DeltaStopCategory,
        string? StopCategory,
        string? ErrorType, string? ErrorMessage)
    {
        public static RawEvent Parse(string json)
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("not an object");
            var type = Str(root, "type") ?? throw new InvalidDataException("missing type");

            var message = Obj(root, "message");
            var block = Obj(root, "content_block");
            var delta = Obj(root, "delta");
            var stopDetails = Obj(root, "stop_details");
            var error = Obj(root, "error");
            var deltaStopDetails = delta is { } d ? Obj(d, "stop_details") : null;

            return new RawEvent(
                type,
                message is { } m ? Str(m, "model") : null,
                block is { } b1 ? Str(b1, "type") : null,
                block is { } b2 ? Str(b2, "text") : null,
                block is { } b3 && Obj(b3, "from") is { } from ? Str(from, "model") : null,
                block is { } b4 && Obj(b4, "to") is { } to ? Str(to, "model") : null,
                delta is { } d1 ? Str(d1, "type") : null,
                delta is { } d2 ? Str(d2, "text") : null,
                delta is { } d3 ? Str(d3, "stop_reason") : null,
                deltaStopDetails is { } ds ? Str(ds, "category") : null,
                stopDetails is { } sd ? Str(sd, "category") : null,
                error is { } e1 ? Str(e1, "type") : null,
                error is { } e2 ? Str(e2, "message") : null);
        }

        private static JsonElement? Obj(JsonElement parent, string name)
        {
            if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException($"{name} is not an object");
            return value;
        }

        private static string? Str(JsonElement parent, string name)
        {
            if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException($"{name} is not a string");
            return value.GetString();
        }
    }
}
