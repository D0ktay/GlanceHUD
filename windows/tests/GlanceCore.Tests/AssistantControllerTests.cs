using System.Runtime.CompilerServices;
using System.Threading.Channels;
using GlanceCore;

namespace GlanceCore.Tests;

// MARK: Fakes

internal sealed class FakeCapturer(GlanceError? error = null) : IScreenCapturing
{
    private int _calls;

    public int Calls => _calls;

    public Task<byte[]> CaptureJpegAsync(int maxLongEdge, double quality, CaptureRect? cropRect,
        CancellationToken cancellationToken = default)
    {
        _calls++;
        if (error is not null) return Task.FromException<byte[]>(new GlanceException(error));
        return Task.FromResult(new byte[] { 0xFF, 0xD8, 0xFF });
    }
}

/// <summary>Blocks every capture until the test releases it, like a slow capture that ignores cancellation.</summary>
internal sealed class GatedCapturer : IScreenCapturing
{
    private readonly List<TaskCompletionSource<byte[]>> _waiters = [];

    public int Started => _waiters.Count;

    public Task<byte[]> CaptureJpegAsync(int maxLongEdge, double quality, CaptureRect? cropRect,
        CancellationToken cancellationToken = default)
    {
        var waiter = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiters.Add(waiter);
        return waiter.Task;
    }

    public void Release(int index)
    {
        Assert.True(index < _waiters.Count, $"capture {index} never started");
        _waiters[index].SetResult([0xFF, 0xD8, 0xFF]);
    }
}

/// <summary>Replays a fixed list of events for every request, then ends with <c>error</c> if given.</summary>
internal sealed class ScriptedStreamer(IReadOnlyList<StreamEvent> events, Exception? error = null) : IResponseStreaming
{
    public int Calls { get; private set; }

    public IAsyncEnumerable<StreamEvent> StreamAsync(byte[] imageJpeg, AppConfig config, string apiKey,
        CancellationToken cancellationToken = default)
    {
        Calls++;
        return Replay();
    }

    private async IAsyncEnumerable<StreamEvent> Replay()
    {
        foreach (var e in events) yield return e;
        await Task.CompletedTask;
        if (error is not null) throw error;
    }

    public static ScriptedStreamer Answer(string text) => new(
    [
        new StreamEvent.MessageStart("claude-opus-5-5"), new StreamEvent.TextDelta(text),
        new StreamEvent.MessageDelta("end_turn", null), new StreamEvent.MessageStop(),
    ]);
}

/// <summary>Hands each request a stream the test feeds by hand.</summary>
internal sealed class ManualStreamer : IResponseStreaming
{
    private readonly List<Channel<StreamEvent>> _channels = [];
    private readonly HashSet<int> _terminated = [];

    public int Count => _channels.Count;

    public ChannelWriter<StreamEvent> Writer(int index) => _channels[index].Writer;

    /// <summary>True once the consumer stopped listening (cancelled or disposed) or the stream finished.</summary>
    public bool IsTerminated(int index)
    {
        lock (_terminated) return _terminated.Contains(index);
    }

    public IAsyncEnumerable<StreamEvent> StreamAsync(byte[] imageJpeg, AppConfig config, string apiKey,
        CancellationToken cancellationToken = default)
    {
        var channel = Channel.CreateUnbounded<StreamEvent>();
        _channels.Add(channel);
        return Read(channel, _channels.Count - 1, cancellationToken);
    }

    private async IAsyncEnumerable<StreamEvent> Read(Channel<StreamEvent> channel, int index,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(() => MarkTerminated(index));
        try
        {
            // Not ReadAllAsync: it awaits with ConfigureAwait(false) and would resume on the thread pool, outside
            // the test's manual context. These awaits resume on the context, so Drain() sees every step.
            while (await channel.Reader.WaitToReadAsync(cancellationToken))
            {
                while (channel.Reader.TryRead(out var e)) yield return e;
            }
        }
        finally
        {
            MarkTerminated(index);
        }
    }

    private void MarkTerminated(int index)
    {
        lock (_terminated) _terminated.Add(index);
    }

