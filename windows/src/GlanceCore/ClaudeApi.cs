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

    /// <summary>The Swift request's <c>timeoutInterval</c>: the longest wait for the response or for more of it.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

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
