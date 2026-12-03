using System.Text.Json;

namespace GlanceCore;

/// <summary>The parts of the Messages API event stream the HUD cares about. Thinking blocks and pings are dropped.</summary>
public abstract record StreamEvent
{
    private protected StreamEvent() { }

    public sealed record MessageStart(string? Model) : StreamEvent;
    public sealed record TextDelta(string Text) : StreamEvent;
    /// <summary>
    /// A server-side fallback took over after a safety decline. Already-received text stays valid:
    /// the fallback model continues from it.
    /// </summary>
    public sealed record Fallback(string? FromModel, string? ToModel) : StreamEvent;
    public sealed record MessageDelta(string? StopReason, string? RefusalCategory) : StreamEvent;
    public sealed record MessageStop : StreamEvent;
    public sealed record Error(string Type, string Message) : StreamEvent;
}

public static class SseParser
{
    /// <summary>
    /// Parses one line of the event stream. Each Anthropic event carries its whole JSON payload on a single
    /// <c>data:</c> line (the <c>event:</c> line repeats the JSON <c>type</c>), so every other line returns null.
    /// </summary>
    public static StreamEvent? EventFromLine(string line)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) return null;
        var payload = line[5..].TrimStart(' ');
        RawEvent raw;
        try
        {
            raw = RawEvent.Parse(payload);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException)
        {
            return null;
        }

        switch (raw.Type)
        {
            case "message_start":
                return new StreamEvent.MessageStart(raw.MessageModel);
            case "content_block_start":
                switch (raw.BlockType)
                {
                    case "fallback":
                        return new StreamEvent.Fallback(raw.BlockFromModel, raw.BlockToModel);
                    case "text":
                        return string.IsNullOrEmpty(raw.BlockText) ? null : new StreamEvent.TextDelta(raw.BlockText);
                    default:
                        return null;
                }
            case "content_block_delta":
                if (raw.DeltaType != "text_delta" || raw.DeltaText is null) return null;
                return new StreamEvent.TextDelta(raw.DeltaText);
            case "message_delta":
                return new StreamEvent.MessageDelta(raw.DeltaStopReason, raw.DeltaStopCategory ?? raw.StopCategory);
            case "message_stop":
                return new StreamEvent.MessageStop();
            case "error":
                return new StreamEvent.Error(raw.ErrorType ?? "unknown_error", raw.ErrorMessage ?? "");
            default:
                return null;
        }
    }

    /// <summary>
    /// The event fields the parser reads. Like the Swift Decodable it mirrors, every known field is checked on
    /// every event: a field present with the wrong JSON type makes the whole line unreadable (null).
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
