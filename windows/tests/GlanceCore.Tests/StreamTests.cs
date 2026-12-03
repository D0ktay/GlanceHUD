using System.Net.Http;
using System.Net.Sockets;
using GlanceCore;

namespace GlanceCore.Tests;

internal static class Decoding
{
    /// <summary>Feeds <paramref name="lines"/> through one decoder, as a single response would.</summary>
    public static List<StreamEvent> Run(IStreamDecoder decoder, params string[] lines) =>
        lines.SelectMany(decoder.Decode).ToList();

    public static StreamOutcome Outcome(IEnumerable<StreamEvent> events)
    {
        var accumulator = new StreamAccumulator();
        foreach (var e in events) accumulator.Apply(e);
        return accumulator.Outcome;
    }

    public static StreamEvent.Finished Finished(StreamFinish finish) => new(finish);
    public static readonly StreamEvent Normal = new StreamEvent.Finished(new StreamFinish.Normal());
    public static readonly StreamEvent Truncated = new StreamEvent.Finished(new StreamFinish.Truncated());
    public static StreamEvent Refused(string? category) => new StreamEvent.Finished(new StreamFinish.Refused(category));
}

public class ClaudeStreamDecoderTests
{
    private static List<StreamEvent> Parse(string line) => Decoding.Run(new ClaudeStreamDecoder(), line);

    [Fact]
    public void MessageStartCarriesModel()
    {
        var line = """data: {"type":"message_start","message":{"id":"msg_1","type":"message","model":"claude-opus-5-5","content":[]}}""";
        Assert.Equal([new StreamEvent.Model("claude-opus-5-5")], Parse(line));
    }

    [Fact]
    public void TextDeltaWithAndWithoutSpaceAfterColon()
    {
        Assert.Equal([new StreamEvent.TextDelta("Merhaba")],
            Parse("""data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Merhaba"}}"""));
        Assert.Equal([new StreamEvent.TextDelta("x")],
            Parse("""data:{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"x"}}"""));
    }

    [Fact]
    public void ThinkingAndSignatureDeltasAreIgnored()
    {
        Assert.Empty(Parse("""data: {"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":""}}"""));
        Assert.Empty(Parse("""data: {"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"abc"}}"""));
        Assert.Empty(Parse("""data: {"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}"""));
    }

    [Fact]
    public void EmptyTextBlockStartIsIgnored()
    {
        Assert.Empty(Parse("""data: {"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}"""));
    }

    [Fact]
    public void FallbackBlockSwitchesTheModel()
    {
        var line = """data: {"type":"content_block_start","index":0,"content_block":{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-4-8"}}}""";
        Assert.Equal([new StreamEvent.Model("claude-opus-4-8")], Parse(line));
    }

    [Fact]
    public void StopReasonDecidesTheFinishAtMessageStop()
    {
        const string endTurn = """data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":12}}""";
        const string maxTokens = """data: {"type":"message_delta","delta":{"stop_reason":"max_tokens","stop_sequence":null}}""";
        const string stop = """data: {"type":"message_stop"}""";
        // The delta alone is not terminal: without message_stop the stream is incomplete.
        Assert.Empty(Parse(endTurn));
        Assert.Equal([Decoding.Normal], Decoding.Run(new ClaudeStreamDecoder(), endTurn, stop));
        Assert.Equal([Decoding.Truncated], Decoding.Run(new ClaudeStreamDecoder(), maxTokens, stop));
        Assert.Equal([Decoding.Normal], Parse(stop));
    }

    [Fact]
    public void RefusalIsFinalAsSoonAsItIsAnnounced()
    {
        const string refusal = """data: {"type":"message_delta","delta":{"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber"}}}""";
        Assert.Equal([Decoding.Refused("cyber")], Parse(refusal));
        Assert.Equal([Decoding.Refused("cyber"), Decoding.Refused("cyber")],
            Decoding.Run(new ClaudeStreamDecoder(), refusal, """data: {"type":"message_stop"}"""));
    }