    public void Answer(int index, string text)
    {
        var writer = Writer(index);
        writer.TryWrite(new StreamEvent.TextDelta(text));
        writer.TryWrite(new StreamEvent.MessageDelta("end_turn", null));
        writer.TryWrite(new StreamEvent.MessageStop());
        writer.TryComplete();
    }
}

internal sealed class FakeDisplay : IHudDisplaying
{
    public bool Visible { get; private set; }
    public HudContent? Last { get; private set; }
    public List<HudContent> History { get; } = [];
    /// <summary>What actually reached the screen: renders while visible, plus the content at each show.</summary>
    public List<HudContent> Shown { get; } = [];
    public int VisibilityChanges { get; private set; }

    public void Render(HudContent content)
    {
        Last = content;
        History.Add(content);
        if (Visible) Shown.Add(content);
    }

    public void SetVisible(bool visible)
    {
        if (visible != Visible) VisibilityChanges++;
        Visible = visible;
        if (visible && Last is not null) Shown.Add(Last);
    }
}

internal sealed class FakeToken : ICancelToken
{
    public bool Cancelled { get; private set; }

    public void Cancel() => Cancelled = true;
}

internal sealed class FakeScheduler : IAutoHideScheduling
{
    public List<(double Seconds, Action Action, FakeToken Token)> Scheduled { get; } = [];

    public List<double> Pending => Scheduled.Where(s => !s.Token.Cancelled).Select(s => s.Seconds).ToList();

    public ICancelToken Schedule(double seconds, Action action)
    {
        var token = new FakeToken();
        Scheduled.Add((seconds, action, token));
        return token;
    }

    /// <summary>Runs every timer that is still armed, as if its time had passed.</summary>
    public void FireAll()
    {
        foreach (var entry in Scheduled.ToList())
        {
            if (!entry.Token.Cancelled) entry.Action();
        }
    }
}

// MARK: Tests

/// <summary>
/// Each test runs on a <see cref="ManualSynchronizationContext"/>: the controller's continuations queue up there
/// and run when the test calls <c>Drain()</c> — the deterministic counterpart of Swift's <c>waitUntil</c> loops.
/// </summary>
public class AssistantControllerTests
{
    private readonly FakeDisplay _display = new();
    private readonly FakeScheduler _scheduler = new();

    /// <summary>The opt-in mode where answers show themselves as they arrive.</summary>
    private static readonly AppConfig AutoShow = AppConfig.Default with { AutoShow = true };

    private AssistantController MakeController(
        IResponseStreaming streamer,
        IScreenCapturing? capturer = null,
        AppConfig? config = null,
        string? apiKey = "test-key",
        string? warning = null)
    {
        var settings = new AssistantController.Settings(config ?? AppConfig.Default, apiKey, warning);
        return new AssistantController(capturer ?? new FakeCapturer(), streamer, _display, _scheduler, () => settings);
    }

    private static void Within(Action<ManualSynchronizationContext> body) => ManualSynchronizationContext.Run(body);

    private static void Await(ManualSynchronizationContext context, Task task)
    {
        context.Drain();
        Assert.True(task.IsCompletedSuccessfully, "the request task did not finish");
    }

    // MARK: Default: everything waits for Ctrl+,

    [Fact]
    public void AnswerWaitsForTheShowShortcut() => Within(context =>
    {
        var capturer = new FakeCapturer();
        var streamer = ScriptedStreamer.Answer("Yanıt burada");
        var controller = MakeController(streamer, capturer);

        Await(context, controller.Trigger());
        Assert.Equal(1, capturer.Calls);
        Assert.Equal(1, streamer.Calls);
        Assert.False(_display.Visible);
        Assert.Empty(_display.Shown);
        Assert.Empty(_scheduler.Scheduled);
        Assert.Equal(HudPhase.Done, controller.Content.Phase);
        Assert.Equal("Yanıt burada", controller.Content.Body);
        Assert.Contains("claude-opus-5-5", controller.Content.Footer);

        controller.ToggleVisibility();
        Assert.True(_display.Visible);
        Assert.Equal("Yanıt burada", _display.Last?.Body);
        Assert.Empty(_scheduler.Scheduled); // stays up until hidden again
        controller.ToggleVisibility();
        Assert.False(_display.Visible);
        Assert.Equal(1, capturer.Calls);
        Assert.Equal(1, streamer.Calls);
    });

