using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace GlanceCore;

/// <summary>
/// Wire-level details of the OpenAI Responses API call (<c>POST /v1/responses</c>, streamed), copied from the
/// macOS app's OpenAIAPI.swift. Built from OpenAI's API reference and OpenAPI spec, not yet tried against the live
/// service. Keep the two in step.
/// </summary>
public static class OpenAIApi
{
    public static readonly Uri Endpoint = new("https://api.openai.com/v1/responses");

    /// <summary>
    /// Effort levels each model family accepts in <c>reasoning.effort</c>, most specific prefix first. The GPT-6
    /// models (6.2 Astra and Sol, 6.1 Terra, 6 Luna) take <c>low</c> … <c>max</c>; for older reasoning models only
    /// the levels every one of them has are sent. Models not listed (GPT-4o, GPT-4.1, chat models, custom ids) get
    /// no <c>reasoning</c> field at all.
    /// </summary>
    internal static readonly (string Prefix, string[] Levels)[] EffortLevels =
    [
        ("gpt-6", ["low", "medium", "high", "xhigh", "max"]),
        ("gpt-5", ["low", "medium", "high"]),
        ("o3", ["low", "medium", "high"]),
        ("o4", ["low", "medium", "high"]),
    ];

    /// <summary><c>reasoning.effort</c> for this model and user effort, or null to leave <c>reasoning</c> out.</summary>
    public static string? ReasoningEffort(string effort, string model)
    {
        var id = model.ToLowerInvariant();
        // gpt-5-chat-latest and friends are not reasoning-configurable.
        if (id.Contains("chat", StringComparison.Ordinal)) return null;
        foreach (var (prefix, levels) in EffortLevels)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal)) return EffortScale.Clamp(effort, levels);
        }
        return null;
    }

    public static byte[] BuildBody(ReadOnlySpan<byte> imageJpeg, AppConfig config)
    {
        var model = Provider.OpenAI.ResolvedModel(config.Model);
        var effort = ReasoningEffort(config.Effort, model);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("model", model);
            w.WriteString("instructions", ClaudeApi.SystemPrompt);
            w.WriteStartArray("input");
            w.WriteStartObject();
            w.WriteString("role", "user");
            w.WriteStartArray("content");

            w.WriteStartObject();
            w.WriteString("type", "input_image");
            w.WriteString("image_url", "data:image/jpeg;base64," + Convert.ToBase64String(imageJpeg));
            // Required by the schema; "auto" is its documented default.
            w.WriteString("detail", "auto");
            w.WriteEndObject();

            w.WriteStartObject();
            w.WriteString("type", "input_text");
            w.WriteString("text", config.Prompt);
            w.WriteEndObject();

            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteNumber("max_output_tokens", config.MaxTokens);
            if (effort is not null)
            {
                w.WriteStartObject("reasoning");
                w.WriteString("effort", effort);
                w.WriteEndObject();
            }
            // Screenshots are not kept on OpenAI's side for later retrieval (the default would store them).
            w.WriteBoolean("store", false);
            w.WriteBoolean("stream", true);
            w.WriteEndObject();
        }
        return buffer.ToArray();
    }

    public static HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey)
    {
        var content = new ByteArrayContent(BuildBody(imageJpeg, config));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        var request = new HttpRequestMessage(HttpMethod.Post, Endpoint) { Content = content };
        request.Headers.TryAddWithoutValidation("accept", "text/event-stream");
        request.Headers.TryAddWithoutValidation("authorization", "Bearer " + apiKey);
        return request;
    }
}

internal sealed class OpenAIChatApi : IChatApi
{
    public static readonly OpenAIChatApi Instance = new();

    public HttpRequestMessage MakeRequest(ReadOnlySpan<byte> imageJpeg, AppConfig config, string apiKey) =>
        OpenAIApi.MakeRequest(imageJpeg, config, apiKey);

    public IStreamDecoder NewDecoder() => new OpenAIStreamDecoder();
}

/// <summary>
/// Reads the Responses API event stream. Terminal events: <c>response.completed</c>, <c>response.incomplete</c>
/// (<c>max_output_tokens</c> → truncated, <c>content_filter</c> → refused), <c>response.failed</c> and <c>error</c>.
/// A model refusal arrives as a <c>refusal</c> content part instead of <c>output_text</c>.
/// </summary>
public sealed class OpenAIStreamDecoder : IStreamDecoder
{
    private string? _model;
    private bool _sawRefusal;

    public IReadOnlyList<StreamEvent> Decode(string line)
    {
        if (Sse.Object(line) is not { } e) return [];
        switch (JsonRead.Str(e, "type"))
        {
            case "response.created":
            case "response.in_progress":
                return ModelEvent(JsonRead.Obj(e, "response"));
            case "response.output_text.delta":
                return JsonRead.Str(e, "delta") is { Length: > 0 } delta ? [new StreamEvent.TextDelta(delta)] : [];
            case "response.refusal.delta":
            case "response.refusal.done":
                _sawRefusal = true;
                return [];
            case "response.completed":
            {
                var response = JsonRead.Obj(e, "response");
                if (ContainsRefusal(response)) _sawRefusal = true;
                StreamFinish finish = _sawRefusal ? new StreamFinish.Refused(null) : new StreamFinish.Normal();
                return [.. ModelEvent(response), new StreamEvent.Finished(finish)];
            }
            case "response.incomplete":
            {
                var response = JsonRead.Obj(e, "response");
                StreamFinish finish = JsonRead.Str(JsonRead.Obj(response, "incomplete_details"), "reason") == "content_filter"
                    ? new StreamFinish.Refused("content_filter")
                    : new StreamFinish.Truncated();
                return [.. ModelEvent(response), new StreamEvent.Finished(finish)];
            }
            case "response.failed":
            {
                var error = JsonRead.Obj(JsonRead.Obj(e, "response"), "error");
                return [new StreamEvent.Error(JsonRead.Str(error, "code") ?? "response_failed", JsonRead.Str(error, "message") ?? "")];
            }
            case "error":
            {
                // The documented shape has code and message at the top level; the SDK also accepts a nested error.
                var nested = JsonRead.Obj(e, "error");
                var type = JsonRead.Str(e, "code") ?? JsonRead.Str(nested, "code") ?? JsonRead.Str(nested, "type") ?? "error";
                return [new StreamEvent.Error(type, JsonRead.Str(e, "message") ?? JsonRead.Str(nested, "message") ?? "")];
            }
            case null:
            {
                if (JsonRead.Obj(e, "error") is not { } error) return [];
                var type = JsonRead.Str(error, "code") ?? JsonRead.Str(error, "type") ?? "error";
                return [new StreamEvent.Error(type, JsonRead.Str(error, "message") ?? "")];
            }
            default:
                return [];
        }
    }

    private List<StreamEvent> ModelEvent(JsonElement? response)
    {
        if (JsonRead.Str(response, "model") is not { Length: > 0 } name || name == _model) return [];
        _model = name;
        return [new StreamEvent.Model(name)];
    }

    private static bool ContainsRefusal(JsonElement? response) =>
        JsonRead.Objs(response, "output").Any(item =>
            JsonRead.Objs(item, "content").Any(part => JsonRead.Str(part, "type") == "refusal"));
}
