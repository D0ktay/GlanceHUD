using System.Text.Json;

namespace GlanceCore;

/// <summary>
/// What the HUD needs from any provider's stream. Each provider's <see cref="IStreamDecoder"/> produces these;
/// reasoning output, pings and bookkeeping events are dropped there.
/// </summary>
public abstract record StreamEvent
{
    private protected StreamEvent() { }

    /// <summary>
    /// The model that is answering. A later one replaces an earlier one (Claude's server-side fallback: text
    /// already received stays valid, the fallback model continues from it).
    /// </summary>
    public sealed record Model(string Name) : StreamEvent;
    public sealed record TextDelta(string Text) : StreamEvent;
    /// <summary>The provider's terminal signal. A stream that ends without one is incomplete.</summary>
    public sealed record Finished(StreamFinish Finish) : StreamEvent;
    public sealed record Error(string Type, string Message) : StreamEvent;
}

public abstract record StreamFinish
{
    private protected StreamFinish() { }

    public sealed record Normal : StreamFinish;
    /// <summary>Stopped at the output-token limit.</summary>
    public sealed record Truncated : StreamFinish;
    /// <summary>A safety system declined. Partial text must not be shown.</summary>
    public sealed record Refused(string? Category) : StreamFinish;
}

/// <summary>
/// Server-sent events framing shared by all three providers: every event carries its whole JSON payload on one
/// <c>data:</c> line, so the other lines (<c>event:</c>, comments, blanks) carry nothing the decoders need.
/// </summary>
internal static class Sse
{
    public static string? Data(string line) =>
        line.StartsWith("data:", StringComparison.Ordinal) ? line[5..].TrimStart(' ') : null;

    /// <summary>The payload as a JSON object, or null (not a data line, <c>[DONE]</c>, not JSON, not an object).</summary>
    public static JsonElement? Object(string line)
    {
        if (Data(line) is not { } payload) return null;
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>Lenient readers for the OpenAI and Gemini decoders and error bodies: a missing or wrongly typed field is null.</summary>
internal static class JsonRead
{
    public static string? Str(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    public static JsonElement? Obj(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v
            : null;

    public static IEnumerable<JsonElement> Objs(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object).ToList()
            : [];

    public static bool IsTrue(JsonElement? obj, string name) =>
        obj is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}
