using GlanceCore;

namespace GlanceCore.Tests;

/// <summary>A test that runs only when GLANCE_LIVE_TEST=1, and is reported as skipped otherwise.</summary>
public sealed class LiveFactAttribute : FactAttribute
{
    public LiveFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("GLANCE_LIVE_TEST") != "1")
            Skip = "Gerçek API testi: GLANCE_LIVE_TEST=1 ve ANTHROPIC_API_KEY ile çalışır.";
    }
}

/// <summary>
/// One real API request through the app's own request/stream code, using a fixed 64×64 red JPEG (no screen
/// content). Off by default because it costs a fraction of a cent:
///   GLANCE_LIVE_TEST=1 ANTHROPIC_API_KEY=... dotnet test --filter LiveApiTests
/// </summary>
public class LiveApiTests
{
    /// <summary>64×64 solid red (0.9, 0.05, 0.05), JPEG quality 0.85 — the image the Swift live test draws.</summary>
    private const string RedJpegBase64 =
        "/9j/4AAQSkZJRgABAQAASABIAAD/4QBARXhpZgAATU0AKgAAAAgAAYdpAAQAAAABAAAAGgAAAAAAAqACAAQAAAABAAAAQKADAAQAAAABAAAAQAAAAAD/7QA4UGhvdG9zaG9wIDMuMAA4QklNBAQAAAAAAAA4QklNBCUAAAAAABDUHYzZjwCyBOmACZjs+EJ+/8AAEQgAQABAAwEiAAIRAQMRAf/EAB8AAAEFAQEBAQEBAAAAAAAAAAABAgMEBQYHCAkKC//EALUQAAIBAwMCBAMFBQQEAAABfQECAwAEEQUSITFBBhNRYQcicRQygZGhCCNCscEVUtHwJDNicoIJChYXGBkaJSYnKCkqNDU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6g4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2drh4uPk5ebn6Onq8fLz9PX29/j5+v/EAB8BAAMBAQEBAQEBAQEAAAAAAAABAgMEBQYHCAkKC//EALURAAIBAgQEAwQHBQQEAAECdwABAgMRBAUhMQYSQVEHYXETIjKBCBRCkaGxwQkjM1LwFWJy0QoWJDThJfEXGBkaJicoKSo1Njc4OTpDREVGR0hJSlNUVVZXWFlaY2RlZmdoaWpzdHV2d3h5eoKDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uLj5OXm5+jp6vLz9PX29/j5+v/bAEMAAQEBAQEBAgEBAgMCAgIDBAMDAwMEBgQEBAQEBgcGBgYGBgYHBwcHBwcHBwgICAgICAkJCQkJCwsLCwsLCwsLC//bAEMBAgICAwMDBQMDBQsIBggLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLCwsLC//dAAQABP/aAAwDAQACEQMRAD8A/Peiiiv4/P8AZQKKKKACiiigAooooA//0Pz3ooor+Pz/AGUCiiigAooooAKKKKAP/9H896KKK/j8/wBlAooooAKKKKACiiigD//S/Peiiiv4/P8AZQKKKKACiiigAooooA//2Q==";

    [LiveFact(Timeout = 120_000)]
    public async Task RealRequestStreamsAnAnswer()
    {
        var apiKey = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
        Assert.False(string.IsNullOrWhiteSpace(apiKey), "ANTHROPIC_API_KEY is not set");
        var jpeg = Convert.FromBase64String(RedJpegBase64);
        var config = AppConfig.Default with { Prompt = "Bu görüntü ne renk? Tek kelimeyle yanıtla." };

        var accumulator = new StreamAccumulator();
        await foreach (var e in new ClaudeClient().StreamAsync(jpeg, config, apiKey!)) accumulator.Apply(e);

        var outcome = accumulator.Outcome;
        var completed = Assert.IsType<StreamOutcome.Completed>(outcome);
        Assert.Contains("kırmızı", completed.Text.ToLower(new System.Globalization.CultureInfo("tr-TR")));
    }
}
