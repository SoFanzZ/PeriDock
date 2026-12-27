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
