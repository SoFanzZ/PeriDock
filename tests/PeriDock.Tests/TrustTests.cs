using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class TrustTests
{
    private readonly Clock time = new();
    private readonly Telemetry samples = new();
    private static readonly Endpoint Peer = new(new("receiver1", LinkKind.Receiver, 1, "a"), "同款", DeviceKind.Mouse, LinkState.Unknown);

    private ChannelView View() => samples.View(Peer, false, time.GetUtcNow());
    private void Report(Cell sample) => samples.Apply(Observation.Report(sample), time.GetUtcNow());

    [Fact]
    public void SystemPropertyIsNotASensorClock()
    {
        Report(time.Cell(60, source: Origin.Windows));
        var first = View().LastSuccess;
        time.Advance(12);
        Report(time.Cell(60, source: Origin.Windows));
        Assert.Null(View().Percent);
        Assert.True(View().Stale);
        Assert.Equal(first, View().LastSuccess);
        Assert.Null(View().Last.Single().Value.SampledAt);
        Report(time.Cell(59, source: Origin.Windows));
        Assert.Equal(59, View().Percent);
    }

    [Fact]
    public void OfflineAndBadFramesPreserveEvidence()
    {
        Report(time.Cell(82));
        var original = View().LastSuccess;
        time.Advance();
        Report(time.Cell(180));
        Assert.Equal(Failure.InvalidReport, View().Error);
        Assert.Null(View().Percent);
        Assert.Equal(82, View().Last.Single().Value.Percent);
        samples.Invalidate(LinkState.Offline, Failure.Disconnected);
        samples.RememberCache(10, time.GetUtcNow());
        Assert.Equal(original, View().LastSuccess);
        Assert.Equal(82, View().Last.Single().Value.Percent);
        Assert.Null(DeviceLayout.TrayCard(DeviceLayout.Cards([View()], new())));
    }

    [Fact]
    public void AConfirmedZeroSurvivesAndLateSamplesAreIgnored()
    {
        var initial = time.Cell(82);
        Report(initial);
        time.Advance();
        Report(time.Cell(0));
        Assert.Equal(Failure.Pending, View().Error);
        Assert.Null(View().Percent);
        time.Advance();
        Report(time.Cell(0));
        Report(initial);
        Assert.Equal(0, View().Percent);
    }

    [Fact]
    public void CellsExpireIndependentlyAndTiersDoNotBecomePercentages()
    {
        Report(time.Cell(2, "case"));
        time.Advance(12);
        Report(time.Cell(70, "earbud-1"));
        Report(time.Cell(null, "earbud-2") with { Tier = BatteryTier.Low });
        Assert.Equal(3, View().Last.Count);
        Assert.Equal(2, View().Current.Count);
        Assert.Equal(70, View().Percent);
        Assert.Null(View().Current.Single(x => x.Value.Part == "earbud-2").Value.Percent);
    }

    [Fact]
    public void BatteryServiceRequiresOneByte()
    {
        Assert.Equal(0, BatteryServiceCodec.Parse([0], "main", default)!.Percent);
        Assert.Equal(100, BatteryServiceCodec.Parse([100], "main", default)!.Percent);
        Assert.Null(BatteryServiceCodec.Parse([0xff], "main", default));
        Assert.Null(BatteryServiceCodec.Parse([1, 0], "main", default));
        Assert.Null(BatteryServiceCodec.Parse([], "main", default));
    }

    [Fact]
    public void IdentitiesDoNotFollowSlotAfterRebinding()
    {
        Report(time.Cell(12));
        var endpoints = new[]
        {
            Peer, Peer with { Key = new("receiver1", LinkKind.Receiver, 2, "b") },
            Peer with { Key = new("receiver1", LinkKind.Receiver, 1, "new") },
            Peer with { Key = new("receiver2", LinkKind.Receiver, 1, "a") }
        };
        var channels = endpoints.Select(e => View() with { Device = e }).ToArray();
        Assert.Equal(4, DeviceLayout.Cards(channels, new()).Count);
    }

    [Fact]
    public void ActiveRouteWinsAndManualSplitRestoresSettings()
    {
        Report(time.Cell(40));
        var bluetooth = View() with { Device = Peer with { Key = new("bt", LinkKind.Bluetooth) } };
        time.Advance();
        Report(time.Cell(62) with { Power = PowerSource.External, Charge = ChargeState.NotCharging });
        var cable = View() with { Device = Peer with { Key = new("cable", LinkKind.Cable) } };
        var settings = new Preferences();
        settings.Devices[bluetooth.Device.Id] = new(Alias: "主鼠标", Low: 30);
        settings.Devices[cable.Device.Id] = new(Alias: "有线");
        var cards = DeviceLayout.Cards([bluetooth, cable], settings);
        Assert.Equal(2, cards.Count);
        DeviceLayout.Merge(settings, cards[0], cards[1]);
        var joined = Assert.Single(DeviceLayout.Cards([bluetooth, cable], settings));
        Assert.Equal(62, joined.Percent);
        Assert.Equal("主鼠标", joined.Title);
        Assert.Equal(30, joined.Options.Low);
        Assert.Equal(ChargeState.NotCharging, joined.Active.Current.Single().Value.Charge);
        DeviceLayout.Split(settings, joined);
        Assert.Contains(DeviceLayout.Cards([bluetooth, cable], settings), x => x.Title == "有线");
    }
}
