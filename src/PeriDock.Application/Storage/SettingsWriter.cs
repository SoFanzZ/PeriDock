using System.Threading.Channels;

namespace PeriDock.Application.Storage;

// Coalesce bursts while keeping file work off the UI and serializing atomic replacements.
public class LatestWriter<T> : IAsyncDisposable
{
    private readonly Channel<T> queue = Channel.CreateBounded<T>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true
    });
    private readonly Task worker;
    public event Action? Failed;
    public LatestWriter(Action<T> save)
    {
        worker = Task.Run(async () =>
        {
            await foreach (var snapshot in queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try { save(snapshot); }
                catch (Exception) { Failed?.Invoke(); }
            }
        });
    }

    public void Publish(T value) => queue.Writer.TryWrite(value);

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        await worker.ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

public sealed class SettingsWriter : IAsyncDisposable
{
    private readonly ISettingsStore store;
    private readonly LatestWriter<(long Id, Preferences Value)> queued;
    private readonly object io = new();
    private long sequence, saved;

    public SettingsWriter(ISettingsStore store)
    {
        this.store = store;
        queued = new(item => Write(item.Id, item.Value));
    }

    public event Action? Failed
    {
        add => queued.Failed += value;
        remove => queued.Failed -= value;
    }

    public void Schedule(Preferences value) =>
        queued.Publish((Interlocked.Increment(ref sequence), value.Copy()));

    // Called on a worker while the monitor admits no other settings changes.
    // An older queued snapshot must never overwrite an acknowledged import.
    internal void SaveImport(Preferences value) => Write(Interlocked.Increment(ref sequence), value);

    private void Write(long id, Preferences value)
    {
        lock (io)
        {
            if (id <= saved) return;
            store.Save(value);
            saved = id;
        }
    }

    public ValueTask DisposeAsync() => queued.DisposeAsync();
}
