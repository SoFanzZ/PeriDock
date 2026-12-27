using System.Threading.Channels;

namespace PeriDock.Application.Storage;

// Coalesce bursts while keeping file work off the UI and serializing atomic replacements.
public class LatestWriter<T> : IAsyncDisposable
{
    private readonly record struct Item(T Value, TaskCompletionSource<bool>? Completion);
    private readonly Channel<Item> queue = Channel.CreateBounded<Item>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true
    }, static dropped => dropped.Completion?.TrySetResult(false));
    private readonly Task worker;
    private readonly TaskCompletionSource? flush;
    public event Action? Failed;
    public LatestWriter(Action<T> save) : this(save, TimeSpan.Zero) { }

    internal LatestWriter(Action<T> save, TimeSpan batch)
    {
        if (batch > TimeSpan.Zero) flush = new(TaskCreationOptions.RunContinuationsAsynchronously);
        worker = Task.Run(async () =>
        {
            while (await queue.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                // One window per burst, measured from its first item. Continuous
                // reports cannot postpone the write. One reader, one pending slot.
                if (flush is { Task.IsCompleted: false })
                    await Task.WhenAny(flush.Task, Task.Delay(batch)).ConfigureAwait(false);
                if (!queue.Reader.TryRead(out var snapshot)) continue;
                try
                {
                    save(snapshot.Value);
                    snapshot.Completion?.TrySetResult(true);
                }
                catch (Exception)
                {
                    if (snapshot.Completion != null)
                    {
                        snapshot.Completion.TrySetResult(false);
                        continue;
                    }
                    // A closing UI may no longer be able to show the error. That
                    // must not prevent a later, valid snapshot from being saved.
                    try { Failed?.Invoke(); }
                    catch (Exception) { }
                }
            }
        });
    }

    public void Publish(T value) => queue.Writer.TryWrite(new(value, null));

    // Success refers to this exact write. Replaced or rejected snapshots never
    // report success, and waiting for a dropped item cannot block shutdown.
    public Task<bool> PublishConfirmedAsync(T value)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.Writer.TryWrite(new(value, completion))) completion.TrySetResult(false);
        return completion.Task;
    }

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        flush?.TrySetResult();
        await worker.ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

public sealed class SettingsWriter : IAsyncDisposable
{
    private readonly ISettingsStore store;
    private readonly LatestWriter<(long Id, Preferences Value)> queued;
    private readonly object enqueue = new();
    private readonly object io = new();
    private long sequence, saved, attempted;
    private TaskCompletionSource? completed;
    private bool stopped;

    public SettingsWriter(ISettingsStore store)
    {
        this.store = store;
        queued = new(item => Write(item.Id, item.Value), TimeSpan.FromMilliseconds(120));
    }

    public event Action? Failed
    {
        add => queued.Failed += value;
        remove => queued.Failed -= value;
    }

    public void Schedule(Preferences value)
    {
        // Keep publication in sequence order even if one caller has far more
        // devices to copy. Never hold this lock during file I/O.
        lock (enqueue)
        {
            var snapshot = value.Copy();
            queued.Publish((Interlocked.Increment(ref sequence), snapshot));
        }
    }

    // Wait for this preference revision or a newer complete snapshot. A normal
    // telemetry save can replace the queued revision, but it cannot make a
    // failed disk operation, or an earlier write still in flight, look successful.
    public async Task<bool> ConfirmPendingAsync()
    {
        long revision = Volatile.Read(ref sequence);
        while (true)
        {
            Task wait;
            lock (enqueue)
            {
                if (attempted >= revision) return Volatile.Read(ref saved) >= revision;
                if (stopped) return false;
                wait = (completed ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            }
            await wait.ConfigureAwait(false);
        }
    }

    // Called on a worker while the monitor admits no other settings changes.
    // An older queued snapshot must never overwrite an acknowledged import.
    internal void SaveImport(Preferences value) => Write(Interlocked.Increment(ref sequence), value);

    private void Write(long id, Preferences value)
    {
        try
        {
            lock (io)
            {
                if (id <= saved) return;
                store.Save(value);
                Volatile.Write(ref saved, id);
            }
        }
        finally
        {
            lock (enqueue)
            {
                attempted = Math.Max(attempted, id);
                completed?.TrySetResult();
                completed = null;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await queued.DisposeAsync().ConfigureAwait(false);
        lock (enqueue)
        {
            stopped = true;
            completed?.TrySetResult();
            completed = null;
        }
    }
}
