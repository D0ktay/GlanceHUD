using GlanceCore;

namespace GlanceCore.Tests;

public class TimeoutTests
{
    private static readonly GlanceError TimedOut = new GlanceError.CaptureFailed("süre doldu");

    [Fact(Timeout = 60_000)]
    public async Task ReturnsTheValueWhenFastEnough()
    {
        var value = await TimeoutGuard.RunAsync(5, TimedOut, _ => Task.FromResult(42));
        Assert.Equal(42, value);
    }

    /// <summary>Waits for the late result and a little beyond, so a second completion would surface.</summary>
    private static async Task WaitForLateResult(Counter finished)
    {
        for (var i = 0; i < 400 && finished.Value == 0; i++) await Task.Delay(5);
        await Task.Delay(50);
    }

    [Fact(Timeout = 60_000)]
    public async Task GivesUpOnTimeAndDropsTheLateValue()
    {
        var finished = new Counter();
        var error = await Assert.ThrowsAsync<GlanceException>(() =>
            TimeoutGuard.RunAsync(0.05, TimedOut, async _ =>
            {
                // A stuck call that ignores cancellation and only finishes after the deadline.
                await Task.Delay(300, CancellationToken.None);
                finished.Increment();
                return 1;
            }));
        Assert.Equal(TimedOut, error.Error);
        await WaitForLateResult(finished);
        Assert.Equal(1, finished.Value);
    }

    [Fact(Timeout = 60_000)]
    public async Task DropsALateFailureToo()
    {
        var finished = new Counter();
        var error = await Assert.ThrowsAsync<GlanceException>(() =>
            TimeoutGuard.RunAsync<int>(0.05, TimedOut, async _ =>
            {
                await Task.Delay(300, CancellationToken.None);
                finished.Increment();
                throw new GlanceException(new GlanceError.CaptureFailed("geç"));
            }));
        Assert.Equal(TimedOut, error.Error);
        await WaitForLateResult(finished);
        Assert.Equal(1, finished.Value);
    }

    [Fact(Timeout = 60_000)]
    public async Task PassesOperationErrorsThrough()
    {
        var error = await Assert.ThrowsAsync<GlanceException>(() =>
            TimeoutGuard.RunAsync<int>(5, TimedOut, _ => throw new GlanceException(new GlanceError.CaptureFailed("x"))));
        Assert.Equal(new GlanceError.CaptureFailed("x"), error.Error);
    }

    [Fact(Timeout = 60_000)]
    public async Task TheOperationSeesTheDeadline()
    {
        var sawCancel = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Assert.ThrowsAsync<GlanceException>(() =>
            TimeoutGuard.RunAsync(0.05, TimedOut, async token =>
            {
                token.Register(() => sawCancel.TrySetResult(true));
                await Task.Delay(500, CancellationToken.None);
                return 0;
            }));
        Assert.True(await sawCancel.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void OnlyTheFirstResultCounts()
    {
        var once = new ResumeOnce();
        Assert.True(once.Claim());
        Assert.False(once.Claim());
        Assert.False(once.Claim());
    }
}
