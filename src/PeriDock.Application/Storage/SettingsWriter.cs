using System.Threading.Channels;

namespace PeriDock.Application.Storage;

// Coalesce bursts while keeping file work off the UI and serializing atomic replacements.
public sealed class SettingsWriter : IAsyncDisposable
{
    private readonly Channel<Preferences> queue = Channel.CreateBounded<Preferences>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true
    });
    private readonly Task worker;
    public event Action? Failed;
    public SettingsWriter(ISettingsStore store)
    {
        worker = Task.Run(async () =>
        {
            await foreach (var snapshot in queue.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                try { store.Save(snapshot); }
                catch (Exception) { Failed?.Invoke(); }
            }
        });
    }

    public void Schedule(Preferences value) => queue.Writer.TryWrite(value.Copy());

    public async ValueTask DisposeAsync()
    {
        queue.Writer.TryComplete();
        await worker.ConfigureAwait(false);
    }
}
