using PeriDock.Application;
using PeriDock.Application.Storage;

namespace PeriDock.Tests;

[Collection(nameof(BlockingWorkerFixtures))]
public sealed class SettingsWriterTests
{
    [Fact]
    public async Task HistoryOptOutWaitsForTheNewerSavedChoiceEvenWhenWritesCoalesce()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var saved = new List<Preferences>();
        await using var writer = new SettingsWriter(new Store(value =>
        {
            saved.Add(value);
            if (saved.Count != 1) return;
            entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(5));
        }));
        writer.Schedule(new() { HistoryEnabled = true });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Task<bool> receipt;
        try
        {
            writer.Schedule(new() { HistoryEnabled = false });
            receipt = writer.ConfirmPendingAsync();
            writer.Schedule(new() { HistoryEnabled = false, Theme = ColorTheme.Ocean });
            Assert.False(receipt.IsCompleted);
        }
        finally { release.Set(); }
        Assert.True(await receipt.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, saved.Count);
        Assert.False(saved[^1].HistoryEnabled);
        Assert.Equal(ColorTheme.Ocean, saved[^1].Theme);
    }

    [Fact]
    public async Task AFailedOptOutCannotAuthorizeDeletionAndDisposalReleasesWaiters()
    {
        bool blocked = true;
        var writer = new SettingsWriter(new Store(_ => { if (blocked) throw new IOException(); }));
        writer.Schedule(new());
        Assert.False(await writer.ConfirmPendingAsync().WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(await writer.ConfirmPendingAsync());
        blocked = false;
        writer.Schedule(new());
        var last = writer.ConfirmPendingAsync();
        await writer.DisposeAsync();
        Assert.True(await last.WaitAsync(TimeSpan.FromSeconds(5)));
        writer.Schedule(new());
        Assert.False(await writer.ConfirmPendingAsync().WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task AReceiptOnlyConfirmsItsOwnSuccessfulWrite()
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var results = new List<int>();
        var worker = new LatestWriter<int>(id =>
        {
            if (id == 4) throw new IOException();
            results.Add(id);
            started.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(5));
        });
        await using (worker)
        {
            var first = worker.PublishConfirmedAsync(1);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Task<bool> third;
            try
            {
                var replaced = worker.PublishConfirmedAsync(2);
                third = worker.PublishConfirmedAsync(3);
                Assert.False(await replaced.WaitAsync(TimeSpan.FromSeconds(2)));
                Assert.False(first.IsCompleted);
            }
            finally { release.Set(); }
            Assert.True(await first);
            Assert.True(await third);
            Assert.False(await worker.PublishConfirmedAsync(4));
            Assert.True(await worker.PublishConfirmedAsync(5));
        }
        Assert.Equal([1, 3, 5], results);
        Assert.False(await worker.PublishConfirmedAsync(6));
    }

    private sealed class Store(Action<Preferences> save) : ISettingsStore
    {
        public LoadedSettings Load() => new(new(), LoadStatus.New);
        public void Save(Preferences value) => save(value);
    }

    [Fact]
    public async Task PendingSettingsAreIsolatedAndEventuallyWrittenWithoutExit()
    {
        var saved = new TaskCompletionSource<Preferences>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var writer = new SettingsWriter(new Store(value => saved.TrySetResult(value)));
        var settings = new Preferences();
        settings.Devices["device"] = new("已保存");
        writer.Schedule(settings);
        settings.Devices.Clear();
        var stored = await saved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("已保存", stored.For("device").Alias);
    }

    [Fact]
    public async Task AFailedSaveAndUnavailableUiDoNotBlockTheFinalSnapshot()
    {
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Preferences? saved = null;
        var writer = new SettingsWriter(new Store(value =>
        {
            if (value.Pinned == "first") throw new IOException();
            saved = value;
        }));
        writer.Failed += () =>
        {
            failed.TrySetResult();
            throw new ObjectDisposedException("test UI");
        };
        await using (writer)
        {
            writer.Schedule(new() { Pinned = "first" });
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            writer.Schedule(new() { Pinned = "last" });
        }
        Assert.Equal("last", saved?.Pinned);
    }

    [Fact]
    public async Task LatestValueIsFlushedEvenWhilePreviousWriteIsInFlight()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var order = new List<string?>();
        var writer = new SettingsWriter(new Store(value =>
        {
            order.Add(value.Pinned);
            entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(5));
        }));
        await using (writer)
        {
            writer.Schedule(new() { Pinned = "first" });
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            try
            {
                for (int i = 0; i < 100; i++) writer.Schedule(new() { Pinned = "intermediate" });
                writer.Schedule(new() { Pinned = "last" });
            }
            finally { release.Set(); }
        }
        Assert.Equal(["first", "last"], order);
    }
}
