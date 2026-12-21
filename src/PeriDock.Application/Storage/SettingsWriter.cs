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

public sealed class SettingsWriter(ISettingsStore store) : LatestWriter<Preferences>(store.Save)
{
    public void Schedule(Preferences value) => Publish(value.Copy());
}
