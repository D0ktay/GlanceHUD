using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GlanceCore;

/// <summary>
/// Wire-level details of the Gemini API call (<c>models/{model}:streamGenerateContent?alt=sse</c>), copied from
/// the macOS app's GeminiAPI.swift. Built from Google's generateContent documentation and the API discovery
/// document, not yet tried against the live service. Keep the two in step.
/// </summary>
public static class GeminiApi
{
    public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/models/";

    /// <summary>
    /// <c>thinkingLevel</c> values each model family accepts, most specific prefix first (Gemini thinking guide).
    /// Models not listed (image models, Gemini 2.5 which rejects <c>thinkingLevel</c>, custom ids) get no
    /// <c>thinkingConfig</c> at all.
    /// </summary>
    internal static readonly (string Prefix, string[] Levels)[] ThinkingLevels =
    [
        ("gemini-4-neon", ["low", "medium", "high", "xhigh"]),
        ("gemini-4-hydrogen", ["low", "medium", "high", "xhigh"]),
        ("gemini-4-", ["low", "medium", "high"]),
        ("gemini-3-pro", ["low", "high"]),
        ("gemini-3", ["low", "medium", "high"]),
    ];

    /// <summary><c>generationConfig.thinkingConfig.thinkingLevel</c> for this model and user effort, or null to leave it out.</summary>
    public static string? ThinkingLevel(string effort, string model)
    {
        var id = model.ToLowerInvariant();
        if (id.Contains("image", StringComparison.Ordinal)) return null;
        foreach (var (prefix, levels) in ThinkingLevels)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal)) return EffortScale.Clamp(effort, levels);
        }
        return null;
    }

    public static Uri Endpoint(string model)
    {
        var id = model.StartsWith("models/", StringComparison.Ordinal) ? model["models/".Length..] : model;
        return new Uri(BaseUrl + Uri.EscapeDataString(id) + ":streamGenerateContent?alt=sse");
    }

    public static byte[] BuildBody(ReadOnlySpan<byte> imageJpeg, AppConfig config)
    {
        var model = Provider.Gemini.ResolvedModel(config.Model);
        var level = ThinkingLevel(config.Effort, model);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteStartObject("systemInstruction");
            w.WriteStartArray("parts");
            w.WriteStartObject();
            w.WriteString("text", ClaudeApi.SystemPrompt);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartArray("contents");
            w.WriteStartObject();
            w.WriteString("role", "user");
            w.WriteStartArray("parts");
            w.WriteStartObject();
            w.WriteStartObject("inlineData");
            w.WriteString("mimeType", "image/jpeg");
            w.WriteString("data", Convert.ToBase64String(imageJpeg));
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteStartObject();
            w.WriteString("text", config.Prompt);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteStartObject("generationConfig");
            w.WriteNumber("maxOutputTokens", config.MaxTokens);
            if (level is not null)
            {
                w.WriteStartObject("thinkingConfig");
                w.WriteString("thinkingLevel", level);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    public static HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey)
    {
        var content = new ByteArrayContent(BuildBody(imageJpeg, config));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var model = Provider.Gemini.ResolvedModel(config.Model);
        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(model)) { Content = content };
        request.Headers.TryAddWithoutValidation("accept", "text/event-stream");
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        return request;
    }
}

internal sealed class GeminiChatApi : IChatApi
{
    public static readonly GeminiChatApi Instance = new();

    public HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey) =>
        GeminiApi.MakeRequest(imageJpeg, config, apiKey);

    public IStreamDecoder NewDecoder() => new GeminiStreamDecoder();
}

/// <summary>
/// Reads the <c>alt=sse</c> stream: each <c>data:</c> line is a whole <c>GenerateContentResponse</c>. The terminal
/// signal is a candidate's <c>finishReason</c> (or a prompt <c>blockReason</c>); an <c>{"error": …}</c> chunk is a
/// mid-stream error.
/// </summary>
public sealed class GeminiStreamDecoder : IStreamDecoder
{
    /// <summary>Finish reasons that mean a safety or policy system withheld the answer.</summary>
    internal static readonly HashSet<string> RefusalReasons = new(StringComparer.Ordinal)
    {
        "SAFETY", "RECITATION", "BLOCKLIST", "PROHIBITED_CONTENT", "SPII",
        "IMAGE_SAFETY", "IMAGE_PROHIBITED_CONTENT", "IMAGE_RECITATION", "ESCALATION",
    };

    private string? _model;

    public IReadOnlyList<StreamEvent> Decode(string line)
    {
        if (Sse.Object(line) is not { } chunk) return [];
        if (JsonRead.Obj(chunk, "error") is { } error)
        {
            var code = error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number ? c.GetRawText() : null;
            return [new StreamEvent.Error(JsonRead.Str(error, "status") ?? code ?? "error", JsonRead.Str(error, "message") ?? "")];
        }

        var events = new List<StreamEvent>();
        if (JsonRead.Str(chunk, "modelVersion") is { Length: > 0 } name && name != _model)
        {
            _model = name;
            events.Add(new StreamEvent.Model(name));
        }
        if (JsonRead.Str(JsonRead.Obj(chunk, "promptFeedback"), "blockReason") is { Length: > 0 } blocked
            && blocked != "BLOCK_REASON_UNSPECIFIED")
        {
            events.Add(new StreamEvent.Finished(new StreamFinish.Refused(blocked)));
            return events;
        }
        var candidate = JsonRead.Objs(chunk, "candidates").Cast<JsonElement?>().FirstOrDefault();
        if (candidate is null) return events;
        foreach (var part in JsonRead.Objs(JsonRead.Obj(candidate, "content"), "parts"))
        {
            if (JsonRead.IsTrue(part, "thought")) continue;
            if (JsonRead.Str(part, "text") is { Length: > 0 } text) events.Add(new StreamEvent.TextDelta(text));
        }
        if (JsonRead.Str(candidate, "finishReason") is { Length: > 0 } reason && reason != "FINISH_REASON_UNSPECIFIED")
            events.Add(FinishEvent(reason, JsonRead.Str(candidate, "finishMessage")));
        return events;
    }

    internal static StreamEvent FinishEvent(string reason, string? message) => reason switch
    {
        "STOP" => new StreamEvent.Finished(new StreamFinish.Normal()),
        // CONTINUATION: the per-request output cap was hit (only above 65,536 tokens).
        "MAX_TOKENS" or "CONTINUATION" => new StreamEvent.Finished(new StreamFinish.Truncated()),
        _ when RefusalReasons.Contains(reason) => new StreamEvent.Finished(new StreamFinish.Refused(reason)),
        _ => new StreamEvent.Error(reason, message ?? ""),
    };
}
