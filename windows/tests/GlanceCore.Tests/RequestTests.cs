using System.Net.Http;
using System.Text.Json;
using GlanceCore;

namespace GlanceCore.Tests;

public class RequestTests
{
    private static readonly byte[] Image = [0xFF, 0xD8, 0xFF, 0xE0, 0x01, 0x02];

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;

    private static JsonElement Body(HttpRequestMessage request)
    {
        var bytes = request.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        return JsonDocument.Parse(bytes).RootElement.Clone();
    }

    private static bool Has(JsonElement obj, string name) => obj.TryGetProperty(name, out _);

    [Fact]
    public void TargetsMessagesEndpointWithRequiredHeaders()
    {
        using var request = ClaudeApi.MakeRequest(Image, AppConfig.Default, "sk-test");
        Assert.Equal("https://api.anthropic.com/v1/messages", request.RequestUri!.AbsoluteUri);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("sk-test", Header(request, "x-api-key"));
        Assert.Equal("2026-10-21", Header(request, "anthropic-version"));
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.ToString());
        Assert.Equal("text/event-stream", Header(request, "accept"));
        Assert.Equal("server-side-fallback-2026-07-01", Header(request, "anthropic-beta"));
    }

    [Fact]
    public void BodyStreamsWithEffortAndDefaultFallback()
    {
        using var request = ClaudeApi.MakeRequest(Image, AppConfig.Default, "k");
        var json = Body(request);
        Assert.Equal("claude-opus-5-5", json.GetProperty("model").GetString());
        Assert.Equal(16_000, json.GetProperty("max_tokens").GetInt32());
        Assert.True(json.GetProperty("stream").GetBoolean());
        Assert.Equal("default", json.GetProperty("fallbacks").GetString());
        Assert.Equal("low", json.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal(ClaudeApi.SystemPrompt, json.GetProperty("system").GetString());
        // Thinking stays at the model default (adaptive); disabling it is a 400 on Opus 5.5.
        Assert.False(Has(json, "thinking"));
        Assert.False(Has(json, "temperature"));
    }

    [Fact]
    public void ImageComesBeforeThePromptAsBase64Jpeg()
    {
        using var request = ClaudeApi.MakeRequest(Image, AppConfig.Default, "k");
        var json = Body(request);
        var messages = json.GetProperty("messages");
        Assert.Equal(1, messages.GetArrayLength());
        Assert.Equal("user", messages[0].GetProperty("role").GetString());
        var content = messages[0].GetProperty("content");
        Assert.Equal(2, content.GetArrayLength());
        Assert.Equal("image", content[0].GetProperty("type").GetString());
        var source = content[0].GetProperty("source");
        Assert.Equal("base64", source.GetProperty("type").GetString());
        Assert.Equal("image/jpeg", source.GetProperty("media_type").GetString());
        var encoded = source.GetProperty("data").GetString()!;
        Assert.Equal(Image, Convert.FromBase64String(encoded));
        Assert.DoesNotContain("\n", encoded);
        Assert.Equal("text", content[1].GetProperty("type").GetString());
        Assert.Equal(AppConfig.DefaultPrompt, content[1].GetProperty("text").GetString());
        Assert.False(Has(content[0], "text"));
        Assert.False(Has(content[1], "source"));
    }

    [Fact]
    public void FallbackIsOmittedForModelsWithoutIt()
    {
        using var request = ClaudeApi.MakeRequest(Image, AppConfig.Default with { Model = "claude-haiku-4-5" }, "k");
        Assert.Null(Header(request, "anthropic-beta"));
        Assert.False(Has(Body(request), "fallbacks"));
    }

    [Fact]
    public void EmptyEffortOmitsOutputConfig()
    {
        using var request = ClaudeApi.MakeRequest(Image, AppConfig.Default with { Effort = "" }, "k");
        Assert.False(Has(Body(request), "output_config"));
    }

    [Fact]
    public void FallbackSupportByModel()
    {
        Assert.True(ClaudeApi.SupportsServerFallback("claude-opus-5-5"));
        Assert.True(ClaudeApi.SupportsServerFallback("claude-opus-5"));
        Assert.True(ClaudeApi.SupportsServerFallback("claude-fable-5-1"));
        Assert.True(ClaudeApi.SupportsServerFallback("claude-sonnet-5-5"));
        Assert.False(ClaudeApi.SupportsServerFallback("claude-haiku-5-5"));
        Assert.False(ClaudeApi.SupportsServerFallback("claude-sonnet-4-6"));
    }

    [Fact]
    public void SystemPromptMatchesTheMacAppWordForWord()
    {
        Assert.Equal(
            "You are a screen assistant. The user pressed a hotkey to send you a screenshot of their main display, and your reply is shown in a small floating overlay in a monospace font that cannot be scrolled. Work out what on the screen they most likely want help with and answer it directly. Write plain text only: no Markdown headings, bold, tables or code fences; use simple \"-\" lists, and put code on plain lines. Keep it short, usually under 120 words, unless the task needs more (for example code). Reply in the same language as the user's instruction.",
            ClaudeApi.SystemPrompt);
    }
}
