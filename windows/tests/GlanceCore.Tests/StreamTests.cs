using System.Net.Http;
using System.Net.Sockets;
using GlanceCore;

namespace GlanceCore.Tests;

public class SseParserTests
{
    private static StreamEvent? Parse(string line) => SseParser.EventFromLine(line);

    [Fact]
    public void MessageStartCarriesModel()
    {
        var line = """data: {"type":"message_start","message":{"id":"msg_1","type":"message","model":"claude-opus-5-5","content":[]}}""";
        Assert.Equal(new StreamEvent.MessageStart("claude-opus-5-5"), Parse(line));
    }

    [Fact]
    public void TextDeltaWithAndWithoutSpaceAfterColon()
    {
        Assert.Equal(new StreamEvent.TextDelta("Merhaba"),
            Parse("""data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Merhaba"}}"""));
        Assert.Equal(new StreamEvent.TextDelta("x"),
            Parse("""data:{"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"x"}}"""));
    }

    [Fact]
    public void ThinkingAndSignatureDeltasAreIgnored()
    {
        Assert.Null(Parse("""data: {"type":"content_block_delta","index":0,"delta":{"type":"thinking_delta","thinking":""}}"""));
        Assert.Null(Parse("""data: {"type":"content_block_delta","index":0,"delta":{"type":"signature_delta","signature":"abc"}}"""));
        Assert.Null(Parse("""data: {"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}"""));
    }

    [Fact]
    public void EmptyTextBlockStartIsIgnored()
    {
        Assert.Null(Parse("""data: {"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}"""));
    }

    [Fact]
    public void FallbackBlockIsReported()
    {
        var line = """data: {"type":"content_block_start","index":0,"content_block":{"type":"fallback","from":{"model":"claude-opus-5-5"},"to":{"model":"claude-opus-4-8"}}}""";
        Assert.Equal(new StreamEvent.Fallback("claude-opus-5-5", "claude-opus-4-8"), Parse(line));
    }

    [Fact]
    public void MessageDeltaStopReasonAndRefusalCategory()
    {
        Assert.Equal(new StreamEvent.MessageDelta("end_turn", null),
            Parse("""data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":12}}"""));
        Assert.Equal(new StreamEvent.MessageDelta("refusal", "cyber"),
            Parse("""data: {"type":"message_delta","delta":{"stop_reason":"refusal","stop_details":{"type":"refusal","category":"cyber"}}}"""));
    }

    [Fact]
    public void StopAndErrorEvents()
    {
        Assert.Equal(new StreamEvent.MessageStop(), Parse("""data: {"type":"message_stop"}"""));
        Assert.Equal(new StreamEvent.Error("overloaded_error", "Overloaded"),
            Parse("""data: {"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"""));
    }

    [Fact]
    public void NonDataLinesPingsAndGarbageGiveNull()
    {
        Assert.Null(Parse("event: content_block_delta"));
        Assert.Null(Parse(""));
        Assert.Null(Parse(": comment"));
        Assert.Null(Parse("""data: {"type": "ping"}"""));
        Assert.Null(Parse("data: {broken"));
    }

    [Fact]
    public void AMistypedKnownFieldMakesTheLineUnreadableAsInSwift()
    {
        Assert.Null(Parse("""data: {"type":"message_start","message":{"model":5}}"""));
        Assert.Null(Parse("""data: {"type":"message_stop","delta":"x"}"""));
        Assert.Null(Parse("""data: {"message":{"model":"m"}}"""));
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
        var accumulator = Run(new StreamEvent.MessageStart("claude-opus-5-5"), new StreamEvent.TextDelta("Mer"),
            new StreamEvent.TextDelta("haba\n"), new StreamEvent.MessageDelta("end_turn", null), new StreamEvent.MessageStop());
        Assert.Equal("Merhaba\n", accumulator.Text);
        Assert.Equal("claude-opus-5-5", accumulator.Model);
        Assert.Equal(new StreamOutcome.Completed("Merhaba", false), accumulator.Outcome);
    }

