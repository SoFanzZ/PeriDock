using System.Text.Json;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic readings only. The monitor, JSON stores, lookup keys, group
// membership, clear guards and export paths are the same as the desktop's.
public sealed class DeviceHistoryTests
{
    private readonly Clock clock = new();
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly Endpoint Radio = new(new("test-radio", LinkKind.Receiver, 1), "mouse",
        DeviceKind.Mouse, LinkState.Online);
    private static readonly Endpoint Wired = new(new("test-data", LinkKind.Cable), "mouse",
        DeviceKind.Mouse, LinkState.Online);
    private static readonly Endpoint Bluetooth = new(new("test-bt", LinkKind.BluetoothLE), "mouse",
        DeviceKind.Mouse, LinkState.Online);

    private static Preferences Group(params Endpoint[] devices)
    {
        var settings = new Preferences();
        foreach (var d in devices) settings.Groups[d.Id] = devices[0].Id;
        return settings;
    }

    private ChannelView View(Endpoint device, params Cell[] cells)
    {
        var telemetry = new Telemetry();
        if (cells.Length > 0) Assert.True(telemetry.Apply(Observation.Report(cells), Now));
        return telemetry.View(device, false, Now);
    }

    private Cell Measured(int percent, ChargeState state = ChargeState.Discharging) =>
        clock.Cell(percent, charge: state);

    private void Observe(BatteryHistory book, params ChannelView[] channels) =>
        Assert.True(book.Observe(DeviceLayout.Cards(channels, new()), Now));

    private static string Raw(BatteryHistory book) => JsonSerializer.Serialize(book.Snapshot());

