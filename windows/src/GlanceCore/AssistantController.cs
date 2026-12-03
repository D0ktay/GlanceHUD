namespace GlanceCore;

public interface IScreenCapturing
{
    /// <summary>
    /// Captures the primary monitor (or <paramref name="cropRect"/> of it) as a JPEG. Expected to do its work off
    /// the calling thread. Failures are <see cref="GlanceException"/>s.
    /// </summary>
    Task<byte[]> CaptureJpegAsync(int maxLongEdge, double quality, CaptureRect? cropRect,
        CancellationToken cancellationToken = default);
}

/// <summary>The HUD window. Called on the UI thread only.</summary>
public interface IHudDisplaying
{
    void Render(HudContent content);
    void SetVisible(bool visible);
}

public interface ICancelToken
{
    void Cancel();
}

/// <summary>Runs an action later on the UI thread. Called on the UI thread only.</summary>
public interface IAutoHideScheduling
{
    ICancelToken Schedule(double seconds, Action action);
}

public enum HudPhase
{
    Empty,
    Waiting,
    Streaming,
    Done,
    Failed,
    Notice,
}

public sealed record HudContent(HudPhase Phase, string Body, string Footer)
{
    /// <summary>Body is a hint rather than an answer, so the HUD draws it dimmed.</summary>
    public bool IsPlaceholder => Phase is HudPhase.Empty or HudPhase.Waiting;

    public static HudContent Empty { get; } = new(HudPhase.Empty, UIText.NoResponseYet, UIText.FooterIdle);
}

/// <summary>
/// Owns the HUD state: what text is held in memory, whether the window is up, and the auto-hide timer.
/// <list type="bullet">
/// <item><see cref="Trigger"/> hides whatever is on screen, captures the screen and streams the provider's answer into
/// memory. By default nothing appears by itself, not even errors: the user calls the HUD up with Ctrl+,. With
/// <c>autoShow</c> the HUD appears with the first words of the answer (or with an error) and auto-hides when done.</item>
/// <item><see cref="ToggleVisibility"/> only shows or hides the window; it never starts a request or clears the
/// text. Showing it this way pins it, so auto-hide stays off until the next trigger.</item>
/// </list>
/// <para>
/// Thread affinity (the Swift class is <c>@MainActor</c>): create it on the UI thread, which must have a
/// <see cref="SynchronizationContext"/> (the WPF dispatcher in the app, a manual pump in the tests), and call every
/// public member there. Its awaits resume on that context, so all state changes and every call into the display
/// and scheduler happen on that one thread. Calls from another thread throw <see cref="InvalidOperationException"/>.
/// </para>
/// </summary>
public sealed class AssistantController
{
    public sealed record Settings(AppConfig Config, string? ApiKey, string? Warning = null);

    public HudContent Content { get; private set; } = HudContent.Empty;
    public bool IsVisible { get; private set; }

    private readonly IScreenCapturing _capturer;
    private readonly IResponseStreaming _streamer;
    private readonly IHudDisplaying _display;
    private readonly IAutoHideScheduling _scheduler;
    private readonly Func<Settings> _settings;
    private readonly int _uiThreadId;

    private bool _isPinned;
    private bool _isRequestRunning;
    /// <summary>Set by a trigger; the HUD shows itself when the answer starts unless the user toggled it meanwhile.</summary>
    private bool _revealsWhenAnswerStarts;
    private int _generation;
    private CancellationTokenSource? _requestCancel;
    private ICancelToken? _autoHideToken;
    private double _autoHideSeconds = AppConfig.Default.AutoHideSeconds;
    private string? _configWarning;

    public AssistantController(
        IScreenCapturing capturer,
        IResponseStreaming streamer,
        IHudDisplaying display,
        IAutoHideScheduling scheduler,
        Func<Settings> settings)
    {
        if (SynchronizationContext.Current is null)
            throw new InvalidOperationException(
                "AssistantController must be created on a UI thread with a SynchronizationContext.");
        _uiThreadId = Environment.CurrentManagedThreadId;
        _capturer = capturer;
        _streamer = streamer;
        _display = display;
        _scheduler = scheduler;
        _settings = settings;
        display.Render(Content);
    }