    [Fact]
    public void ErrorEvent()
    {
        Assert.Equal([new StreamEvent.Error("overloaded_error", "Overloaded")],
            Parse("""data: {"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"""));
    }

    [Fact]
    public void NonDataLinesPingsAndGarbageGiveNothing()
    {
        Assert.Empty(Parse("event: content_block_delta"));
        Assert.Empty(Parse(""));
        Assert.Empty(Parse(": comment"));
        Assert.Empty(Parse("""data: {"type": "ping"}"""));
        Assert.Empty(Parse("data: {broken"));
    }

    [Fact]
    public void AMistypedKnownFieldMakesTheLineUnreadableAsInSwift()
    {
        Assert.Empty(Parse("""data: {"type":"message_start","message":{"model":5}}"""));
        Assert.Empty(Parse("""data: {"type":"message_stop","delta":"x"}"""));
        Assert.Empty(Parse("""data: {"message":{"model":"m"}}"""));
    }
}

public class StreamAccumulatorTests
{
    private static StreamAccumulator Run(params StreamEvent[] events)
    {
        var accumulator = new StreamAccumulator();
        foreach (var e in events) accumulator.Apply(e);
        return accumulator;
    }

    [Fact]
    public void NormalCompletionJoinsTextAndTrims()
    {
        var accumulator = Run(new StreamEvent.Model("claude-opus-5-5"), new StreamEvent.TextDelta("Mer"),
            new StreamEvent.TextDelta("haba\n"), Decoding.Normal);
        Assert.Equal("Merhaba\n", accumulator.Text);
        Assert.Equal("claude-opus-5-5", accumulator.Model);
        Assert.Equal(new StreamOutcome.Completed("Merhaba", false), accumulator.Outcome);
    }

    [Fact]
    public void TruncationIsMarked()
    {
        Assert.Equal(new StreamOutcome.Completed("uzun", true), Run(new StreamEvent.TextDelta("uzun"), Decoding.Truncated).Outcome);
    }

    [Fact]
    public void RefusalHidesPartialText()
    {
        Assert.Equal(new StreamOutcome.Refused("bio"), Run(new StreamEvent.TextDelta("yarım"), Decoding.Refused("bio")).Outcome);
    }

    [Fact]
    public void ARefusalIsNotUndoneByALaterFinish()
    {
        Assert.Equal(new StreamOutcome.Refused("bio"), Run(Decoding.Refused("bio"), Decoding.Normal).Outcome);
    }

    [Fact]
    public void ALaterModelReplacesTheEarlierOne()
    {
        var accumulator = Run(new StreamEvent.Model("claude-opus-5-5"), new StreamEvent.TextDelta("Başlangıç "),
            new StreamEvent.Model("claude-opus-4-8"), new StreamEvent.TextDelta("devamı"), Decoding.Normal);
        Assert.Equal("claude-opus-4-8", accumulator.Model);
        Assert.Equal(new StreamOutcome.Completed("Başlangıç devamı", false), accumulator.Outcome);
    }

    [Fact]
    public void ErrorEventFails()
    {
        var outcome = Run(new StreamEvent.TextDelta("a"), new StreamEvent.Error("overloaded_error", "Overloaded")).Outcome;
        Assert.Equal(new StreamOutcome.Failed(new GlanceError.Stream("overloaded_error", "Overloaded"), "a"), outcome);
    }

    [Fact]
    public void MissingTerminalEventIsIncomplete()
    {
        Assert.Equal(new StreamOutcome.Incomplete("a"), Run(new StreamEvent.TextDelta("a")).Outcome);
    }
}

public class GlanceErrorTests
{
    private static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    [Fact]
    public void ParsesClaudeErrorBody()
    {
        var body = Utf8("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");
        Assert.Equal(new GlanceError.Http(401, "authentication_error", "invalid x-api-key"), GlanceError.FromHttp(401, body));
        Assert.Equal(new GlanceError.Http(502, null, null), GlanceError.FromHttp(502, Utf8("<html>")));
    }