    [Fact]
    public async Task ActualBindingUndoSplitDetachRestartAndRebindDoNotRewriteASingleRecord()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-device-history-");
        try
        {
            var archive = new JsonHistory(directory.FullName);
            var profile = new JsonSettings(directory.FullName);
            var book = new BatteryHistory(null, Now);
            var inventory = new Inventory(Radio);
            var adapter = new TestBrand((d, _) => Task.FromResult(Observation.Report(d.Link switch
            {
                LinkKind.Cable => Measured(78, ChargeState.Charging),
                LinkKind.Receiver => Measured(65),
                _ => clock.Cell(73, source: Origin.Gatt, charge: ChargeState.Discharging)
            })));
            await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
            foreach (var endpoint in new[] { Radio, Wired, Bluetooth })
            {
                inventory.Items = [endpoint];
                clock.Advance(15);
                await monitor.RefreshAsync(true);
                Assert.True(book.Observe(monitor.Snapshot(), Now));
            }

            var baseline = Raw(book);
            Assert.Equal(3, book.Snapshot().Series.Count);
            archive.Save(book.Snapshot());
            byte[] original = File.ReadAllBytes(archive.FilePath);
            DeviceHistory Read(DeviceCard card) => book.ForDevice(card, Now.AddHours(-2), Now);
            Assert.True(monitor.TryMerge(Radio.Id, Wired.Id));
            var pair = Read(monitor.Snapshot().Single(c => c.Id == Radio.Id));
            Assert.Equal([65, 78], pair.Points.Select(p => (int)p.Percent));
            Assert.True(monitor.TryUndoBinding(out _));
            Assert.All(monitor.Snapshot(), c => Assert.Single(Read(c).Points));
            Assert.Equal(baseline, Raw(book));
            Assert.True(monitor.TryMerge(Radio.Id, Wired.Id));
            Assert.True(monitor.TryMerge(Radio.Id, Bluetooth.Id));
            var merged = Assert.Single(monitor.Snapshot());
            Assert.Equal([65, 78, 73], Read(merged).Points.Select(p => (int)p.Percent));
            Assert.Equal([LinkKind.Receiver, LinkKind.Cable, LinkKind.BluetoothLE], Read(merged).Links);
            Assert.All(Read(merged).Points.Skip(1), p => Assert.True(p.BreakBefore));
            Assert.False(book.Observe([merged], Now));
            Assert.Equal(baseline, Raw(book));
            profile.Save(monitor.Settings);
            var saved = profile.Load().Value;
            book = archive.Load(Now);
            book.RestoreParts(saved);
            await using var next = new DeviceMonitor(new Inventory(Wired), [], saved, clock);
            await next.RefreshAsync();
            var returned = Assert.Single(next.Snapshot());
            Assert.Null(returned.Percent);
            Assert.Equal(3, Read(returned).Points.Count);
            Assert.NotNull(next.GetHistoryClearSettings(returned));
            Assert.True(next.TryDetach(returned, Bluetooth.Id));
            Assert.Null(next.GetHistoryClearSettings(returned));
            Assert.Equal([65, 78], Read(Assert.Single(next.Snapshot())).Points.Select(p => (int)p.Percent));
            Assert.True(next.TrySplit(Assert.Single(next.Snapshot())));
            var onlyCable = Assert.Single(next.Snapshot());
            Assert.Equal(78, Assert.Single(Read(onlyCable).Points).Percent);
            var isolated = book.CopyForEdit();
            Assert.Equal(1, isolated.ClearDevice(onlyCable, next.Settings, Now));
            Assert.Equal(2, isolated.Snapshot().Series.Count);
            Assert.True(next.TryMerge(Wired.Id, Radio.Id));
            Assert.Null(next.GetHistoryClearSettings(onlyCable));
            Assert.True(next.TryMerge(Bluetooth.Id, Wired.Id));
            Assert.Equal([65, 78, 73], Read(Assert.Single(next.Snapshot())).Points.Select(p => (int)p.Percent));
            Assert.Equal(baseline, Raw(book));
            Assert.Equal(original, File.ReadAllBytes(archive.FilePath));
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void SimultaneousConflictIsOmittedAndNeverConnectsItsNeighboursOrAltersExportSources()
    {
        var book = new BatteryHistory(null, Now);
        Observe(book, View(Radio, Measured(67)));
        clock.Advance(10);
        Observe(book, View(Radio, Measured(65)), View(Wired, Measured(80, ChargeState.Charging)));
        clock.Advance(10);
        var cable = View(Wired, Measured(88, ChargeState.Charging));
        Observe(book, cable);
        var before = Raw(book);
        var card = Assert.Single(DeviceLayout.Cards([cable], Group(Wired, Radio)));
        var plot = book.ForDevice(card, Now.AddHours(-1), Now);
        Assert.Equal(1, plot.Conflicts);
        Assert.Equal([67, 88], plot.Points.Select(p => (int)p.Percent));
        Assert.True(plot.Points[^1].BreakBefore);
        var csv = LocalExport.HistoryCsv(plot.Points, LinkKind.Cable, plot.Selected.Position, plot.Links);
        Assert.Contains(",67,Discharging,VendorHid,Receiver,Main,", csv);
        Assert.Contains(",88,Charging,VendorHid,Cable,Main,1", csv);
        Assert.DoesNotContain("test-", csv);
        Assert.DoesNotContain(",65,", csv);
        Assert.Throws<InvalidDataException>(() => LocalExport.HistoryCsv(plot.Points, Radio.Link, plot.Selected.Position, []));
        Assert.Throws<InvalidDataException>(() => LocalExport.HistoryCsv(plot.Points, Radio.Link, plot.Selected.Position,
            [Radio.Link, (LinkKind)999]));
        Assert.Equal(2, book.For(Radio.Id, Cell.Main, Now.AddDays(-1)).Count);
        Assert.Equal(2, book.For(Wired.Id, Cell.Main, Now.AddDays(-1)).Count);
        Assert.Equal(before, Raw(book));
    }

    [Fact]
    public void DeduplicationDoesNotLoseASwitchInsideOneStorageBucketOrDependOnTheCurrentMode()
    {
        var book = new BatteryHistory(null, Now);
        var radio = View(Radio, Measured(60));
        var wired = View(Wired, Measured(60, ChargeState.Unknown));
        Observe(book, wired, radio);
        clock.Advance(3);
        var bt = View(Bluetooth, clock.Cell(59, source: Origin.Gatt));
        Observe(book, bt);
        var p = Group(Radio, Bluetooth, Wired);
        var a = book.ForDevice(Assert.Single(DeviceLayout.Cards([radio], p)), Now.AddDays(-1), Now);
        var b = book.ForDevice(Assert.Single(DeviceLayout.Cards([wired], p)), Now.AddDays(-1), Now);
        Assert.Equal(a.Points, b.Points);
        Assert.Equal(a.Links, b.Links);
        Assert.Equal([60, 59], a.Points.Select(x => (int)x.Percent));
        Assert.Equal([LinkKind.Receiver, LinkKind.BluetoothLE], a.Links);
        Assert.True(a.Points[1].BreakBefore);
        Assert.Equal(0, a.Conflicts);
        Assert.Equal(3, book.Snapshot().Series.Count);
    }

    [Fact]
    public void HeadsetComponentsMatchByPositionNeverByServiceIndexOrAggregate()
    {
        var book = new BatteryHistory(null, Now);
        var old = Bluetooth with { Kind = DeviceKind.Headset };
        var current = Radio with { Kind = DeviceKind.Headset };
        Cell Part(int value, string key, BatteryPosition position) => Measured(value) with { Part = key, Position = position };
        Observe(book, View(old, Part(30, "bas-0001", BatteryPosition.Left), Part(85, "bas-0002", BatteryPosition.Right),
            Part(50, "bas-0003", BatteryPosition.Case), Part(10, "bas-0004", BatteryPosition.Unspecified)));
        clock.Advance(12);
        var view = View(current, Part(25, "bas-0002", BatteryPosition.Left), Part(80, "bas-0001", BatteryPosition.Right),
            Measured(52), Part(14, "bas-0004", BatteryPosition.Unspecified));
        Observe(book, view);
        var card = Assert.Single(DeviceLayout.Cards([view], Group(old, current)));
        DeviceHistory Choose(string key) => book.ForDevice(card, Now.AddDays(-1), Now, key);
        Assert.Equal([30, 25], Choose("left").Points.Select(p => (int)p.Percent));
        Assert.Equal([85, 80], Choose("right").Points.Select(p => (int)p.Percent));
        Assert.Equal("bas-0001", Choose("right").ActivePart);
        Assert.Equal(50, Assert.Single(Choose("case").Points).Percent);
        Assert.Null(Choose("case").ActivePart);
        Assert.Equal(52, Assert.Single(Choose(Cell.Main).Points).Percent);
        var unknown = Choose(Cell.Main).Choices.Where(c => c.SeparateLink != null).ToArray();
        Assert.Equal(2, unknown.Length);
        Assert.All(unknown, u => Assert.Single(Choose(u.Key).Points));
    }

    [Fact]
    public void TimeBoundsAndReceiverOwnershipAreExactEvenForIdenticalNames()
    {
        var book = new BatteryHistory(null, Now);
        var old = Radio with { Key = Radio.Key with { Child = new string('A', 32) } };
        var replacement = Radio with { Key = Radio.Key with { Child = new string('B', 32) } };
        Observe(book, View(old, Measured(8)));
        clock.Advance(10);
        Observe(book, View(replacement, Measured(40)));
        var boundary = Now;
        clock.Advance(60);
        var cable = View(Wired, Measured(98));
        Observe(book, cable);
        var card = Assert.Single(DeviceLayout.Cards([cable], Group(Wired, replacement)));
        var before = Raw(book);
        Assert.Equal([40, 98], book.ForDevice(card, Now.AddDays(-1), Now).Points.Select(p => (int)p.Percent));
        Assert.Equal(40, Assert.Single(book.ForDevice(card, Now.AddDays(-1), boundary).Points).Percent);
        Assert.Equal(98, Assert.Single(book.ForDevice(card, boundary.AddSeconds(1), Now).Points).Percent);
        Assert.Empty(book.ForDevice(card, Now, boundary).Points);
        Assert.Equal(before, Raw(book));
    }

    [Fact]
    public void MixedKindsStayIsolatedEvenWhenTheActiveTransportIsUnclassified()
    {
        var keyboard = Bluetooth with { Kind = DeviceKind.Keyboard };
        var unknown = Wired with { Kind = DeviceKind.Other };
        var book = new BatteryHistory(null, Now);
        var mouse = View(Radio, Measured(40));
        var keys = View(keyboard, Measured(80));
        var usb = View(unknown, Measured(100));
        Observe(book, mouse, keys, usb);
        var group = Group(Radio, keyboard, unknown);
        foreach (var d in new[] { Radio, keyboard, unknown })
            group.KnownConnections[d.Id] = new(d.Kind, Vendor.Other, null);
        foreach (var active in new[] { mouse, keys, usb })
        {
            var card = Assert.Single(DeviceLayout.Cards([active], group));
            var result = book.ForDevice(card, Now.AddDays(-1), Now);
            Assert.Equal(3, result.Choices.Count);
            Assert.Equal(active.Percent, Assert.Single(result.Points).Percent);
            Assert.Equal(0, result.Conflicts);
        }
    }

    [Fact]
    public void ExactKnownMainSeriesReopensWhenLastReadingIsUnavailableAfterRestart()
    {
        var book = new BatteryHistory(null, Now);
        Observe(book, View(Radio, Measured(74)));
        var prefs = Group(Radio, Wired);
        prefs.KnownConnections[Radio.Id] = new(DeviceKind.Mouse, Vendor.Other, null);
        var archive = new BatteryHistory(book.Snapshot(), Now);
        archive.RestoreParts(prefs);
        var card = Assert.Single(DeviceLayout.Cards([View(Wired)], prefs));
        var plot = archive.ForDevice(card, Now.AddHours(-1), Now);
        Assert.Null(plot.ActivePart);
        Assert.Equal(74, Assert.Single(plot.Points).Percent);
        Assert.Equal(LinkKind.Receiver, Assert.Single(plot.Links));
        Assert.Equal(Raw(book), Raw(archive));
    }

    [Fact]
    public void HeadsetRestartPreservesAnEarlierAggregateAlongsideNewIndividualBuds()
    {
        var book = new BatteryHistory(null, Now);
        var headset = Bluetooth with { Kind = DeviceKind.Headset };
        var cable = Wired with { Kind = DeviceKind.Headset };
        Observe(book, View(headset, Measured(72)));
        clock.Advance(20);
        var latest = View(headset, Measured(63) with { Part = "left", Position = BatteryPosition.Left },
            Measured(76) with { Part = "right", Position = BatteryPosition.Right });
        Observe(book, latest);
        var prefs = Group(headset, cable);
        prefs.KnownConnections[headset.Id] = new(DeviceKind.Headset, Vendor.Other, null);
        prefs.Last[headset.Id] = latest.Last;
        var loaded = new BatteryHistory(book.Snapshot(), Now);
        loaded.RestoreParts(prefs);
        var card = Assert.Single(DeviceLayout.Cards([latest], prefs));
        var combined = loaded.ForDevice(card, Now.AddDays(-1), Now, Cell.Main);
        Assert.Equal(3, combined.Choices.Count);
        Assert.Equal(BatteryPosition.Main, combined.Selected.Position);
        Assert.Equal(72, Assert.Single(combined.Points).Percent);
        Assert.Equal(63, Assert.Single(loaded.ForDevice(card, Now.AddDays(-1), Now, "left").Points).Percent);
        Assert.Equal(76, Assert.Single(loaded.ForDevice(card, Now.AddDays(-1), Now, "right").Points).Percent);
        Assert.Equal(Raw(book), Raw(loaded));
    }

    [Fact]
    public void FullMonthCanExportMoreThanOneChannelsLimitWithoutRebucketing()
    {
        var book = new BatteryHistory(null, Now, 30);
        var radio = View(Radio, Measured(50));
        var cable = View(Wired, Measured(60, ChargeState.Charging));
        Observe(book, radio, cable);
        var seed = book.Snapshot();
        foreach (var (key, values) in seed.Series)
        {
            var first = values[0];
            seed.Series[key] = Enumerable.Range(0, 4320).Select(i => first with
            {
                Second = Now.AddDays(-30).AddMinutes(i * 10 + (first.Percent == 50 ? 0 : 5)).ToUnixTimeSeconds()
            }).ToArray();
        }
        var archive = new BatteryHistory(seed, Now, 30);
        var prefs = Group(Radio, Wired);
        prefs.Last[Radio.Id] = radio.Last;
        prefs.Last[Wired.Id] = cable.Last;
        archive.RestoreParts(prefs);
        var card = Assert.Single(DeviceLayout.Cards([radio], prefs));
        var plot = archive.ForDevice(card, Now.AddDays(-30), Now);
        Assert.Equal(8640, plot.Points.Count);
        Assert.All(plot.Points.Skip(1), point => Assert.True(point.BreakBefore));
        var export = LocalExport.HistoryCsv(plot.Points, Radio.Link, plot.Selected.Position, plot.Links);
        Assert.Equal(8641, export.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Throws<InvalidDataException>(() => LocalExport.HistoryCsv(plot.Points, Radio.Link, plot.Selected.Position));
    }

    [Fact]
    public void DirectReportOutranksCoarseBroadcastAndDoesNotInventAPercentage()
    {
        var book = new BatteryHistory(null, Now);
        var radio = View(Radio, Measured(62));
        var nearby = View(Bluetooth, clock.Cell(60, source: Origin.BluetoothAdvert) with { TenPercentSteps = true });
        Observe(book, nearby, radio);
        var card = Assert.Single(DeviceLayout.Cards([nearby], Group(Radio, Bluetooth)));
        var result = book.ForDevice(card, Now.AddDays(-1), Now);
        Assert.Equal(62, Assert.Single(result.Points).Percent);
        Assert.Equal(LinkKind.Receiver, Assert.Single(result.Links));
        Assert.Equal(60, Assert.Single(book.For(Bluetooth.Id, Cell.Main, Now.AddHours(-1))).Percent);
    }
}
