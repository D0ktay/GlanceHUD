using System.Net;
using System.Net.Http;
using GlanceCore;

namespace GlanceCore.Tests;

/// <summary>
/// Answers every request in-process. The scenario is picked from the API key (whichever header the provider uses),
/// the reply's format from the host.
/// </summary>
internal sealed class StubHandler : HttpMessageHandler
{
    public static readonly string OpenAIBody = string.Join("\n", OpenAIStreamDecoderTests.Normal) + "\n";
    public static readonly string GeminiBody = string.Join("\r\n", GeminiStreamDecoderTests.Normal) + "\r\n";

    public const string SseBody = """
        event: message_start
        data: {"type":"message_start","message":{"id":"msg_1","type":"message","model":"claude-opus-5-5","content":[]}}

        event: content_block_start
        data: {"type":"content_block_start","index":0,"content_block":{"type":"thinking","thinking":""}}

        event: ping
        data: {"type": "ping"}

        event: content_block_start
        data: {"type":"content_block_start","index":1,"content_block":{"type":"text","text":""}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":"Merhaba"}}

        event: content_block_delta
        data: {"type":"content_block_delta","index":1,"delta":{"type":"text_delta","text":" dünya"}}

        event: message_delta
        data: {"type":"message_delta","delta":{"stop_reason":"end_turn","stop_sequence":null},"usage":{"output_tokens":5}}

        event: message_stop
        data: {"type":"message_stop"}


        """;

