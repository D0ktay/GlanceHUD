namespace GlanceCore;

public abstract record StreamOutcome
{
    private protected StreamOutcome() { }

    public sealed record Completed(string Text, bool Truncated) : StreamOutcome;
    /// <summary>The safety classifiers declined (after any server-side fallback). Partial text must not be shown.</summary>
    public sealed record Refused(string? Category) : StreamOutcome;
    public sealed record Failed(GlanceError Error, string PartialText) : StreamOutcome;
    /// <summary>The connection ended without <c>message_stop</c>.</summary>
    public sealed record Incomplete(string PartialText) : StreamOutcome;
}

/// <summary>Folds stream events into the text shown so far and, at the end, an outcome.</summary>
public sealed class StreamAccumulator
{
    private readonly System.Text.StringBuilder _text = new();
    private string? _stopReason;
    private string? _refusalCategory;
    private GlanceError? _streamError;
    private bool _sawMessageStop;

    public string Text => _text.ToString();
    public string? Model { get; private set; }

    public void Apply(StreamEvent streamEvent)
    {
        switch (streamEvent)
        {
            case StreamEvent.MessageStart start:
                if (start.Model is not null) Model = start.Model;
                break;
            case StreamEvent.TextDelta delta:
                _text.Append(delta.Text);
                break;
            case StreamEvent.Fallback fallback:
                if (fallback.ToModel is not null) Model = fallback.ToModel;
                break;
            case StreamEvent.MessageDelta messageDelta:
                if (messageDelta.StopReason is not null) _stopReason = messageDelta.StopReason;
                if (messageDelta.RefusalCategory is not null) _refusalCategory = messageDelta.RefusalCategory;
                break;
            case StreamEvent.MessageStop:
                _sawMessageStop = true;
                break;
            case StreamEvent.Error error:
                _streamError = new GlanceError.Stream(error.Type, error.Message);
                break;
        }
    }

    public StreamOutcome Outcome
    {
        get
        {
            if (_streamError is not null) return new StreamOutcome.Failed(_streamError, Text);
            if (_stopReason == "refusal") return new StreamOutcome.Refused(_refusalCategory);
            if (!_sawMessageStop) return new StreamOutcome.Incomplete(Text);
            return new StreamOutcome.Completed(Text.Trim(), _stopReason == "max_tokens");
        }
    }
}
