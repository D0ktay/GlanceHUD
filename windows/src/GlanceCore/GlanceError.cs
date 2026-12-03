using System.Globalization;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;

namespace GlanceCore;

/// <summary>How a transport failure is presented; the .NET stand-in for the URLError codes the Mac app checks.</summary>
public enum NetworkFailure
{
    /// <summary>Offline, DNS failure, or the connection dropped (URLError notConnectedToInternet / networkConnectionLost).</summary>
    NoConnection,
    /// <summary>No response within the time limit (URLError timedOut).</summary>
    TimedOut,
    /// <summary>Anything else; the message carries the system's description.</summary>
    Other,
}

/// <summary>
/// The app's own errors, as value-equal records. Thrown wrapped in <see cref="GlanceException"/>.
/// The Mac app's <c>screenPermissionDenied</c> has no Windows counterpart (no capture permission exists).
/// </summary>
public abstract record GlanceError
{
    private protected GlanceError() { }

    public sealed record MissingApiKey : GlanceError;
    public sealed record CaptureFailed(string Detail) : GlanceError;
    public sealed record Http(int Status, string? Type, string? Message) : GlanceError;
    public sealed record Network(NetworkFailure Kind, string Description) : GlanceError;
    public sealed record Stream(string Type, string Message) : GlanceError;

    /// <summary>Error type given to a Gemini 400 whose details say the key itself is invalid.</summary>
    public const string InvalidKeyType = "API_KEY_INVALID";