    [Fact]
    public void ParsesOpenAIErrorBody()
    {
        var body = Utf8("""{"error":{"message":"Incorrect API key provided: sk-abc.","type":"invalid_request_error","param":null,"code":"invalid_api_key"}}""");
        Assert.Equal(new GlanceError.Http(401, "invalid_request_error", "Incorrect API key provided: sk-abc."),
            GlanceError.FromHttp(401, body));
        var codeOnly = Utf8("""{"error":{"message":"m","param":null,"code":"rate_limit_exceeded"}}""");
        Assert.Equal(new GlanceError.Http(429, "rate_limit_exceeded", "m"), GlanceError.FromHttp(429, codeOnly));
    }

    [Fact]
    public void ParsesGeminiErrorBody()
    {
        // The example from the Gemini "API errors" page.
        var invalidKey = Utf8("""
            {"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT",
            "details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID","domain":"googleapis.com",
            "metadata":{"service":"generativelanguage.googleapis.com"}},
            {"@type":"type.googleapis.com/google.rpc.LocalizedMessage","locale":"en-US","message":"API key not valid. Please pass a valid API key."}]}}
            """);
        var error = GlanceError.FromHttp(400, invalidKey);
        Assert.Equal(new GlanceError.Http(400, "API_KEY_INVALID", "API key not valid. Please pass a valid API key."), error);
        Assert.StartsWith("Gemini API anahtarı geçersiz (400).", error.UserMessage(Provider.Gemini));

        var busy = GlanceError.FromHttp(503, Utf8("""{"error":{"code":503,"message":"The model is overloaded.","status":"UNAVAILABLE"}}"""));
        Assert.Equal(new GlanceError.Http(503, "UNAVAILABLE", "The model is overloaded."), busy);
        Assert.StartsWith("Gemini şu an çok yoğun (503).", busy.UserMessage(Provider.Gemini));
    }

    [Fact]
    public void AMistypedTypeOrMessageDropsBoth()
    {
        Assert.Equal(new GlanceError.Http(400, null, null), GlanceError.FromHttp(400, Utf8("""{"error":{"type":5,"message":"x"}}""")));
    }

    [Fact]
    public void StatusCodesGetSpecificTurkishMessages()
    {
        Assert.Contains("API anahtarı geçersiz", new GlanceError.Http(401, null, null).UserMessage(Provider.Claude));
        Assert.Contains("\"model\"", new GlanceError.Http(404, null, null).UserMessage(Provider.Claude));
        Assert.Contains("429", new GlanceError.Http(429, null, null).UserMessage(Provider.Claude));
        Assert.Contains("yoğun", new GlanceError.Http(529, null, null).UserMessage(Provider.Claude));
        // A 503 without Gemini's status stays a plain server error.
        Assert.StartsWith("Sunucu hatası (503).", new GlanceError.Http(503, null, null).UserMessage(Provider.Claude));
        var withDetail = new GlanceError.Http(400, "invalid_request_error", "bad field").UserMessage(Provider.Claude);
        Assert.Contains("invalid_request_error: bad field", withDetail);
    }

    [Fact]
    public void MessagesNameTheActiveProvider()
    {
        var invalid = new GlanceError.Http(401, null, null);
        Assert.StartsWith("Claude API anahtarı geçersiz (401).", invalid.UserMessage(Provider.Claude));
        Assert.StartsWith("ChatGPT API anahtarı geçersiz (401).", invalid.UserMessage(Provider.OpenAI));
        Assert.StartsWith("Claude şu an çok yoğun (529).", new GlanceError.Http(529, null, null).UserMessage(Provider.Claude));
        Assert.Equal("Claude şu an çok yoğun. Biraz sonra yeniden deneyin.",
            new GlanceError.Stream("overloaded_error", "").UserMessage(Provider.Claude));
        Assert.Equal("Gemini şu an çok yoğun. Biraz sonra yeniden deneyin.",
            new GlanceError.Stream("UNAVAILABLE", "").UserMessage(Provider.Gemini));
        Assert.Equal("Yanıt sırasında hata (server_error): boom", new GlanceError.Stream("server_error", "boom").UserMessage(Provider.OpenAI));
        Assert.StartsWith("Gemini bu isteği yanıtlamadı", UIText.Refused("SAFETY", Provider.Gemini));
        Assert.StartsWith("ChatGPT bu isteği yanıtlamadı", UIText.Refused(null, Provider.OpenAI));
    }

