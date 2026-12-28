using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BindingReminderTests
{
    private static readonly Endpoint Blue = new(new("blue", LinkKind.BluetoothLE), "蓝牙", DeviceKind.Mouse, LinkState.Online);
    private static readonly Endpoint Radio = new(new("radio", LinkKind.Receiver, 1), "无线", DeviceKind.Mouse,
        LinkState.Unknown, Label: "无线鼠标");
    private static readonly Endpoint Other = Blue with { Key = new("other", LinkKind.BluetoothLE) };
    private readonly Clock clock = new();
    private readonly Notifications sink = new();
    private int blueLevel = 78, radioLevel = 72;

    private DeviceMonitor Start(Inventory devices, Preferences p) =>
        new(devices, [new TestBrand((d, _) => Task.FromResult(Observation.Report(
            d == Radio ? clock.Cell(radioLevel) : clock.Cell(blueLevel, source: Origin.Gatt))))], p, clock);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public async Task SplitOrRemoveAfterUndoExpiresKeepsTheNoticeOnItsReportingChannel(
        bool remove, bool restart, bool removeOwner)
    {
        var inventory = new Inventory(Blue, Radio, Other);
        var primary = removeOwner ? Radio.Id : Blue.Id;
        var secondary = removeOwner ? Blue.Id : Radio.Id;
        var folder = Directory.CreateTempSubdirectory("PeriDock-split-");
        try
        {
            var store = new JsonSettings(folder.FullName);
            await using var original = Start(inventory, new());
            await original.RefreshAsync(true);
            if (remove) Assert.True(original.TryMerge(primary, Other.Id));
            Assert.True(original.TryMerge(primary, secondary));
            inventory.Items = [Radio];
            clock.AdvanceSeconds(32);
            radioLevel = 8;
            await original.RefreshAsync(true);
            original.ReviewReminders(sink);
            Assert.Equal(primary, Assert.Single(sink.Sent).DeviceId);
            store.Save(original.Settings);
            await using var resumed = restart ? Start(inventory, store.Load().Value) : null;
            if (resumed != null) await resumed.RefreshAsync(true);
            var monitor = resumed ?? original;
            if (remove) Assert.True(monitor.TryDetach(primary, Radio.Id));
            else monitor.Split(primary);
            Assert.Equal(Radio.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
            store.Save(monitor.Settings);
            inventory.Items = [Blue, Radio];
            blueLevel = 7;
            clock.AdvanceSeconds(2);
            await using var after = Start(inventory, store.Load().Value);
            await after.RefreshAsync(true);
            after.ReviewReminders(sink);
            Assert.Equal([8, 7], sink.Sent.Select(a => a.Percent));
            Assert.Equal(after.Snapshot().Single(c => c.Device.Id == Blue.Id).Id, sink.Sent[1].DeviceId);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task SplitRearmsOnlyTheMemberThatRecoveredWhileGrouped()
    {
        var inventory = new Inventory(Blue, Radio);
        blueLevel = 9;
        radioLevel = 8;
        await using var monitor = Start(inventory, new());
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(2, sink.Sent.Count);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Radio];
        clock.AdvanceSeconds(32);
        radioLevel = 60;
        await monitor.RefreshAsync(true);
        monitor.Split(Blue.Id);
        Assert.Equal(Blue.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
        inventory.Items = [Blue, Radio];
        radioLevel = 6;
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(3, sink.Sent.Count);
        Assert.Equal(6, sink.Sent.Last().Percent);
    }

    [Fact]
    public async Task RebindingALegacyGroupPreservesItsSavedOwnerEvenWhenAnotherModeIsVisible()
    {
        var legacy = new Preferences
        {
            Groups = { [Blue.Id] = Blue.Id, [Radio.Id] = Blue.Id },
            Alerts = { [Blue.Id + "/main"] = AlertSeverity.Critical }
        };
        radioLevel = 8;
        blueLevel = 7;
        var inventory = new Inventory(Radio, Other);
        await using var monitor = Start(inventory, legacy);
        await monitor.RefreshAsync(true);
        Assert.True(monitor.TryMerge(Other.Id, Blue.Id));
        inventory.Items = [Radio];
        clock.AdvanceSeconds(32);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        await using var restarted = Start(inventory, monitor.Settings);
        await restarted.RefreshAsync(true);
        restarted.Split(Other.Id);
        Assert.Equal(Blue.Id + "/main", Assert.Single(restarted.Settings.Alerts).Key);
        Assert.Empty(restarted.Settings.BoundAlerts);
        inventory.Items = [Blue, Other];
        clock.AdvanceSeconds(1);
        await restarted.RefreshAsync(true);
        restarted.ReviewReminders(sink);
        Assert.Equal(Other.Id, Assert.Single(sink.Sent).DeviceId);
    }

    [Fact]
    public async Task MergingAnExistingGroupAsTheSecondaryLeavesNoPhantomAlertOnItsOldOwner()
    {
        var inventory = new Inventory(Blue, Radio, Other);
        await using var monitor = Start(inventory, new());
        await monitor.RefreshAsync(true);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Radio, Other];
        radioLevel = 8;
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(8, Assert.Single(sink.Sent).Percent);
        Assert.True(monitor.TryMerge(Other.Id, Blue.Id));
        inventory.Items = [Radio];
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Single(sink.Sent);
        monitor.Split(Other.Id);
        Assert.Equal(Radio.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
        Assert.Empty(monitor.Settings.BoundAlerts);
    }

    [Fact]
    public async Task SplitRemembersOnlyAcceptedBatteryPartsAndNotRejectedNotifications()
    {
        var inventory = new Inventory(Blue, Radio);
        await using var monitor = new DeviceMonitor(inventory, [new TestBrand((_, _) =>
            Task.FromResult(Observation.Report(clock.Cell(8, "left"), clock.Cell(17, "right"))))], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Radio];
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        sink.Available = false;
        monitor.ReviewReminders(sink);
        Assert.Empty(monitor.Settings.BoundAlerts);
        sink.Available = true;
        monitor.ReviewReminders(sink);
        Assert.Equal(2, sink.Sent.Count);
        monitor.Split(Blue.Id);
        Assert.Equal(AlertSeverity.Critical, monitor.Settings.Alerts[Radio.Id + "/left"]);
        Assert.Equal(AlertSeverity.Low, monitor.Settings.Alerts[Radio.Id + "/right"]);
        Assert.Equal(2, monitor.Settings.Alerts.Count);
        Assert.Empty(monitor.Settings.BoundAlerts);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UndoKeepsASuccessfulNoticeWithTheReportingSideAcrossRestart(bool radioFirst, bool edit)
    {
        var inventory = new Inventory(Blue, Radio);
        var primary = (radioFirst ? Radio : Blue).Id;
        var second = (radioFirst ? Blue : Radio).Id;
        var folder = Directory.CreateTempSubdirectory("PeriDock-alert-");
        try
        {
            var store = new JsonSettings(folder.FullName);
            await using (var monitor = Start(inventory, new()))
            {
                await monitor.RefreshAsync(true);
                Assert.True(monitor.TryMerge(primary, second));
                if (edit) monitor.Configure(primary, new(Low: 32));
                inventory.Items = [Radio];
                radioLevel = 8;
                clock.AdvanceSeconds(2);
                await monitor.RefreshAsync(true);
                monitor.ReviewReminders(sink);
                Assert.Equal(primary, Assert.Single(sink.Sent).DeviceId);
                if (edit)
                {
                    Assert.False(monitor.TryUndoBinding(out var review));
                    Assert.NotNull(review);
                    Assert.True(monitor.TryUndoBinding(out _, review));
                }
                else Assert.True(monitor.TryUndoBinding(out _));
                Assert.Equal(Radio.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
                store.Save(monitor.Settings);
            }
            inventory.Items = [Blue, Radio];
            blueLevel = 7;
            clock.AdvanceSeconds(2);
            await using var restarted = Start(inventory, store.Load().Value);
            await restarted.RefreshAsync(true);
            restarted.ReviewReminders(sink);
            Assert.Equal([8, 7], sink.Sent.Select(a => a.Percent));
            Assert.Equal(Blue.Id, sink.Sent[1].DeviceId);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public Task FullAlertTableCanStillSplitAndSaveBothMembers() => AtCapacity(undo: false);

    [Fact]
    public Task FullAlertTableCanStillUndoAndSaveBothMembers() => AtCapacity(undo: true);

    private async Task AtCapacity(bool undo)
    {
        var initial = new Preferences();
        for (int i = 0; i < 1998; i++) initial.Alerts[$"inactive-{i}/main"] = AlertSeverity.Low;
        initial.Alerts[Blue.Id + "/main"] = initial.Alerts[Radio.Id + "/main"] = AlertSeverity.Critical;
        var inventory = new Inventory(Blue, Radio);
        blueLevel = 9;
        radioLevel = 8;
        await using var monitor = Start(inventory, initial);
        await monitor.RefreshAsync(true);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Blue, Radio, Other];
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(2000, monitor.Settings.Alerts.Count);
        if (undo) Assert.True(monitor.TryUndoBinding(out _));
        else monitor.Split(Blue.Id);
        var folder = Directory.CreateTempSubdirectory("PeriDock-capacity-");
        try
        {
            var store = new JsonSettings(folder.FullName);
            store.Save(monitor.Settings);
            var reloaded = store.Load();
            Assert.Equal(LoadStatus.Loaded, reloaded.Status);
            Assert.Equal(2000, reloaded.Value.Alerts.Count);
            foreach (var d in inventory.Items)
                Assert.Equal(AlertSeverity.Critical, reloaded.Value.Alerts[d.Id + "/main"]);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task FirstRecoveryAfterRestartRearmsBeforeTheNextUiReview()
    {
        var settings = new Preferences();
        settings.Alerts[Blue.Id + "/main"] = AlertSeverity.Critical;
        await using var monitor = Start(new(Blue), settings);
        await monitor.RefreshAsync(true);
        Assert.Empty(monitor.Settings.Alerts);
        blueLevel = 9;
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(9, Assert.Single(sink.Sent).Percent);
    }

    [Fact]
    public async Task ASecondaryNotificationIsNotRepeatedByMergingAndSwitchingLinks()
    {
        var inventory = new Inventory(Blue, Radio);
        radioLevel = 8;
        await using var monitor = Start(inventory, new());
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Single(sink.Sent);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Radio];
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        inventory.Items = [Blue];
        blueLevel = 7;
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Single(sink.Sent);
        Assert.True(monitor.TryUndoBinding(out _));
        Assert.Equal(Radio.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
    }

    [Fact]
    public async Task RecoveringSecondaryDoesNotRearmOriginalPrimaryOnUndo()
    {
        var inventory = new Inventory(Blue, Radio);
        blueLevel = 9;
        radioLevel = 8;
        await using var monitor = Start(inventory, new());
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(2, sink.Sent.Count);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        inventory.Items = [Radio];
        radioLevel = 60;
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.True(monitor.TryUndoBinding(out _));
        Assert.Equal(Blue.Id + "/main", Assert.Single(monitor.Settings.Alerts).Key);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task HiddenMergedOwnerNeverStealsOrRetainsAPin(bool repin, bool split)
    {
        var settings = new Preferences { Pinned = Radio.Id };
        settings.Devices[Blue.Id] = new(Hidden: true);
        await using var monitor = Start(new(Blue, Radio, Other), settings);
        await monitor.RefreshAsync(true);
        Assert.True(monitor.TryMerge(Blue.Id, Radio.Id));
        Assert.Null(monitor.Settings.Pinned);
        Assert.False(monitor.Snapshot().Single(c => c.Id == Blue.Id).Pinned);
        monitor.Pin(Blue.Id);
        Assert.Null(monitor.Settings.Pinned);
        if (repin) monitor.Pin(Other.Id);
        if (split) monitor.Split(Blue.Id);
        else Assert.True(monitor.TryUndoBinding(out _));
        Assert.Equal(split ? null : repin ? Other.Id : Radio.Id, monitor.Settings.Pinned);
    }
}
