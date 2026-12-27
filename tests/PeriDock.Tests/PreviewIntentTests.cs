using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class PreviewIntentTests
{
    private static readonly Endpoint Radio = new(new("radio", LinkKind.Receiver), "A", DeviceKind.Mouse,
        LinkState.Online, PreviewProtocol: true);
    private static readonly Endpoint Cable = new(new("cable", LinkKind.Cable), "B", DeviceKind.Mouse,
        LinkState.Online, PreviewProtocol: true);

    [Fact]
    public async Task StopCannotStartAnotherModeAndReplugCannotReuseADisplayedIntent()
    {
        var clock = new Clock();
        var inventory = new Inventory(Radio);
        var settings = new Preferences();
        settings.Groups[Radio.Id] = settings.Groups[Cable.Id] = Radio.Id;
        var reads = new List<string>();
        var adapter = new TestBrand((device, _) =>
        {
            reads.Add(device.Name);
            return Task.FromResult(Observation.Report(clock.Cell(73)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], settings, clock);
        PreviewIntent Visible() => PreviewIntent.From(Assert.Single(monitor.Snapshot()));

        await monitor.RefreshAsync();
        var initial = Visible();
        Assert.True(initial.Enable);
        Assert.Equal(Radio.Id, monitor.ApplyPreview(initial));
        Assert.Null(monitor.ApplyPreview(initial));
        await monitor.RefreshAsync(true);
        var stop = Visible();
        Assert.False(stop.Enable);
        inventory.Items = [Cable];
        await monitor.RefreshAsync();
        Assert.Equal(Cable.Id, Visible().Channel);
        Assert.Null(monitor.ApplyPreview(stop));
        await monitor.RefreshAsync(true);
        Assert.Equal(["A"], reads);
        Assert.True(Visible().Enable);

        var stale = Visible();
        inventory.Remove(new(Cable.BusId));
        await monitor.RefreshAsync();
        Assert.Equal(Cable.Id, Visible().Channel);
        Assert.NotEqual(stale.Session, Visible().Session);
        Assert.Null(monitor.ApplyPreview(stale));
        Assert.Null(monitor.ApplyPreview(Visible() with { Enable = false }));
        Assert.Null(monitor.ApplyPreview(Visible() with { Group = Cable.Id }));
        Assert.Null(monitor.ApplyPreview(Visible() with { Slot = 1 }));
        Assert.Equal(Radio.Id, monitor.ApplyPreview(Visible()));
        await monitor.RefreshAsync(true);
        Assert.Equal(["A", "B"], reads);
        Assert.Equal(Radio.Id, monitor.ApplyPreview(Visible()));
        Assert.True(Visible().Enable);
        Assert.Null(monitor.ApplyPreview(stale));
    }

    [Fact]
    public async Task StaleSlotCommandIsRejectedEvenWithTheSameAnchorAndUnchangedButtonLabel()
    {
        var receiver = HidReplay.At(0x046d, 0xc548);
        var inventory = new Inventory(receiver);
        await using var monitor = new DeviceMonitor(inventory, [], new(), new Clock());
        await monitor.RefreshAsync();
        PreviewIntent Fourth() => PreviewIntent.From(monitor.Snapshot().Single(c => c.Device.Id == receiver.Id), 4);
        var first = Fourth();
        Assert.Null(monitor.ApplyPreview(first with { Slot = 0 }));
        Assert.NotNull(monitor.ApplyPreview(first));
        Assert.NotNull(monitor.ApplyPreview(Fourth()));
        await monitor.RefreshAsync();
        Assert.True(Fourth().Enable);
        Assert.Null(monitor.ApplyPreview(first));
        var beforeReplacement = Fourth();
        inventory.Remove(new(receiver.BusId));
        await monitor.RefreshAsync();
        Assert.Null(monitor.ApplyPreview(beforeReplacement));
        Assert.NotNull(monitor.ApplyPreview(Fourth()));
    }

    [Fact]
    public async Task PreviewRejectsStaleIntentsAfterPauseAndWatcherRevocation()
    {
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [], new(), new Clock());
        await monitor.RefreshAsync();
        PreviewIntent Visible() => PreviewIntent.From(Assert.Single(monitor.Snapshot()));
        var start = Visible();
        monitor.RevokePreviews();
        Assert.Null(monitor.ApplyPreview(start));
        start = Visible();
        monitor.Configure(Radio.Id, new(Paused: true));
        Assert.Null(monitor.ApplyPreview(start));
        Assert.Null(monitor.ApplyPreview(Visible()));
        monitor.Configure(Radio.Id, new());
        Assert.Null(monitor.ApplyPreview(start));
        Assert.NotNull(monitor.ApplyPreview(Visible()));
        var stop = Visible();
        monitor.RevokePreviews();
        Assert.Null(monitor.ApplyPreview(stop));
        Assert.True(Visible().Enable);
    }
}
