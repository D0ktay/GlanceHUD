namespace GlanceCore;

public static class TimeoutGuard
{
    /// <summary>
    /// Runs <paramref name="operation"/> on the thread pool, but throws <paramref name="timeoutError"/> (as a
    /// <see cref="GlanceException"/>) if it has not finished after <paramref name="seconds"/>. Unlike awaiting the
    /// operation with a cancellation token this returns on time even when the operation ignores cancellation
    /// (a hung GDI call can); a late result or failure is dropped. The token passed to the operation is cancelled
    /// at the deadline.
    /// </summary>
    public static async Task<T> RunAsync<T>(double seconds, GlanceError timeoutError,
        Func<CancellationToken, Task<T>> operation)
    {
        var once = new ResumeOnce();
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var operationCancel = new CancellationTokenSource();
        // Not disposed: the timer task may still read its token after this method returns.
        var timerCancel = new CancellationTokenSource();

        _ = Task.Run(async () =>
        {
            try
            {
                var value = await operation(operationCancel.Token).ConfigureAwait(false);
                if (once.Claim()) result.SetResult(value);
            }
            catch (Exception e)
            {
                if (once.Claim()) result.SetException(e);
            }
        });

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds), timerCancel.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (once.Claim())
            {
                operationCancel.Cancel();
                result.SetException(new GlanceException(timeoutError));
            }
        });

        try
        {
            return await result.Task;
        }
        finally
        {
            timerCancel.Cancel();
        }
    }
}

/// <summary>Lets exactly one of several racing callers complete a result.</summary>
internal sealed class ResumeOnce
{
    private int _claimed;

    public bool Claim() => Interlocked.Exchange(ref _claimed, 1) == 0;
}