    /// <summary>
    /// Parses an API error body. All three providers wrap the error in <c>{"error": {...}}</c>:
    /// Claude <c>{"type":"error","error":{"type":"authentication_error","message":"..."}}</c>;
    /// OpenAI <c>{"error":{"message":"...","type":"invalid_request_error","param":null,"code":"..."}}</c>;
    /// Gemini <c>{"error":{"code":400,"message":"...","status":"INVALID_ARGUMENT","details":[{"reason":"API_KEY_INVALID",...}]}}</c>.
    /// The type is <c>type</c>, else Gemini's <c>status</c>, else OpenAI's <c>code</c>. As in Swift, a <c>type</c>
    /// or <c>message</c> of the wrong JSON type makes both unreadable.
    /// </summary>
    public static GlanceError FromHttp(int status, ReadOnlySpan<byte> body)
    {
        string? type = null, message = null;
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var inner)
                && inner.ValueKind == JsonValueKind.Object)
            {
                // Swift decodes the whole envelope or nothing: a mistyped field drops both.
                var t = OptionalString(inner, "type", out var typeOk);
                var m = OptionalString(inner, "message", out var messageOk);
                if (typeOk && messageOk)
                {
                    var invalidKey = JsonRead.Objs(inner, "details").Any(d => JsonRead.Str(d, "reason") == InvalidKeyType);
                    type = invalidKey ? InvalidKeyType : t ?? JsonRead.Str(inner, "status") ?? JsonRead.Str(inner, "code");
                    message = m;
                }
            }
        }
        catch (JsonException)
        {
            // Not JSON (an HTML error page from a proxy, say): status only.
        }
        return new Http(status, type, message);
    }

    private static string? OptionalString(JsonElement obj, string name, out bool ok)
    {
        ok = true;
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        ok = false;
        return null;
    }

    /// <summary>
    /// Normalises transport errors: a cancellation stays an <see cref="OperationCanceledException"/> so callers
    /// can ignore it, our own errors pass through, everything else becomes a <see cref="Network"/> error.
    /// </summary>
    public static Exception Wrap(Exception error)
    {
        switch (error)
        {
            case GlanceException:
                return error;
            // HttpClient.Timeout surfaces as a TaskCanceledException wrapping a TimeoutException.
            case OperationCanceledException { InnerException: TimeoutException }:
                return new GlanceException(new Network(NetworkFailure.TimedOut, error.Message));
            case OperationCanceledException:
                return error;
        }
        return new GlanceException(new Network(Classify(error), error.Message));
    }

    internal static NetworkFailure Classify(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            switch (current)
            {
                case TimeoutException:
                    return NetworkFailure.TimedOut;
                case HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError }:
                case HttpRequestException { HttpRequestError: HttpRequestError.ResponseEnded }:
                case HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded }:
                    return NetworkFailure.NoConnection;
                case SocketException socket:
                    return socket.SocketErrorCode switch
                    {
                        SocketError.TimedOut => NetworkFailure.TimedOut,
                        SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.HostUnreachable
                            or SocketError.HostDown or SocketError.HostNotFound or SocketError.TryAgain
                            or SocketError.NoData or SocketError.ConnectionReset or SocketError.ConnectionAborted
                            or SocketError.NetworkReset or SocketError.Shutdown => NetworkFailure.NoConnection,
                        _ => NetworkFailure.Other,
                    };
            }
        }
        return NetworkFailure.Other;
    }

    /// <summary>The Turkish message for the HUD; <paramref name="provider"/> is the one that was asked, named where the text names a service.</summary>
    public string UserMessage(Provider provider) => this switch
    {
        MissingApiKey => UIText.MissingApiKey(provider),
        CaptureFailed c => UIText.CaptureFailed(c.Detail),
        Http h => HttpMessage(h.Status, h.Type, h.Message, provider),
        Network { Kind: NetworkFailure.NoConnection } => "İnternet bağlantısı yok ya da koptu.",
        Network { Kind: NetworkFailure.TimedOut } => "İstek zaman aşımına uğradı. Yeniden deneyin.",
        Network n => $"Bağlantı hatası: {n.Description}",
        // Claude's overload error, and Gemini's status for the same thing.
        Stream { Type: "overloaded_error" or "UNAVAILABLE" } => UIText.Busy(provider),
        Stream s => $"Yanıt sırasında hata ({s.Type}): {s.Message}",
        _ => ToString(),
    };

    private static string HttpMessage(int status, string? type, string? message, Provider provider)
    {
        var name = provider.DisplayName();
        var summary = status switch
        {
            // Gemini reports a bad key as 400 INVALID_ARGUMENT with the reason in the details.
            _ when status == 401 || type == InvalidKeyType => $"{name} API anahtarı geçersiz ({status}). Anahtarı kontrol edin.",
            400 => "İstek kabul edilmedi (400).",
            402 => "Hesapta ödeme sorunu var (402).",
            403 => "Bu anahtarın bu işleme izni yok (403).",
            404 => "Model bulunamadı (404). Ayar dosyasındaki \"model\" adını kontrol edin.",
            413 => "İstek çok büyük (413). Ayar dosyasında \"maxImageLongEdge\" değerini düşürün.",
            429 => "İstek sınırına takıldınız (429). Biraz bekleyip yeniden deneyin.",
            // 529 is Claude's "overloaded"; Gemini uses 503 UNAVAILABLE.
            _ when status == 529 || (status == 503 && type == "UNAVAILABLE") =>
                $"{name} şu an çok yoğun ({status}). Biraz sonra yeniden deneyin.",
            >= 500 and <= 599 => $"Sunucu hatası ({status}). Biraz sonra yeniden deneyin.",
            _ => $"API hatası ({status}).",
        };
        if (string.IsNullOrEmpty(message)) return summary;
        // Swift counts characters (grapheme clusters), not UTF-16 units.
        var info = new StringInfo(message);
        var detail = info.LengthInTextElements > 240 ? info.SubstringByTextElements(0, 240) + "…" : message;
        return $"{summary}\n{(type is null ? "" : type + ": ")}{detail}";
    }
}

/// <summary>
/// Carries a <see cref="GlanceError"/> through exception handling; the message is the Turkish text as
/// <paramref name="provider"/> would show it (the controller renders it again for the active provider).
/// </summary>
public sealed class GlanceException(GlanceError error, Provider provider = Provider.Claude)
    : Exception(error.UserMessage(provider))
{
    public GlanceError Error { get; } = error;
}
