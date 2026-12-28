using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Golden inputs copied from the 1.x wire formats. No OS enumeration or production profile.
public sealed class RefactorBaselineTests
{
    private static readonly Endpoint Radio = new(new("fixture", LinkKind.Receiver),
        "fixture", DeviceKind.Mouse, LinkState.Unknown);

    [Fact]
    public async Task CapturePermissionScheduleAndOfflineBoundaryOnOneClock()
    {
        var clock = new Clock();
        var inventory = new Inventory(Radio with { PreviewProtocol = true });
        var alerts = new Notifications();
        var history = new BatteryHistory(null, clock.GetUtcNow(), clock: clock);
        var probes = new List<long>();
        var adapter = new TestBrand((_, _) =>
        {
            probes.Add(clock.GetTimestamp() / TimeSpan.TicksPerSecond);
            return Task.FromResult(Observation.Report(clock.Cell(16)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        DeviceCard Capture()
        {
            var frame = monitor.ReviewReminders(alerts);
            history.Observe(frame.Cards, frame.CapturedAt);
            return Assert.Single(frame.Cards);
        }

        await monitor.RefreshAsync(true);
        Assert.Equal(Failure.PreviewDisabled, Capture().Active.Error);
        Assert.Empty(probes);
        monitor.SetPreview(Radio.Id, true);
        await monitor.RefreshAsync();
        var current = Capture();
        Assert.Equal("synthetic-test-only", adapter.Protocol);
        Assert.True(current.Active.PreviewEnabled);
        Assert.Equal(Origin.VendorHid, Assert.Single(current.Active.Current).Value.Source);
        Assert.Equal(16, current.Percent);
        Assert.Single(alerts.Sent);
        clock.AdvanceSeconds(179);
        Assert.False(monitor.HasDueReads());
        await monitor.RefreshAsync();
        Assert.Equal([0L], probes);
        clock.AdvanceSeconds(1);
        Assert.True(monitor.HasDueReads());
        await monitor.RefreshAsync();
        Assert.Equal(16, Capture().Percent);
        Assert.Equal([0L, 180L], probes);
        Assert.Single(alerts.Sent);
        inventory.Items = [];
        await monitor.RefreshAsync();
        Assert.Null(Capture().Percent);
        inventory.Items = [Radio with { PreviewProtocol = true }];
        await monitor.RefreshAsync(true);
        Assert.False(Capture().Active.PreviewEnabled);
        Assert.Equal([0L, 180L], probes);
        Assert.Single(alerts.Sent);
        Assert.Single(history.Snapshot().Series);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationOrRemovalBeatsALateSuccess(bool unplug)
    {
        var clock = new Clock();
        var inventory = new Inventory(Radio with { PreviewProtocol = true });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new TestBrand((_, _) => { started.SetResult(); return late.Task; });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(Radio.Id, true);
        var work = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        if (unplug)
        {
            inventory.Items = [];
            await monitor.RefreshAsync();
        }
        else monitor.SetPreview(Radio.Id, false);
        late.SetResult(Observation.Report(clock.Cell(4)));
        await work.WaitAsync(TimeSpan.FromSeconds(3));
        var alerts = new Notifications();
        var frame = monitor.ReviewReminders(alerts);
        var card = Assert.Single(frame.Cards);
        Assert.False(card.Active.PreviewEnabled);
        Assert.Null(card.Percent);
        Assert.Empty(card.Active.Current);
        Assert.Empty(alerts.Sent);
        Assert.False(new BatteryHistory(null, frame.CapturedAt, clock: clock).Observe(frame.Cards, frame.CapturedAt));
    }

    [Fact]
    public async Task ConflictingStatusCollectionsDoNotOpenAnOtherwiseAllowedReceiver()
    {
        var clock = new Clock();
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x373b && p.Pid == 0x1303 && !p.Preview);
        var raw = CatalogTests.Fixture(profile);
        var ports = raw.Interfaces!;
        var ambiguous = raw with { Interfaces = [.. ports, ports[0] with { HandleKey = "other" }] };
        Assert.Null(HidCatalog.Match(ambiguous, out var reason));
        Assert.Equal(UsbMatch.Ambiguous, reason);
        var transport = new HidReplay();
        await using var monitor = new DeviceMonitor(new Inventory(HidCatalog.Classify(ambiguous)),
            [new HidBatteryAdapter(transport, clock)], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.Empty(transport.Queries);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public void Schema11GroupAndV1HistoryStayReadableAcrossASave()
    {
        using var directory = new TemporaryProfile();
        var store = new JsonSettings(directory.Path);
        var history = new JsonHistory(directory.Path);
        File.WriteAllText(store.FilePath, """
            {"schema":11,"theme":"Chestnut","sort":"Custom","historyDays":30,
             "automaticReading":false,"readingChoices":{},
             "devices":{"fixture.2.-.-":{"alias":"fixture group","low":34,"critical":9,"showOnTaskbar":true,"taskbarColor":4660}},
             "groups":{"fixture.2.-.-":"fixture.2.-.-","cable.3.-.-":"fixture.2.-.-"}}
            """);
        File.WriteAllText(history.FilePath, """
            {"Series":{"755EAED3A4C5D6487DDA4E12F536FA67":[{"Second":1790816340,"Percent":73,"Phase":1,"Source":2,"BreakBefore":true}]}}
            """);
        var clock = new Clock();
        for (int pass = 0; pass < 2; pass++)
        {
            var loaded = store.Load();
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            var settings = loaded.Value;
            Assert.False(settings.AutomaticReading);
            Assert.Equal(ColorTheme.Chestnut, settings.Theme);
            Assert.Equal(ListOrder.Custom, settings.Sort);
            Assert.Equal(Radio.Id, settings.Groups["cable.3.-.-"]);
            Assert.Equal(new DeviceSettings("fixture group", Low: 34, Critical: 9, ShowOnTaskbar: true,
                TaskbarColor: 4660), settings.For(Radio.Id));
            var archive = history.Load(clock.GetUtcNow(), settings.HistoryDays, clock);
            Assert.Equal(73, Assert.Single(archive.For(Radio.Id, Cell.Main, DateTimeOffset.MinValue)).Percent);
            Assert.Empty(archive.For("cable.3.-.-", Cell.Main, DateTimeOffset.MinValue));
            store.Save(settings);
            history.Save(archive.Snapshot());
        }
    }

    private sealed class TemporaryProfile : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("peridock-baseline-");
        public string Path => directory.FullName;
        public void Dispose() => directory.Delete(true);
    }
}