    [Fact]
    public void MaxTokensMarksTruncation()
    {
        var outcome = Run(new StreamEvent.TextDelta("uzun"), new StreamEvent.MessageDelta("max_tokens", null),
            new StreamEvent.MessageStop()).Outcome;
        Assert.Equal(new StreamOutcome.Completed("uzun", true), outcome);
    }

    [Fact]
    public void RefusalHidesPartialText()
    {
        var outcome = Run(new StreamEvent.TextDelta("yarım"), new StreamEvent.MessageDelta("refusal", "bio"),
            new StreamEvent.MessageStop()).Outcome;
        Assert.Equal(new StreamOutcome.Refused("bio"), outcome);
    }

    [Fact]
    public void MidStreamFallbackKeepsTextAndSwitchesModel()
    {
        var accumulator = Run(new StreamEvent.MessageStart("claude-opus-5-5"), new StreamEvent.TextDelta("Başlangıç "),
            new StreamEvent.Fallback("claude-opus-5-5", "claude-opus-4-8"), new StreamEvent.TextDelta("devamı"),
            new StreamEvent.MessageDelta("end_turn", null), new StreamEvent.MessageStop());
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
    public void MissingMessageStopIsIncomplete()
    {
        Assert.Equal(new StreamOutcome.Incomplete("a"), Run(new StreamEvent.TextDelta("a")).Outcome);
    }
}

public class GlanceErrorTests
{
    private static byte[] Utf8(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    [Fact]
    public void ParsesApiErrorBody()
    {
        var body = Utf8("""{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}""");
        Assert.Equal(new GlanceError.Http(401, "authentication_error", "invalid x-api-key"), GlanceError.FromHttp(401, body));
        Assert.Equal(new GlanceError.Http(502, null, null), GlanceError.FromHttp(502, Utf8("<html>")));
    }

    [Fact]
    public void StatusCodesGetSpecificTurkishMessages()
    {
        Assert.Contains("API anahtarı geçersiz", new GlanceError.Http(401, null, null).UserMessage);
        Assert.Contains("\"model\"", new GlanceError.Http(404, null, null).UserMessage);
        Assert.Contains("429", new GlanceError.Http(429, null, null).UserMessage);
        Assert.Contains("yoğun", new GlanceError.Http(529, null, null).UserMessage);
        var withDetail = new GlanceError.Http(400, "invalid_request_error", "bad field").UserMessage;
        Assert.Contains("invalid_request_error: bad field", withDetail);
    }

    [Fact]
    public void LongDetailsAreCutAt240Characters()
    {
        var message = new GlanceError.Http(500, null, new string('x', 300)).UserMessage;
        Assert.EndsWith(new string('x', 240) + "…", message);
        Assert.StartsWith("Sunucu hatası (500).", message);
    }

    [Fact]
    public void CancellationIsNormalised()
    {
        Assert.IsAssignableFrom<OperationCanceledException>(GlanceError.Wrap(new TaskCanceledException()));
        Assert.IsAssignableFrom<OperationCanceledException>(GlanceError.Wrap(new OperationCanceledException()));
        var offline = GlanceError.Wrap(new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."));
        Assert.Equal("İnternet bağlantısı yok ya da koptu.", Assert.IsType<GlanceException>(offline).Error.UserMessage);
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
            new GlanceError.Network(NetworkFailure.TimedOut, "").UserMessage);
    }

    [Fact]
    public void OtherFailuresKeepTheSystemDescription()
    {
        var refused = new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused",
            new SocketException((int)SocketError.ConnectionRefused));
        var wrapped = Assert.IsType<GlanceException>(GlanceError.Wrap(refused));
        Assert.Equal(NetworkFailure.Other, ((GlanceError.Network)wrapped.Error).Kind);
        Assert.Equal("Bağlantı hatası: Connection refused", wrapped.Error.UserMessage);
    }

    private static NetworkFailure Kind(Exception wrapped) =>
        ((GlanceError.Network)Assert.IsType<GlanceException>(wrapped).Error).Kind;
}
