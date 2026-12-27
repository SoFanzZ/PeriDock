using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class InitialPairingTests
{
    private static readonly Endpoint Radio = HidReplay.At(0x373b, 0x1303);
    private static readonly Endpoint Cable = HidReplay.At(0x373b, 0x12f7);
    private static readonly string Initial = new('B', 32);
    private readonly Clock clock = new();
    private string? child;

    private static Preferences RoundTrip(Preferences settings)
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-initial-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            store.Save(settings);
            return store.Load().Value;
        }
        finally { directory.Delete(recursive: true); }
    }

    private TestBrand Adapter() => new((e, _) => Task.FromResult(e.Link == LinkKind.Cable
        ? Observation.Report(clock.Cell(84)) : child == null
            ? Observation.Fault(Failure.Disconnected, LinkState.Offline)
            : Observation.Report(clock.Cell(79)) with { BindingToken = child }));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SingleVerifiedRadioPreservesOnlyTheFirstUnmeasuredPlaceholder(bool restart)
    {
        var options = new DeviceSettings("书桌鼠标", Low: 35, ShowOnTaskbar: true, TaskbarColor: 0x998877);
        var initial = new Preferences();
        initial.PanelPositions[Radio.Id] = new(Connected: 3);
        await using var first = new DeviceMonitor(new Inventory(Radio), [Adapter()], initial, clock);
        await first.RefreshAsync();
        first.Configure(Radio.Id, options);
        first.Pin(Radio.Id);
        await using var second = restart ? new DeviceMonitor(new Inventory(Radio), [Adapter()], RoundTrip(first.Settings), clock) : null;
        var monitor = second ?? first;
        child = Initial;
        clock.Advance();
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.True(card.Active.ResolvedPlaceholder);
        Assert.Equal(options, card.Options);
        Assert.True(card.Pinned);
        Assert.Equal(3, monitor.Settings.PanelPositions[card.Id].Connected);
        Assert.False(card.CanSplit);
        var saved = RoundTrip(monitor.Settings);
        Assert.Empty(saved.Groups);
        Assert.DoesNotContain(Radio.Id, saved.Devices.Keys);
        Assert.DoesNotContain(Radio.Id, saved.KnownConnections.Keys);
        Assert.Equal(options, saved.For(card.Id));
        Assert.Empty(saved.ReadingChoices);
        await using var next = new DeviceMonitor(new Inventory(Radio), [Adapter()], saved, clock);
        await next.RefreshAsync(true);
        Assert.Equal(options, Assert.Single(next.Snapshot()).Options);
        child = new string('C', 32);
        clock.Advance();
        await next.RefreshAsync(true);
        var replacement = Assert.Single(next.Snapshot());
        Assert.False(replacement.Active.ResolvedPlaceholder);
        Assert.False(replacement.Pinned);
        Assert.Equal(new DeviceSettings(), replacement.Options);
        Assert.Equal(options, next.Settings.For(card.Id));
    }

    [Theory]
    [InlineData("prior")]
    [InlineData("state")]
    [InlineData("alert")]
    [InlineData("orphan")]
    [InlineData("choice")]
    public async Task StandaloneResolutionRefusesPriorOrConflictingEvidence(string conflict)
    {
        var settings = new Preferences { Pinned = Radio.Id };
        settings.Devices[Radio.Id] = new("原设置", Low: 35);
        string prior = (Radio.Key with { Child = new string('C', 32) }).Id;
        switch (conflict)
        {
            case "prior": settings.PanelPositions[prior] = new(Connected: 1); break;
            case "state": settings.Last[Radio.Id] = [new(clock.Cell(58), clock.GetUtcNow())]; break;
            case "alert": settings.Alerts[Radio.Id + "/main"] = AlertSeverity.Low; break;
            case "orphan": settings.Groups[Cable.Id] = Radio.Id; break;
            case "choice": settings.ReadingChoices[Radio.Id] = new(new string('F', 64), true); break;
        }
        child = Initial;
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [Adapter()], settings, clock);
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.False(card.Active.ResolvedPlaceholder);
        Assert.Equal(20, card.Options.Low);
        Assert.False(card.Pinned);
        Assert.Equal(35, monitor.Settings.For(Radio.Id).Low);
        Assert.DoesNotContain(card.Id, monitor.Settings.ReadingChoices.Keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FirstVerifiedOwnerAfterManualLinkKeepsOneCardAndUndo(bool radioFirst)
    {
        var initial = radioFirst ? Radio.Id : Cable.Id;
        var second = radioFirst ? Cable.Id : Radio.Id;
        var preferences = new DeviceSettings("办公鼠标", Low: 35, ShowOnTaskbar: true);
        await using var monitor = new DeviceMonitor(new Inventory(Radio, Cable), [Adapter()], new(), clock);
        await monitor.RefreshAsync();
        monitor.Configure(initial, preferences);
        monitor.Pin(initial);
        Assert.True(monitor.TryMerge(initial, second));
        Assert.Single(monitor.Snapshot());
        clock.AdvanceSeconds(8);
        child = Initial;
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.True(card.Pinned);
        Assert.Equal(preferences, card.Options);
        Assert.Equal(2, card.BoundConnections.Count);
        Assert.Equal(0, card.UndiscoveredChannels);
        Assert.False(monitor.Settings.Groups.ContainsKey(Radio.Id));
        Assert.True(monitor.TryUndoBinding(out _));
        var current = (Radio.Key with { Child = Initial }).Id;
        Assert.Equal(preferences, monitor.Settings.For(radioFirst ? current : Cable.Id));
        Assert.Equal(radioFirst ? current : Cable.Id, monitor.Settings.Pinned);
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.Empty(monitor.Settings.Groups);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnExistingSampleOrAPastOwnerPreventsAutomaticBindingMigration(bool previousChild)
    {
        var saved = new Preferences();
        saved.Groups[Radio.Id] = saved.Groups[Cable.Id] = Cable.Id;
        saved.Devices[Cable.Id] = new("原设备", Low: 38);
        var past = previousChild ? Radio.Key with { Child = new string('D', 32) } : Radio.Key;
        saved.Last[past.Id] = [new(clock.Cell(48), clock.GetUtcNow())];
        child = Initial;
        await using var m = new DeviceMonitor(new Inventory(Radio, Cable), [Adapter()], saved, clock);
        await m.RefreshAsync();
        var mouse = m.Snapshot().Single(c => c.Device.Key.Child == child);
        Assert.False(mouse.CanSplit);
        Assert.Equal(20, mouse.Options.Low);
        Assert.Equal(38, m.Settings.For(Cable.Id).Low);
        Assert.Equal(48, Assert.Single(m.Settings.Last[past.Id]).Value.Percent);
    }

    [Fact]
    public async Task AnAlertAloneCanPreserveTheRecordOfAnEarlierOwner()
    {
        var saved = new Preferences();
        saved.Groups[Radio.Id] = saved.Groups[Cable.Id] = Cable.Id;
        saved.Devices[Cable.Id] = new("原设备", Low: 38);
        var past = Radio.Key with { Child = new string('D', 32) };
        saved.Alerts[past.Id + "/main"] = AlertSeverity.Critical;
        child = Initial;
        await using var monitor = new DeviceMonitor(new Inventory(Radio, Cable), [Adapter()], saved, clock);
        await monitor.RefreshAsync();
        var mouse = monitor.Snapshot().Single(c => c.Device.Key.Child == child);
        Assert.False(mouse.CanSplit);
        Assert.Equal(20, mouse.Options.Low);
        Assert.Equal(38, monitor.Settings.For(Cable.Id).Low);
    }

    [Fact]
    public async Task APreviousUnpersistedReadingPreventsMovingAnAlreadyUsedReceiver()
    {
        var saved = new Preferences();
        for (int i = 0; i < 500; i++)
            saved.Last[new ChannelKey($"past-{i}", LinkKind.Cable).Id] = [new(clock.Cell(12), clock.GetUtcNow())];
        saved.Groups[Radio.Id] = saved.Groups[Cable.Id] = Cable.Id;
        saved.Devices[Cable.Id] = new("原设备", Low: 38);
        var adapter = new TestBrand((e, _) => Task.FromResult(e.Link == LinkKind.Cable
            ? Observation.Report(clock.Cell(60))
            : Observation.Report(clock.Cell(78)) with { BindingToken = child }));
        await using var monitor = new DeviceMonitor(new Inventory(Radio, Cable), [adapter], saved, clock);
        await monitor.RefreshAsync();
        Assert.DoesNotContain(Radio.Id, monitor.Settings.Last.Keys);
        Assert.Single(monitor.Snapshot());
        child = Initial;
        clock.Advance();
        await monitor.RefreshAsync(true);
        var mouse = monitor.Snapshot().Single(c => c.Device.Key.Child == child);
        Assert.False(mouse.CanSplit);
        Assert.Equal(20, mouse.Options.Low);
        Assert.Equal(38, monitor.Settings.For(Cable.Id).Low);
    }

    [Fact]
    public async Task ResolvingAfterUndoTimeoutDoesNotExtendItOrLoseNewSettings()
    {
        await using var monitor = new DeviceMonitor(new Inventory(Radio, Cable), [Adapter()], new(), clock);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(Radio.Id, Cable.Id));
        var changed = new DeviceSettings("办公鼠标", Low: 31, TaskbarColor: 0x1773C8);
        monitor.Configure(Radio.Id, changed);
        clock.AdvanceSeconds(31);
        child = Initial;
        await monitor.RefreshAsync(true);
        Assert.False(monitor.TryUndoBinding(out var review));
        Assert.Null(review);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(changed, card.Options);
        Assert.Equal(changed, RoundTrip(monitor.Settings).For(card.Id));
    }

    [Fact]
    public async Task FirstIdentityAfterOfflineLinkSurvivesRestartAndCannotMoveToAReplacementMouse()
    {
        var shared = new DeviceSettings("原设置", Low: 33, ShowOnTaskbar: true);
        var saved = new Preferences();
        await using (var m = new DeviceMonitor(new Inventory(Radio), [Adapter()], saved, clock))
        {
            await m.RefreshAsync();
            saved = RoundTrip(m.Settings);
        }
        await using (var m = new DeviceMonitor(new Inventory(Cable), [Adapter()], saved, clock))
        {
            await m.RefreshAsync();
            m.Configure(Cable.Id, shared);
            Assert.True(m.TryMerge(Cable.Id, Radio.Id));
            saved = RoundTrip(m.Settings);
        }
        child = Initial;
        await using (var m = new DeviceMonitor(new Inventory(Radio), [Adapter()], saved, clock))
        {
            await m.RefreshAsync();
            Assert.Equal(shared, Assert.Single(m.Snapshot()).Options);
            saved = RoundTrip(m.Settings);
        }
        await using var restarted = new DeviceMonitor(new Inventory(Radio, Cable), [Adapter()], saved, clock);
        await restarted.RefreshAsync();
        Assert.Equal(shared, Assert.Single(restarted.Snapshot()).Options);
        child = new string('C', 32);
        clock.Advance();
        await restarted.RefreshAsync(true);
        var replacement = restarted.Snapshot().Single(c => c.Device.Key.Child == child);
        Assert.NotEqual(shared, replacement.Options);
        Assert.False(replacement.CanSplit);
        Assert.Equal(shared, restarted.Settings.For(Cable.Id));
    }
}
