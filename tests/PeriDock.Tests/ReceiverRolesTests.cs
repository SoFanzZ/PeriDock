using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReceiverRolesTests
{
    private static byte[] Pad(params byte[] head)
    {
        var data = new byte[64];
        head.CopyTo(data, 0);
        return data;
    }

    [Theory]
    [InlineData(0x1ace, 1, 95, DeviceKind.Keyboard)]
    [InlineData(0x1ace, 2, 28, DeviceKind.Mouse)]
    [InlineData(0x1ad0, 2, 28, DeviceKind.Mouse)]
    public async Task RoleNeedsSeparateMatchingCollectionAndConfirmedModel(int pid, int slot, int percent,
        DeviceKind kind)
    {
        var receiver = HidReplay.At(0x0b05, (ushort)pid);
        Assert.True(receiver.FixedReceiverRoles && receiver.PreviewProtocol && receiver.PollSensitive);
        Assert.Equal(2, receiver.ReceiverSlots);
        var device = receiver with { Key = receiver.Key with { Slot = slot } };
        var target = HidCatalog.Match(device)!;
        var link = HidCatalog.Request(target, StatusQuery.ReceiverLink);
        var read = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Pad(1, 0xa0), link.Payload);
        Assert.Equal(0xff02, target.PortFor(StatusQuery.ReceiverLink).Page);
        Assert.Equal(slot == 1 ? 0xff00 : 0xff01, target.PortFor(StatusQuery.Battery).Page);
        Assert.Equal(slot == 1 ? Pad(2, 0x12, 1) : Pad(3, 0x12, 7), read.Payload);
        var paired = Pad(1, 0xa0, 0, 2, 0, 0xb0, 0x1a, 2, 4, 0x65, 0x1b, 3, 5);
        var reply = slot == 1 ? Pad(2, 0x12, 1, 0, 0, 0, 95, 2, 1, 0, 20, 95)
            : Pad(3, 0x12, 7, 0, 0, 28, 99, 0, 0, 0, 1);
        Assert.True(read.IsReply(reply));
        Assert.False(read.IsReply(paired));
        var io = new HidReplay(paired, reply);
        var result = await io.ReadAsync(device);
        Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], io.Queries);
        var cell = Assert.Single(result.Cells);
        Assert.Equal(kind, result.ReportedKind);
        Assert.Equal(percent, cell.Percent);
        Assert.Equal(slot == 1 ? ChargeState.NotCharging : ChargeState.Charging, cell.Charge);
        Assert.Null(result.BindingToken);
        Assert.StartsWith("ROG ", result.ReportedModel);
        Assert.False(io.Claimed);
        Assert.Null(HidCatalog.Match(receiver with { Key = receiver.Key with { Slot = 3 } }));
    }

    [Fact]
    public async Task Azoth96NeedsAnActualPairedKeyboardOnSpeedNova()
    {
        var device = HidReplay.At(0x0b05, 0x1ad0);
        var io = new HidReplay(Pad(1, 0xa0, 0, 1, 0, 0x12, 0x1c, 2, 4),
            Pad(2, 0x12, 1, 0, 0, 0, 0x24, 2, 1, 0, 20, 0x24));
        var result = await io.ReadAsync(device);
        Assert.Equal("ROG Azoth 96 HE", result.ReportedModel);
        Assert.Equal(36, Assert.Single(result.Cells).Percent);
    }

    [Fact]
    public async Task UnknownWrongDuplicateOrUnpairedSlotsNeverGetThePowerRequest()
    {
        var device = HidReplay.At(0x0b05, 0x1ace);
        foreach (var pairs in new[]
        {
            Pad(1, 0xa0), Pad(1, 0xff, 0xaa), Pad(1, 0xa0, 0, 1, 0, 0x65, 0x1b, 3, 5),
            Pad(1, 0xa0, 0, 1, 0, 0x65, 0x1b, 2, 4), Pad(1, 0xa0, 0, 1, 0, 0xb0, 0x1a, 2, 5),
            Pad(1, 0xa0, 0, 2, 0, 0xb0, 0x1a, 2, 4, 0x85, 0x1a, 2, 4),
            Pad(1, 0xa0, 0, 1, 0, 0xb0, 0x1a, 2, 4, 0x85, 0x1a, 2, 4),
            Pad(1, 0xa0, 0, 1, 0, 1, 1, 2, 4), Pad(1, 0xa0, 0, 255), new byte[3]
        })
        {
            var io = new HidReplay(pairs);
            var response = await io.ReadAsync(device);
            Assert.Empty(response.Cells);
            Assert.Equal(pairs[1] == 0xff, response.Stage == ReadStage.DeviceRejected);
            Assert.Equal(StatusQuery.ReceiverLink, Assert.Single(io.Queries));
            Assert.False(io.Claimed);
        }
    }

    [Fact]
    public async Task FalchionHasItsOwnOffsetAndSleepIsNotZero()
    {
        var device = HidReplay.At(0x0b05, 0x1ace);
        var pairs = Pad(1, 0xa0, 0, 1, 0, 6, 0x1b, 2, 4);
        var good = new HidReplay(pairs, Pad(2, 0x12, 1, 0, 0, 0, 42, 0, 0, 1, 0, 68));
        Assert.Equal(68, Assert.Single((await good.ReadAsync(device)).Cells).Percent);
        foreach (var invalid in new[] { Pad(2, 0xff, 0xaa), Pad(2, 0x12, 1), Pad(3, 0x12, 7, 0, 0, 32) })
        {
            var response = await new HidReplay(pairs, invalid).ReadAsync(device);
            Assert.Empty(response.Cells);
            Assert.NotEqual(ReadStage.DeviceRejected, response.Stage);
        }
        using var cts = new CancellationTokenSource();
        var cancelled = new HidReplay(pairs) { AfterResponse = cts.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.ReadAsync(device, cts.Token));
        Assert.False(cancelled.Claimed);
        Assert.Single(cancelled.Queries);
    }

    [Fact]
    public async Task ModelChangeStopsTrialAndNeitherSlotWritesHardwareIdentityOrHistory()
    {
        var receiver = HidReplay.At(0x0b05, 0x1ace);
        var preferences = new Preferences();
        var time = new Clock();
        string keyboardModel = "ROG Azoth";
        var adapter = new TestBrand((e, _) => Task.FromResult(Observation.Report(time.Cell(58)) with
        {
            ReportedKind = e.Key.Slot == 1 ? DeviceKind.Keyboard : DeviceKind.Mouse,
            ReportedModel = e.Key.Slot == 1 ? keyboardModel : "ROG Harpe Ace Mini"
        }));
        await using var monitor = new DeviceMonitor(new Inventory(receiver), [adapter], preferences, time);
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.NotNull(monitor.SetReceiverSlot(receiver.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(receiver.Id, 2, true));
        await monitor.RefreshAsync(true);
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.All(cards, x => Assert.Equal(58, x.Percent));
        Assert.Empty(DeviceAssociations.RankCandidates(cards[0], cards));
        Assert.False(monitor.TryMerge(cards[0].Id, cards[1].Id));
        Assert.False(new BatteryHistory(null, time.GetUtcNow()).Observe(cards, time.GetUtcNow()));
        Assert.Empty(preferences.Last);
        Assert.Empty(preferences.Bindings);
        Assert.Empty(preferences.KnownConnections);
        keyboardModel = "ROG Strix Scope II 96 Wireless";
        time.Advance(6);
        await monitor.RefreshAsync(true);
        var keyboard = monitor.Snapshot().Single(x => x.Device.Kind == DeviceKind.Keyboard);
        Assert.Null(keyboard.Percent);
        Assert.False(keyboard.Active.PreviewEnabled);
        Assert.Equal(58, monitor.Snapshot().Single(x => x.Device.Kind == DeviceKind.Mouse).Percent);
    }
}