    /// <summary>
    /// Starts a fresh capture-and-ask cycle, abandoning any request still in flight. The returned task never
    /// fails; it completes when this request has finished or been superseded.
    /// </summary>
    public Task Trigger()
    {
        VerifyAccess();
        _requestCancel?.Cancel();
        _requestCancel = null;
        CancelAutoHide();
        _generation++;
        var id = _generation;
        var current = _settings();
        _autoHideSeconds = current.Config.AutoHideSeconds;
        _configWarning = current.Warning;
        _isPinned = false;
        // Whatever is on screen goes away now.
        Hide();

        if (current.ApiKey is not { } apiKey)
        {
            _isRequestRunning = false;
            _revealsWhenAnswerStarts = false;
            Update(new HudContent(HudPhase.Failed, new GlanceError.MissingApiKey().UserMessage(current.Config.Provider),
                UIText.FooterFailed));
            if (current.Config.AutoShow)
            {
                Show();
                ScheduleAutoHide(_autoHideSeconds);
            }
            return Task.CompletedTask;
        }

        // What Ctrl+, shows if pressed before the answer starts, instead of the previous answer.
        Update(new HudContent(HudPhase.Waiting, UIText.Waiting, UIText.FooterWaiting(current.Config.Model)));
        _isRequestRunning = true;
        // The answer waits for Ctrl+,, unless autoShow lets it show itself once it starts arriving.
        _revealsWhenAnswerStarts = current.Config.AutoShow;
        var cancel = new CancellationTokenSource();
        _requestCancel = cancel;
        return RunAsync(id, current.Config, apiKey, cancel);
    }

