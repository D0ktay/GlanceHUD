namespace GlanceCore;

public abstract record StreamOutcome
{
    private protected StreamOutcome() { }

    public sealed record Completed(string Text, bool Truncated) : StreamOutcome;
    /// <summary>A safety system declined (after any server-side fallback). Partial text must not be shown.</summary>
    public sealed record Refused(string? Category) : StreamOutcome;
    public sealed record Failed(GlanceError Error, string PartialText) : StreamOutcome;
    /// <summary>The connection ended without the provider's terminal event.</summary>
    public sealed record Incomplete(string PartialText) : StreamOutcome;
}

/// <summary>Folds stream events into the text shown so far and, at the end, an outcome.</summary>
public sealed class StreamAccumulator
{
    private readonly System.Text.StringBuilder _text = new();
    private StreamFinish? _finish;
    private GlanceError? _streamError;

    public string Text => _text.ToString();
    public string? Model { get; private set; }

    public void Apply(StreamEvent streamEvent)
    {
        switch (streamEvent)
        {
            case StreamEvent.Model model:
                Model = model.Name;
                break;
            case StreamEvent.TextDelta delta:
                _text.Append(delta.Text);
                break;
            case StreamEvent.Finished finished:
                // A refusal is final; a later terminal event does not turn it back into an answer.
                if (_finish is not StreamFinish.Refused) _finish = finished.Finish;
                break;
            case StreamEvent.Error error:
                _streamError = new GlanceError.Stream(error.Type, error.Message);
                break;
        }
    }

    public StreamOutcome Outcome => (_streamError, _finish) switch
    {
        ({ } error, _) => new StreamOutcome.Failed(error, Text),
        (_, StreamFinish.Refused refused) => new StreamOutcome.Refused(refused.Category),
        (_, null) => new StreamOutcome.Incomplete(Text),
        (_, StreamFinish.Truncated) => new StreamOutcome.Completed(Text.Trim(), true),
        _ => new StreamOutcome.Completed(Text.Trim(), false),
    };
}
