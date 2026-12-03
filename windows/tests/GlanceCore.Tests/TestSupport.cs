using GlanceCore;

namespace GlanceCore.Tests;

/// <summary>A config store in a fresh temporary directory, deleted again on dispose.</summary>
internal sealed class TempStore : IDisposable
{
    public string Directory { get; } =
        Path.Combine(Path.GetTempPath(), "GlanceHUDTests-" + Guid.NewGuid().ToString("N"));

    public ConfigStore Store { get; }

    public TempStore()
    {
        Store = new ConfigStore(Path.Combine(Directory, "config.json"));
    }

    /// <summary>Creates the directory and writes <paramref name="text"/> as the config file, byte for byte.</summary>
    public void WriteRaw(string text)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllBytes(Store.FilePath, System.Text.Encoding.UTF8.GetBytes(text));
    }

    public string ReadRaw() => File.ReadAllText(Store.FilePath, System.Text.Encoding.UTF8);

    public void Dispose()
    {
        try
        {
            if (System.IO.Directory.Exists(Directory)) System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class Counter
{
    private int _count;

    public int Value => Volatile.Read(ref _count);

    public void Increment() => Interlocked.Increment(ref _count);
}

/// <summary>
/// A single-threaded SynchronizationContext the test pumps by hand: the stand-in for the WPF dispatcher, so the
/// controller's awaits resume on the test thread in a fixed order and nothing depends on timing.
/// </summary>
internal sealed class ManualSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();
    private readonly object _lock = new();

    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_lock) _queue.Enqueue((d, state));
    }

    public override void Send(SendOrPostCallback d, object? state) => d(state);

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs queued continuations (and any they queue) until there is nothing left to do.</summary>
    public void Drain()
    {
        for (var i = 0; i < 100_000; i++)
        {
            (SendOrPostCallback Callback, object? State) item;
            lock (_lock)
            {
                if (_queue.Count == 0) return;
                item = _queue.Dequeue();
            }
            item.Callback(item.State);
        }
        throw new InvalidOperationException("The context never went idle.");
    }

    /// <summary>Runs <paramref name="body"/> with a fresh context installed on the current thread.</summary>
    public static void Run(Action<ManualSynchronizationContext> body)
    {
        var previous = Current;
        var context = new ManualSynchronizationContext();
        SetSynchronizationContext(context);
        try
        {
            body(context);
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}