    public void ToggleVisibility()
    {
        VerifyAccess();
        CancelAutoHide();
        _revealsWhenAnswerStarts = false;
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            _isPinned = true;
            Show();
        }
    }

    /// <summary>Shows a status message (startup readiness, setup problems). Ignored while a request is running.</summary>
    public void ShowNotice(string text, double seconds)
    {
        VerifyAccess();
        if (_isRequestRunning) return;
        CancelAutoHide();
        _isPinned = false;
        Update(new HudContent(HudPhase.Notice, text, UIText.FooterNotice));
        Show();
        ScheduleAutoHide(seconds);
    }

    private async Task RunAsync(int id, AppConfig config, string apiKey, CancellationTokenSource cancel)
    {
        var accumulator = new StreamAccumulator();
        var token = cancel.Token;
        try
        {
            // Like Swift's `Task { }`: the work starts after Trigger() has returned, on this thread's context.
            await Task.Yield();
            var jpeg = await _capturer.CaptureJpegAsync(config.MaxImageLongEdge, config.JpegQuality,
                config.CaptureRect, token);
            if (id != _generation) return;

            // Leaving the loop early (return) disposes the enumerator, which ends the HTTP request.
            await foreach (var streamEvent in _streamer.StreamAsync(jpeg, config, apiKey, token))
            {
                if (id != _generation) return;
                accumulator.Apply(streamEvent);
                // Leading blank lines would open a nearly empty HUD; wait for real text.
                var visibleText = accumulator.Text.Trim();
                if (visibleText.Length > 0)
                {
                    Update(new HudContent(HudPhase.Streaming, visibleText,
                        UIText.FooterStreaming(accumulator.Model ?? config.Model)));
                    RevealIfWaiting();
                }
            }
            if (id != _generation) return;
            Finish(accumulator.Outcome, accumulator.Model ?? config.Model, config.Provider);
        }
        catch (Exception error)
        {
            // A superseded request was cancelled on purpose; a cancellation of the current one was not.
            if (id != _generation) return;
            var message = error switch
            {
                OperationCanceledException => UIText.Incomplete,
                GlanceException glance => glance.Error.UserMessage(config.Provider),
                _ => error.Message,
            };
            // Keep whatever text already arrived, as the incomplete-stream path does.
            Update(new HudContent(HudPhase.Failed, Join(accumulator.Text, message), UIText.FooterFailed));
            EndRequest();
        }
        finally
        {
            if (ReferenceEquals(_requestCancel, cancel)) _requestCancel = null;
            cancel.Dispose();
        }
    }

    private void Finish(StreamOutcome outcome, string model, Provider provider)
    {
        switch (outcome)
        {
            case StreamOutcome.Completed completed:
                var body = completed.Text.Length == 0 ? UIText.EmptyAnswer : completed.Text;
                if (completed.Truncated) body += "\n" + UIText.TruncatedNote;
                Update(new HudContent(HudPhase.Done, body, UIText.FooterDone(model)));
                break;
            case StreamOutcome.Refused refused:
                Update(new HudContent(HudPhase.Failed, UIText.Refused(refused.Category, provider), UIText.FooterFailed));
                break;
            case StreamOutcome.Failed failed:
                Update(new HudContent(HudPhase.Failed, Join(failed.PartialText, failed.Error.UserMessage(provider)),
                    UIText.FooterFailed));
                break;
            case StreamOutcome.Incomplete incomplete:
                Update(new HudContent(HudPhase.Failed, Join(incomplete.PartialText, UIText.Incomplete),
                    UIText.FooterFailed));
                break;
        }
        EndRequest();
    }

    /// <summary>Errors and empty answers never stream text, so they reveal the HUD here.</summary>
    private void EndRequest()
    {
        _isRequestRunning = false;
        RevealIfWaiting();
        ScheduleAutoHide(_autoHideSeconds);
    }

    private void RevealIfWaiting()
    {
        if (!_revealsWhenAnswerStarts) return;
        _revealsWhenAnswerStarts = false;
        Show();
    }

    private void Update(HudContent newContent)
    {
        if (_configWarning is { } warning && newContent.Phase != HudPhase.Notice)
        {
            // The body is the one part of the HUD that is always drawn (the footer is off by default).
            newContent = newContent with
            {
                Body = newContent.Phase == HudPhase.Failed
                    ? warning + "\n\n" + newContent.Body
                    : $"⚠ {UIText.ConfigWarningShort}\n" + newContent.Body,
            };
        }
        Content = newContent;
        _display.Render(newContent);
    }

    private void Show()
    {
        IsVisible = true;
        _display.SetVisible(true);
    }

    private void Hide()
    {
        IsVisible = false;
        _display.SetVisible(false);
    }

    private void ScheduleAutoHide(double seconds)
    {
        CancelAutoHide();
        if (!IsVisible || _isPinned || !(seconds > 0)) return;
        var id = _generation;
        _autoHideToken = _scheduler.Schedule(seconds, () =>
        {
            if (_generation != id || _isPinned || !IsVisible) return;
            _autoHideToken = null;
            Hide();
        });
    }

    private void CancelAutoHide()
    {
        _autoHideToken?.Cancel();
        _autoHideToken = null;
    }

    private static string Join(string partial, string message)
    {
        partial = partial.Trim();
        return partial.Length == 0 ? message : partial + "\n\n" + message;
    }

    private void VerifyAccess()
    {
        if (Environment.CurrentManagedThreadId != _uiThreadId)
            throw new InvalidOperationException("AssistantController is used from a thread other than its UI thread.");
    }
}

/// <summary>
/// Production scheduler: a <see cref="Task.Delay(TimeSpan, CancellationToken)"/> whose continuation resumes on the
/// caller's SynchronizationContext — the WPF dispatcher when called from the UI thread.
/// </summary>
public sealed class DelayScheduler : IAutoHideScheduling
{
    public ICancelToken Schedule(double seconds, Action action)
    {
        var token = new DelayToken();
        _ = RunAsync(seconds, action, token);
        return token;
    }

    private static async Task RunAsync(double seconds, Action action, DelayToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(seconds), token.Source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!token.Source.IsCancellationRequested) action();
    }

    private sealed class DelayToken : ICancelToken
    {
        public CancellationTokenSource Source { get; } = new();

        public void Cancel() => Source.Cancel();
    }
}