    /// <summary>How often a "hang" response body was stopped (read cancelled or stream closed).</summary>
    public static readonly Counter HangStops = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var key = Header(request, "x-api-key") ?? Header(request, "x-goog-api-key")
            ?? Header(request, "authorization")?["Bearer ".Length..] ?? "";
        var host = request.RequestUri?.Host ?? "";
        if (key is "hang" or "stall")
        {
            var first = """data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"hi"}}""" + "\n\n";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                // Keep the connection open after the first event.
                Content = new StreamContent(new HangingStream(System.Text.Encoding.UTF8.GetBytes(first),
                    key == "hang" ? HangStops : new Counter())),
            });
        }
        var (status, body) = key switch
        {
            "ok" when host.Contains("openai") => (200, OpenAIBody),
            "ok" when host.Contains("googleapis") => (200, GeminiBody),
            "ok" => (200, SseBody),
            "bad" when host.Contains("googleapis") =>
                (400, """{"error":{"code":400,"message":"API key not valid. Please pass a valid API key.","status":"INVALID_ARGUMENT","details":[{"@type":"type.googleapis.com/google.rpc.ErrorInfo","reason":"API_KEY_INVALID"}]}}"""),
            "bad" when host.Contains("openai") =>
                (401, """{"error":{"message":"Incorrect API key provided.","type":"invalid_request_error","param":null,"code":"invalid_api_key"}}"""),
            "bad" => (401, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"""),
            "huge" => (500, new string('x', 200_000)),
            _ => (529, """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}"""),
        };
        return Task.FromResult(new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
    }

    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.TryGetValues(name, out var values) ? values.First() : null;
}

/// <summary>Returns its first chunk, then blocks reads until they are cancelled or the stream is closed.</summary>
internal sealed class HangingStream(byte[] first, Counter stops) : Stream
{
    private bool _sentFirst;
    private int _stopped;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (!_sentFirst)
        {
            _sentFirst = true;
            first.CopyTo(buffer);
            return first.Length;
        }
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Stop();
            throw;
        }
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        Stop();
        base.Dispose(disposing);
    }

    private void Stop()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0) stops.Increment();
    }
}

public class ApiClientTests
{
    private static readonly HttpClient Http = new(new StubHandler());
    private readonly ApiClient _client = new(Http);

    private async Task<List<StreamEvent>> Collect(string apiKey, Provider provider = Provider.Claude)
    {
        var config = (AppConfig.Default with { Provider = provider }).Sanitized();
        var events = new List<StreamEvent>();
        await foreach (var e in _client.StreamAsync([0xFF, 0xD8], config, apiKey)) events.Add(e);
        return events;
    }

    [Fact(Timeout = 60_000)]
    public async Task StreamsParsedEvents()
    {
        var events = await Collect("ok");
        Assert.Equal(
        [
            new StreamEvent.Model("claude-opus-5-5"),
            new StreamEvent.TextDelta("Merhaba"),
            new StreamEvent.TextDelta(" dünya"),
            Decoding.Normal,
        ], events);
    }

    [Fact(Timeout = 60_000)]
    public async Task EachProviderIsAskedInItsOwnFormat()
    {
        Assert.Equal(
            [new StreamEvent.Model("gpt-6.2-astra"), new StreamEvent.TextDelta("Merhaba"), new StreamEvent.TextDelta(" dünya"), Decoding.Normal],
            await Collect("ok", Provider.OpenAI));
        // Gemini lines end in CRLF.
        Assert.Equal(
            [new StreamEvent.Model("gemini-4-carbon"), new StreamEvent.TextDelta("Merhaba"), new StreamEvent.TextDelta(" dünya"), Decoding.Normal],
            await Collect("ok", Provider.Gemini));
    }

    [Fact(Timeout = 60_000)]
    public async Task EachProvidersErrorBodyIsRead()
    {
        var openAI = await Assert.ThrowsAsync<GlanceException>(() => Collect("bad", Provider.OpenAI));
        Assert.Equal(new GlanceError.Http(401, "invalid_request_error", "Incorrect API key provided."), openAI.Error);
        Assert.StartsWith("ChatGPT API anahtarı geçersiz (401).", openAI.Message);
        var gemini = await Assert.ThrowsAsync<GlanceException>(() => Collect("bad", Provider.Gemini));
        Assert.Equal(new GlanceError.Http(400, "API_KEY_INVALID", "API key not valid. Please pass a valid API key."), gemini.Error);
        Assert.StartsWith("Gemini API anahtarı geçersiz (400).", gemini.Message);
    }

    [Fact(Timeout = 60_000)]
    public async Task StoppingTheConsumerCancelsTheHttpRequest()
    {
        var stopsBefore = StubHandler.HangStops.Value;
        var received = new Counter();
        using var cancel = new CancellationTokenSource();
        var consumer = Task.Run(async () =>
        {
            await foreach (var _ in _client.StreamAsync([0xFF, 0xD8], AppConfig.Default, "hang", cancel.Token))
                received.Increment();
        });
        await WaitUntil(() => received.Value == 1);
        Assert.Equal(1, received.Value);
        Assert.Equal(stopsBefore, StubHandler.HangStops.Value);

        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => consumer);
        await WaitUntil(() => StubHandler.HangStops.Value > stopsBefore);
        Assert.True(StubHandler.HangStops.Value > stopsBefore);
    }

    [Fact(Timeout = 60_000)]
    public async Task AStalledStreamTimesOut()
    {
        var client = new ApiClient(Http, TimeSpan.FromMilliseconds(200));
        var events = new List<StreamEvent>();
        var error = await Assert.ThrowsAsync<GlanceException>(async () =>
        {
            await foreach (var e in client.StreamAsync([0xFF, 0xD8], AppConfig.Default, "stall")) events.Add(e);
        });
        Assert.Equal([new StreamEvent.TextDelta("hi")], events);
        Assert.Equal(NetworkFailure.TimedOut, Assert.IsType<GlanceError.Network>(error.Error).Kind);
        Assert.Equal("İstek zaman aşımına uğradı. Yeniden deneyin.", error.Message);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(5);
    }

    [Fact(Timeout = 60_000)]
    public async Task HttpErrorBecomesGlanceError()
    {
        var bad = await Assert.ThrowsAsync<GlanceException>(() => Collect("bad"));
        Assert.Equal(new GlanceError.Http(401, "authentication_error", "invalid x-api-key"), bad.Error);
        var busy = await Assert.ThrowsAsync<GlanceException>(() => Collect("busy"));
        Assert.Equal(new GlanceError.Http(529, "overloaded_error", "Overloaded"), busy.Error);
        var huge = await Assert.ThrowsAsync<GlanceException>(() => Collect("huge"));
        Assert.Equal(new GlanceError.Http(500, null, null), huge.Error);
    }
}