    [Fact]
    public void ErrorsAlsoWaitForTheShowShortcut() => Within(context =>
    {
        var streamer = ScriptedStreamer.Answer("x");
        var controller = MakeController(streamer, new FakeCapturer(new GlanceError.CaptureFailed("ekran bulunamadı")));
        Await(context, controller.Trigger());
        Assert.Equal(0, streamer.Calls);
        Assert.False(_display.Visible);
        Assert.Equal(HudPhase.Failed, controller.Content.Phase);

        controller.ToggleVisibility();
        Assert.True(_display.Visible);
        Assert.Contains("Ekran yakalanamadı: ekran bulunamadı", _display.Last?.Body);
    });

    [Fact]
    public void MissingKeyFailsWithoutCapturing() => Within(context =>
    {
        var capturer = new FakeCapturer();
        var controller = MakeController(ScriptedStreamer.Answer("x"), capturer, apiKey: null);
        Await(context, controller.Trigger());
        Assert.Equal(0, capturer.Calls);
        Assert.False(_display.Visible);
        Assert.Equal(HudPhase.Failed, controller.Content.Phase);
        Assert.Contains("API anahtarı bulunamadı", controller.Content.Body);
    });

    [Fact]
    public void TriggerHidesWhatIsOnScreenAndKeepsItHidden() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer);
        var first = controller.Trigger();
        context.Drain();
        Assert.Equal(1, streamer.Count);
        streamer.Answer(0, "ilk");
        Await(context, first);
        controller.ToggleVisibility();
        Assert.True(_display.Visible);

        var second = controller.Trigger();
        Assert.False(_display.Visible);
        context.Drain();
        Assert.Equal(2, streamer.Count);
        streamer.Answer(1, "ikinci");
        Await(context, second);
        Assert.False(_display.Visible);
        Assert.Equal("ikinci", controller.Content.Body);
    });

    [Fact]
    public void ShowingBeforeTheAnswerGivesPlaceholderThenTheAnswer() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer);
        var first = controller.Trigger();
        context.Drain();
        streamer.Answer(0, "ilk");
        Await(context, first);

        var second = controller.Trigger();
        controller.ToggleVisibility();
        Assert.True(_display.Visible);
        // Never the previous answer, which could pass for the new one.
        Assert.Equal([HudPhase.Waiting], _display.Shown.Select(c => c.Phase));
        Assert.Equal(UIText.Waiting, _display.Last?.Body);

        context.Drain();
        Assert.Equal(2, streamer.Count);
        streamer.Answer(1, "ikinci");
        Await(context, second);
        Assert.True(_display.Visible);
        Assert.Equal("ikinci", _display.Last?.Body);
        Assert.Empty(_scheduler.Pending);
    });

    [Fact]
    public void ToggleBeforeAnyAnswerShowsPlaceholder() => Within(_ =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("x"));
        controller.ToggleVisibility();
        Assert.True(_display.Visible);
        Assert.Equal(HudContent.Empty, _display.Last);
        Assert.Empty(_scheduler.Scheduled);
    });

    // MARK: autoShow: answers show themselves

    [Fact]
    public void AutoShowRevealsWithTheAnswerThenAutoHides() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("Yanıt burada"), config: AutoShow);
        var task = controller.Trigger();
        Assert.False(_display.Visible);
        Await(context, task);

        Assert.True(_display.Visible);
        Assert.Equal(HudPhase.Done, controller.Content.Phase);
        Assert.Equal("Yanıt burada", controller.Content.Body);
        Assert.Equal([10.0], _scheduler.Pending);
        _scheduler.FireAll();
        Assert.False(_display.Visible);
        Assert.Equal("Yanıt burada", controller.Content.Body);
    });

    [Fact]
    public void AutoShowNeverPutsAStatusOnScreen() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("metin"), config: AutoShow);
        Await(context, controller.Trigger());
        Assert.NotEmpty(_display.Shown);
        Assert.All(_display.Shown, c => Assert.True(c.Phase is HudPhase.Streaming or HudPhase.Done));
    });

    [Fact]
    public void AutoShowStreamsTextAsItArrives() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var task = controller.Trigger();
        context.Drain();
        Assert.Equal(1, streamer.Count);
        Assert.False(_display.Visible);

        streamer.Writer(0).TryWrite(new StreamEvent.TextDelta("ilk parça"));
        context.Drain();
        Assert.True(_display.Visible);
        Assert.Equal(HudPhase.Streaming, _display.Last?.Phase);
        Assert.Equal("ilk parça", _display.Last?.Body);
        Assert.Contains("yazıyor", _display.Last?.Footer);

        streamer.Answer(0, " ve son");
        Await(context, task);
        Assert.Equal("ilk parça ve son", controller.Content.Body);
    });

    [Fact]
    public void AutoShowHidesThePreviousAnswerUntilNewTextArrives() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var first = controller.Trigger();
        context.Drain();
        streamer.Answer(0, "ilk");
        Await(context, first);
        Assert.True(_display.Visible);

        var second = controller.Trigger();
        Assert.False(_display.Visible);
        Assert.Empty(_scheduler.Pending);
        Assert.Equal(HudPhase.Waiting, controller.Content.Phase);

        context.Drain();
        Assert.Equal(2, streamer.Count);
        streamer.Writer(1).TryWrite(new StreamEvent.TextDelta("ikinci"));
        context.Drain();
        Assert.True(_display.Visible);
        Assert.Equal("ikinci", _display.Last?.Body);
        streamer.Answer(1, "");
        Await(context, second);
        Assert.Equal("ikinci", controller.Content.Body);
    });

    [Fact]
    public void BlankLinesAloneDoNotOpenTheHud() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var task = controller.Trigger();
        context.Drain();

        streamer.Writer(0).TryWrite(new StreamEvent.TextDelta("\n\n"));
        context.Drain();
        Assert.False(_display.Visible);
        streamer.Writer(0).TryWrite(new StreamEvent.TextDelta("metin"));
        context.Drain();
        Assert.True(_display.Visible);
        Assert.Equal(["metin"], _display.History.Where(c => c.Phase == HudPhase.Streaming).Select(c => c.Body));

        streamer.Answer(0, "");
        Await(context, task);
        Assert.Equal("metin", controller.Content.Body);
    });

    [Fact]
    public void AutoShowRevealsErrors() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("x"),
            new FakeCapturer(new GlanceError.CaptureFailed("15 saniye içinde tamamlanmadı")), AutoShow);
        Await(context, controller.Trigger());
        Assert.True(_display.Visible);
        Assert.Contains("Ekran yakalanamadı", controller.Content.Body);
        Assert.Equal([10.0], _scheduler.Pending);
    });

    [Fact]
    public void AutoShowRevealsAMissingKeyAtOnce() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("x"), config: AutoShow, apiKey: null);
        Await(context, controller.Trigger());
        Assert.True(_display.Visible);
        Assert.Contains("API anahtarı bulunamadı", controller.Content.Body);
    });

    [Fact]
    public void AutoShowRevealsAnEmptyAnswer() => Within(context =>
    {
        var streamer = new ScriptedStreamer([new StreamEvent.MessageDelta("end_turn", null), new StreamEvent.MessageStop()]);
        var controller = MakeController(streamer, config: AutoShow);
        Await(context, controller.Trigger());
        Assert.True(_display.Visible);
        Assert.Equal(UIText.EmptyAnswer, controller.Content.Body);
    });

    [Fact]
    public void UnexpectedCancellationStillEndsTheRequest() => Within(context =>
    {
        var controller = MakeController(
            new ScriptedStreamer([new StreamEvent.TextDelta("yarım")], new OperationCanceledException()), config: AutoShow);
        Await(context, controller.Trigger());
        Assert.True(_display.Visible);
        Assert.Equal(HudPhase.Failed, controller.Content.Phase);
        Assert.StartsWith("yarım", controller.Content.Body);
        Assert.Contains(UIText.Incomplete, controller.Content.Body);
        Assert.Equal([10.0], _scheduler.Pending);
    });

    [Fact]
    public void AutoHideCanBeTurnedOff() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("metin"), config: AutoShow with { AutoHideSeconds = 0 });
        Await(context, controller.Trigger());
        Assert.Empty(_scheduler.Scheduled);
        Assert.True(_display.Visible);
    });

    [Fact]
    public void AutoHideUsesConfiguredSeconds() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("metin"), config: AutoShow with { AutoHideSeconds = 25 });
        Await(context, controller.Trigger());
        Assert.Equal([25.0], _scheduler.Pending);
    });

    [Fact]
    public void ManualShowCancelsAutoHide() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("metin"), config: AutoShow);
        Await(context, controller.Trigger());
        Assert.Equal([10.0], _scheduler.Pending);

        controller.ToggleVisibility(); // hide
        controller.ToggleVisibility(); // show again, pinned
        Assert.Empty(_scheduler.Pending);
        _scheduler.FireAll();
        Assert.True(_display.Visible);
    });

    [Fact]
    public void ManualShowDuringStreamingKeepsItUpAfterwards() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var task = controller.Trigger();
        context.Drain();
        streamer.Writer(0).TryWrite(new StreamEvent.TextDelta("ilk"));
        context.Drain();
        Assert.True(_display.Visible);

        controller.ToggleVisibility(); // hide
        controller.ToggleVisibility(); // show again: pinned
        streamer.Answer(0, " bitti");
        Await(context, task);

        Assert.Equal("ilk bitti", controller.Content.Body);
        Assert.Empty(_scheduler.Pending);
        _scheduler.FireAll();
        Assert.True(_display.Visible);
    });

    [Fact]
    public void HidingMidStreamKeepsItHidden() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var task = controller.Trigger();
        context.Drain();
        streamer.Writer(0).TryWrite(new StreamEvent.TextDelta("arka planda"));
        context.Drain();
        Assert.True(_display.Visible);

        controller.ToggleVisibility();
        streamer.Answer(0, " geldi");
        Await(context, task);

        Assert.False(_display.Visible);
        Assert.Empty(_scheduler.Pending);
        Assert.Equal("arka planda geldi", controller.Content.Body);
        controller.ToggleVisibility();
        Assert.True(_display.Visible);
    });

    [Fact]
    public void HidingAgainWhileWaitingIsRespected() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, config: AutoShow);
        var task = controller.Trigger();
        controller.ToggleVisibility(); // show the placeholder
        controller.ToggleVisibility(); // and hide it again: the user wants it out of the way

        context.Drain();
        Assert.Equal(1, streamer.Count);
        streamer.Answer(0, "sessizce");
        Await(context, task);
        Assert.False(_display.Visible);
        Assert.Equal("sessizce", controller.Content.Body);
        Assert.Empty(_scheduler.Pending);
    });

    // MARK: Content

    [Fact]
    public void TruncatedAnswerIsMarked() => Within(context =>
    {
        var streamer = new ScriptedStreamer([new StreamEvent.TextDelta("uzun yanıt"), new StreamEvent.MessageDelta("max_tokens", null), new StreamEvent.MessageStop()]);
        var controller = MakeController(streamer);
        Await(context, controller.Trigger());
        Assert.Equal(HudPhase.Done, controller.Content.Phase);
        Assert.StartsWith("uzun yanıt", controller.Content.Body);
        Assert.Contains(UIText.TruncatedNote, controller.Content.Body);
    });

    [Fact]
    public void RefusalReplacesPartialText() => Within(context =>
    {
        var streamer = new ScriptedStreamer([new StreamEvent.TextDelta("yarım"), new StreamEvent.MessageDelta("refusal", "cyber"), new StreamEvent.MessageStop()]);
        var controller = MakeController(streamer);
        Await(context, controller.Trigger());
        Assert.Equal(HudPhase.Failed, controller.Content.Phase);
        Assert.DoesNotContain("yarım", controller.Content.Body);
        Assert.Contains("cyber", controller.Content.Body);
    });

    [Fact]
    public void BrokenConfigWarningAccompaniesFailures() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("x"), apiKey: null, warning: "Ayar dosyası okunamadı");
        Await(context, controller.Trigger());
        Assert.StartsWith("Ayar dosyası okunamadı", controller.Content.Body);
        Assert.Contains("API anahtarı bulunamadı", controller.Content.Body);
    });

    [Fact]
    public void BrokenConfigWarningPrecedesTheAnswer() => Within(context =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("metin"), warning: "Ayar dosyası okunamadı");
        Await(context, controller.Trigger());
        // In the body, because the footer is hidden by default.
        Assert.Equal($"⚠ {UIText.ConfigWarningShort}\nmetin", controller.Content.Body);
        Assert.All(_display.History.Where(c => c.Phase == HudPhase.Streaming), c => Assert.StartsWith("⚠ ", c.Body));
    });

    // MARK: Overlapping requests

    [Fact]
    public void NewTriggerCancelsAndIgnoresTheOlderRequest() => Within(context =>
    {
        var capturer = new FakeCapturer();
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, capturer, AutoShow);

        var first = controller.Trigger();
        context.Drain();
        Assert.Equal(1, streamer.Count);
        var second = controller.Trigger();
        context.Drain();
        Assert.Equal(2, streamer.Count);
        // The superseded stream is dropped (which cancels its HTTP request) before it answers.
        Assert.True(streamer.IsTerminated(0));

        streamer.Answer(1, "yeni");
        Await(context, second);
        streamer.Answer(0, "eski"); // the old answer arrives last and must lose
        Await(context, first);

        Assert.Equal(2, capturer.Calls);
        Assert.Equal("yeni", controller.Content.Body);
        Assert.DoesNotContain(_display.History, c => c.Body.Contains("eski"));
        Assert.DoesNotContain(_display.History, c => c.Phase == HudPhase.Failed);
        Assert.Equal([10.0], _scheduler.Pending);
    });

    [Fact]
    public void CaptureFinishingAfterANewTriggerIsDropped() => Within(context =>
    {
        var capturer = new GatedCapturer();
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer, capturer);

        var first = controller.Trigger();
        context.Drain();
        Assert.Equal(1, capturer.Started);
        var second = controller.Trigger();
        context.Drain();
        Assert.Equal(2, capturer.Started);

        capturer.Release(1);
        context.Drain();
        Assert.Equal(1, streamer.Count);
        capturer.Release(0); // the superseded capture completes last
        Await(context, first);
        Assert.Equal(1, streamer.Count);
        Assert.DoesNotContain(_display.History, c => c.Phase == HudPhase.Failed);

        streamer.Answer(0, "güncel");
        Await(context, second);
        Assert.Equal("güncel", controller.Content.Body);
    });

    // MARK: Notices

    [Fact]
    public void NoticeAutoHidesButNeverInterruptsARequest() => Within(context =>
    {
        var streamer = new ManualStreamer();
        var controller = MakeController(streamer);
        controller.ShowNotice("hazır", 4);
        Assert.True(_display.Visible);
        Assert.Equal("hazır", _display.Last?.Body);
        Assert.Equal([4.0], _scheduler.Pending);

        var task = controller.Trigger();
        Assert.False(_display.Visible);
        Assert.Empty(_scheduler.Pending);
        controller.ShowNotice("araya girme", 4);
        Assert.False(_display.Visible);
        Assert.DoesNotContain(_display.History, c => c.Body == "araya girme");

        context.Drain();
        Assert.Equal(1, streamer.Count);
        streamer.Answer(0, "bitti");
        Await(context, task);
        Assert.Equal("bitti", controller.Content.Body);
    });

    // MARK: Thread affinity (Windows-specific: explicit instead of @MainActor)

    [Fact]
    public void RequiresASynchronizationContext()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            Assert.Throws<InvalidOperationException>(() => MakeController(ScriptedStreamer.Answer("x")));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void RejectsCallsFromAnotherThread() => Within(_ =>
    {
        var controller = MakeController(ScriptedStreamer.Answer("x"));
        Exception? caught = null;
        var thread = new Thread(() =>
        {
            try { controller.ToggleVisibility(); }
            catch (Exception e) { caught = e; }
        });
        thread.Start();
        thread.Join();
        Assert.IsType<InvalidOperationException>(caught);
    });
}
