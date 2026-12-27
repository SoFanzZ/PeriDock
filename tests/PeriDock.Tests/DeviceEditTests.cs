using PeriDock.Application;
using PeriDock.Application.Services;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DeviceEditTests
{
    private readonly Clock clock = new();
    private static readonly Endpoint Radio = new(new("radio", LinkKind.Receiver), "M", DeviceKind.Mouse, LinkState.Unknown);
    private DeviceMonitor Create(params Endpoint[] endpoints) => new(new Inventory(endpoints),
        [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(60))))], new(), clock);

    [Fact]
    public async Task IndependentFieldsSurviveAStaleDetailsSaveAndCosmeticEditsDoNotPoll()
    {
        await using var monitor = Create(Radio);
        await monitor.RefreshAsync();
        var before = Assert.Single(monitor.Snapshot());
        var reasons = new List<SnapshotReason>();
        var saved = new List<Preferences>();
        monitor.SnapshotRequested += reasons.Add;
        monitor.SaveRequested += saved.Add;
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Icon(DeviceIcon.Speaker)));
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Color(0x13AACC)));
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Taskbar(true)));
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Details(before.Options,
            before.Options with { Alias = "M1", Order = 3, Hidden = true, Paused = true })));
        Assert.Equal(4, saved.Count);
        Assert.Equal(4, reasons.Count);
        Assert.All(reasons, r => Assert.Equal(SnapshotReason.Presentation, r));
        var live = Assert.Single(monitor.Snapshot());
        Assert.Equal(before.Options with { Icon = DeviceIcon.Speaker, TaskbarColor = 0x13AACC,
            ShowOnTaskbar = true, Alias = "M1", Order = 3 }, live.Options);
        Assert.True(before.Active.SameConnection(live.Active));
        Assert.Equal(60, live.Percent);
        Assert.False(monitor.HasDueReads());
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Color(0x13AACC)));
        Assert.Equal(4, saved.Count);
        Assert.Equal(4, reasons.Count);
    }

    [Fact]
    public async Task StaleThresholdPairOrAliasCannotOverwriteTheCurrentDevice()
    {
        await using var monitor = Create(Radio);
        await monitor.RefreshAsync();
        var before = Assert.Single(monitor.Snapshot());
        var live = before.Options with { Low = 30, Alias = "新名称" };
        monitor.Configure(before.Id, live);
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        Assert.False(monitor.TryEditDevice(before.Id, DeviceEdit.Details(before.Options,
            before.Options with { Critical = 5, Alias = "旧草稿" })));
        Assert.False(monitor.TryEditDevice(before.Id, DeviceEdit.Details(before.Options,
            before.Options with { Critical = 5 })));
        Assert.False(monitor.TryEditDevice(before.Id, DeviceEdit.Rename(before.Options.Alias, "旧名称")));
        Assert.False(monitor.TryEditDevice(before.Id, DeviceEdit.Color(-1)));
        Assert.False(monitor.TryEditDevice(before.Id, DeviceEdit.Icon((DeviceIcon)999)));
        Assert.Equal(0, saves);
        Assert.Equal(live, monitor.Settings.For(before.Id));
        // The stale draft touches neither the alias nor the thresholds.
        Assert.True(monitor.TryEditDevice(before.Id, DeviceEdit.Details(before.Options,
            before.Options with { Muted = true })));
        Assert.Equal(live with { Muted = true }, monitor.Settings.For(before.Id));
        Assert.Equal(1, saves);
    }

    [Fact]
    public async Task HiddenPinIsOneCommitAndCannotBeReplayed()
    {
        await using var monitor = Create(Radio);
        await monitor.RefreshAsync();
        Assert.True(monitor.TrySetHidden(Radio.Id, true));
        var before = Assert.Single(monitor.Snapshot());
        Assert.True(before.Options.Hidden);
        var saved = new List<Preferences>();
        monitor.SaveRequested += saved.Add;
        var reasons = new List<SnapshotReason>();
        monitor.SnapshotRequested += reasons.Add;
        Assert.True(monitor.TryTogglePin(before));
        Assert.False(monitor.TryTogglePin(before));
        var final = Assert.Single(saved);
        Assert.Equal(Radio.Id, final.Pinned);
        Assert.False(final.For(Radio.Id).Hidden);
        Assert.Equal(SnapshotReason.Presentation, Assert.Single(reasons));
    }

    [Fact]
    public async Task BoundGroupHasOnePreferenceOwnerAndPreservesNewerSnooze()
    {
        var cable = Radio with { Key = new("usb", LinkKind.Cable) };
        await using var monitor = Create(Radio, cable);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(Radio.Id, cable.Id));
        Assert.False(monitor.TryEditDevice(cable.Id, DeviceEdit.Color(0x808080)));
        Assert.True(monitor.TryEditDevice(Radio.Id, DeviceEdit.Pause(true)));
        monitor.Snooze(Radio.Id, TimeSpan.FromMinutes(10));
        var first = monitor.Settings.For(Radio.Id);
        monitor.Snooze(Radio.Id, TimeSpan.FromMinutes(30));
        Assert.False(monitor.TryEditDevice(Radio.Id, DeviceEdit.EndSnooze(first.SnoozeUntil)));
        var next = monitor.Settings.For(Radio.Id);
        Assert.NotEqual(first.SnoozeUntil, next.SnoozeUntil);
        Assert.True(monitor.TryEditDevice(Radio.Id, DeviceEdit.EndSnooze(next.SnoozeUntil)));
        Assert.True(monitor.TryEditDevice(Radio.Id, DeviceEdit.Rename(null, "两用")));
        var group = Assert.Single(monitor.Snapshot());
        Assert.Equal("两用", group.Title);
        Assert.Null(group.Options.SnoozeUntil);
        Assert.Equal(2, group.Channels.Count);
        Assert.All(group.Channels, member => Assert.True(member.Paused));
        Assert.DoesNotContain(cable.Id, monitor.Settings.Devices.Keys);
    }
}