    [Fact]
    public void MissingKeyMessageGivesTheProvidersCmdkeyCommand()
    {
        Assert.Equal(
            "Claude API anahtarı bulunamadı. Kimlik Bilgileri Yöneticisi'ne eklemek için Komut İstemi'nde:\n" +
            "cmdkey /generic:GlanceHUD /user:anthropic-api-key /pass\n" +
            "(ya da ayar dosyasına \"apiKey\" alanını yazın)",
            new GlanceError.MissingApiKey().UserMessage(Provider.Claude));
        Assert.Contains("cmdkey /generic:GlanceHUD-Gemini /user:gemini-api-key /pass",
            new GlanceError.MissingApiKey().UserMessage(Provider.Gemini));
    }

    [Fact]
    public void LongDetailsAreCutAt240Characters()
    {
        var message = new GlanceError.Http(500, null, new string('x', 300)).UserMessage(Provider.Claude);
        Assert.EndsWith(new string('x', 240) + "…", message);
        Assert.StartsWith("Sunucu hatası (500).", message);
    }

    [Fact]
    public void CancellationIsNormalised()
    {
        Assert.IsAssignableFrom<OperationCanceledException>(GlanceError.Wrap(new TaskCanceledException()));
        Assert.IsAssignableFrom<OperationCanceledException>(GlanceError.Wrap(new OperationCanceledException()));
        var offline = GlanceError.Wrap(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."));
        Assert.Equal("İnternet bağlantısı yok ya da koptu.", Assert.IsType<GlanceException>(offline).Error.UserMessage(Provider.Claude));
        var missing = new GlanceException(new GlanceError.MissingApiKey());
        Assert.Same(missing, GlanceError.Wrap(missing));
    }

    // Windows-specific: .NET exceptions mapped onto the Mac app's three network messages.

    [Fact]
    public void DroppedConnectionsReadAsNoConnection()
    {
        var reset = new HttpIOException(HttpRequestError.ResponseEnded, "The response ended prematurely.");
        Assert.Equal(NetworkFailure.NoConnection, Kind(GlanceError.Wrap(reset)));
        var socket = new IOException("Unable to read data", new SocketException((int)SocketError.ConnectionReset));
        Assert.Equal(NetworkFailure.NoConnection, Kind(GlanceError.Wrap(socket)));
        var unreachable = new HttpRequestException(HttpRequestError.ConnectionError, "x",
            new SocketException((int)SocketError.NetworkUnreachable));
        Assert.Equal(NetworkFailure.NoConnection, Kind(GlanceError.Wrap(unreachable)));
    }

    [Fact]
    public void TimeoutsReadAsTimedOut()
    {
        var httpClientTimeout = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout",
            new TimeoutException("The operation was canceled."));
        Assert.Equal(NetworkFailure.TimedOut, Kind(GlanceError.Wrap(httpClientTimeout)));
        Assert.Equal(NetworkFailure.TimedOut, Kind(GlanceError.Wrap(new SocketException((int)SocketError.TimedOut))));
        Assert.Equal("İstek zaman aşımına uğradı. Yeniden deneyin.",
            new GlanceError.Network(NetworkFailure.TimedOut, "").UserMessage(Provider.Claude));
    }

    [Fact]
    public void OtherFailuresKeepTheSystemDescription()
    {
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused",
            new SocketException((int)SocketError.ConnectionRefused));
        var wrapped = Assert.IsType<GlanceException>(GlanceError.Wrap(refused));
        Assert.Equal(NetworkFailure.Other, ((GlanceError.Network)wrapped.Error).Kind);
        Assert.Equal("Bağlantı hatası: Connection refused", wrapped.Error.UserMessage(Provider.Claude));
    }

    private static NetworkFailure Kind(Exception wrapped) =>
        ((GlanceError.Network)Assert.IsType<GlanceException>(wrapped).Error).Kind;
}
