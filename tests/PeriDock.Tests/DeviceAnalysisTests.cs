using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DeviceAnalysisTests
{
    private readonly Clock clock = new();
    private readonly BatteryHistory book;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly Endpoint Current = new(new("receiver", LinkKind.Receiver), "mouse", DeviceKind.Mouse, LinkState.Online);
    private static readonly Endpoint Peer = new(new("other", LinkKind.NearLink), "mouse", DeviceKind.Mouse, LinkState.Online);
    private static readonly int[] FirstRun = [95, 95, 90, 90, 85, 85, 80, 80, 75];
    private static readonly int[] LastRun = [70, 70, 65, 65, 60, 60, 55, 55, 50];

    public DeviceAnalysisTests() => book = new(null, Now);

    private DeviceCard One(Endpoint endpoint, int value, ChargeState phase = ChargeState.Discharging,
        Origin origin = Origin.VendorHid, string part = Cell.Main, BatteryPosition position = BatteryPosition.Unspecified)
    {
        var sample = new RecordedCell(clock.Cell(value, part, phase, origin) with { Position = position }, Now);
        var active = new ChannelView(endpoint, LinkState.Online, Failure.None, [sample], [sample], false);
        return new(endpoint.Id, endpoint.Name, new(), active, [active], false);
    }

    private DeviceCard Observe(Endpoint endpoint, int[] levels, int minutes = 15, Origin source = Origin.VendorHid,
        string part = Cell.Main, BatteryPosition position = BatteryPosition.Unspecified)
    {
        DeviceCard? card = null;
        foreach (int value in levels)
        {
            clock.Advance(minutes);
            card = One(endpoint, value, origin: source, part: part, position: position);
            book.Observe([card], Now);
        }
        return card!;
    }

    private static DeviceCard Join(DeviceCard card, Endpoint peer, bool simultaneous = false) => card with
    {
        UndiscoveredChannels = 1,
        BoundConnections =
        [
            new(card.Device.Id, card.Device.Link, true, true, false) { Kind = card.Device.Kind },
            new(peer.Id, peer.Link, false, simultaneous, false) { Kind = peer.Kind }
        ]
    };

    [Fact]
    public void IndependentMatchingWirelessRunsCanCorroborateACoarseMeterWhileBoundOnly()
    {
        var first = Observe(Peer, FirstRun);
        clock.Advance(90);
        var current = Observe(Current, LastRun);
        var card = Join(current, Peer);
        var sample = card.Active.DisplayReading;
        var before = JsonSerializer.Serialize(book.Snapshot());
        Assert.Equal(EstimateStatus.Coarse, book.AnalyzeLive(Current.Id, sample, Now).Status);
        var result = book.AnalyzeDeviceLive(card, sample, Now);
        Assert.True(result.CrossMode);
        Assert.Equal(EstimateStatus.DischargeRange, result.Status);
        Assert.Equal(2, result.Runs);
        Assert.Equal(4, result.Drops);
        Assert.Equal(TimeSpan.FromHours(2), result.ContinuousDischarge);
        Assert.Equal(new ForecastRange(TimeSpan.FromHours(4.5), TimeSpan.FromHours(5.5)), result.Range);
        Assert.Null(result.Remaining);
        Assert.Null(book.AnalyzeDeviceLive(current, sample, Now).Range);
        Assert.Equal(before, JsonSerializer.Serialize(book.Snapshot()));
        var restored = new BatteryHistory(book.Snapshot(), Now);
        Assert.Null(restored.AnalyzeDeviceLive(card, sample, Now).Range);
        var settings = new Preferences();
        settings.Last[Peer.Id] = first.Active.Last;
        settings.Last[Current.Id] = current.Active.Last;
        restored.RestoreParts(settings);
        Assert.Equal(result, restored.AnalyzeDeviceLive(card, sample, Now));
        Assert.Null(restored.AnalyzeDeviceLive(card, first.Active.DisplayReading, Now).Range);
        restored.SetPaused(true, Now);
        Assert.Null(restored.AnalyzeDeviceLive(card, sample, Now).Range);
        restored.SetPaused(false, Now);
        Assert.Null(restored.AnalyzeDeviceLive(card, sample, Now).Range);
        Assert.Null(book.AnalyzeDeviceLive(card, sample, Now.AddMinutes(11)).Range);
    }

    [Theory]
    [InlineData(LinkKind.Cable, DeviceKind.Mouse, Origin.VendorHid, 15, false, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.Receiver, DeviceKind.Mouse, Origin.VendorHid, 15, false, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.NearLink, DeviceKind.Keyboard, Origin.VendorHid, 15, false, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.NearLink, DeviceKind.Mouse, Origin.Gatt, 15, false, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.NearLink, DeviceKind.Mouse, Origin.VendorHid, 25, false, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.NearLink, DeviceKind.Mouse, Origin.VendorHid, 15, true, BatteryPosition.Unspecified)]
    [InlineData(LinkKind.NearLink, DeviceKind.Mouse, Origin.VendorHid, 15, false, BatteryPosition.Left)]
    public void UnrelatedOrUnstableRunsCannotProduceAnEstimate(LinkKind link, DeviceKind kind, Origin source,
        int interval, bool simultaneous, BatteryPosition position)
    {
        var peer = Peer with { Key = new("other", link), Kind = kind };
        Observe(peer, FirstRun, interval, source, position: position);
        var card = Join(Observe(Current, LastRun), peer, simultaneous);
        var result = book.AnalyzeDeviceLive(card, card.Active.DisplayReading, Now);
        Assert.False(result.CrossMode);
        Assert.Null(result.Range);
        Assert.Null(result.Remaining);
    }

    [Fact]
    public void ChartAndPastConnectionCannotPadAShortCurrentRunOrSupplyALiveReading()
    {
        Observe(Peer, FirstRun);
        clock.Advance(15);
        var charging = One(Peer, 80, ChargeState.Charging);
        book.Observe([charging], Now);
        var observedCharge = Now;
        var card = Join(Observe(Current, [80, 75, 70]), Peer);
        var chart = book.For(Peer.Id, Cell.Main, Now.AddDays(-1));
        var result = book.AnalyzeDeviceLive(card, card.Active.DisplayReading, Now, chart);
        Assert.Equal(observedCharge, result.LastCharging);
        Assert.Equal(EstimateStatus.FewSamples, result.Status);
        Assert.Equal(TimeSpan.FromMinutes(30), result.ContinuousDischarge);
        Assert.Null(result.Range);
        Assert.Null(result.Remaining);
        Assert.Equal(EstimateStatus.NoReading, book.AnalyzeDeviceLive(card, null, Now, chart).Status);
        Assert.Null(book.AnalyzeDeviceLive(card with { Options = new(Paused: true) }, card.Active.DisplayReading, Now, chart).Range);
    }

    [Theory]
    [InlineData(Cell.Main, BatteryPosition.Unspecified, Cell.Main, BatteryPosition.Main, true)]
    [InlineData(Cell.Main, BatteryPosition.Unspecified, "other", BatteryPosition.Unspecified, false)]
    [InlineData("bas-1", BatteryPosition.Left, "bas-2", BatteryPosition.Left, true)]
    [InlineData("bas-1", BatteryPosition.Left, "bas-1", BatteryPosition.Right, false)]
    [InlineData("bas-1", BatteryPosition.Unspecified, "bas-1", BatteryPosition.Unspecified, false)]
    public void AChargingCableInterruptsOnlyTheMatchingCellDischarge(string part, BatteryPosition position,
        string peerPart, BatteryPosition peerPosition, bool interrupted)
    {
        var cable = Peer with { Key = new("wired", LinkKind.Cable) };
        DeviceCard current = One(Current, 80);
        for (int i = 0; i <= 8; i++)
        {
            clock.Advance(15);
            current = One(Current, 80 - i, part: part, position: position);
            if (i == 5)
                book.Observe([current, One(cable, 75, ChargeState.Charging, part: peerPart, position: peerPosition)], Now);
            else book.Observe([current], Now);
        }
        var sample = current.Active.DisplayReading;
        var standalone = book.AnalyzeLive(Current.Id, sample, Now);
        Assert.Equal(EstimateStatus.Available, standalone.Status);
        var result = book.AnalyzeDeviceLive(Join(current, cable), sample, Now);
        if (!interrupted) Assert.Equal(standalone, result);
        else
        {
            Assert.Null(result.Remaining);
            Assert.Null(result.Range);
            Assert.Equal(TimeSpan.FromMinutes(30), result.ContinuousDischarge);
        }
        Assert.Equal(standalone, book.AnalyzeDeviceLive(current, sample, Now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChargeDuringAnOlderDischargeRunInvalidatesItsCorroborationButNotAChargeInTheGap(bool overlap)
    {
        var cable = Peer with { Key = new("wired", LinkKind.Cable) };
        for (int i = 0; i < FirstRun.Length; i++)
        {
            clock.Advance(15);
            var radio = One(Current, FirstRun[i]);
            if (overlap && i == 4) book.Observe([radio, One(cable, 80, ChargeState.Charging)], Now);
            else book.Observe([radio], Now);
        }
        clock.Advance(30);
        if (!overlap) book.Observe([One(cable, 80, ChargeState.Charging)], Now);
        clock.Advance(30);
        var card = Join(Observe(Current, LastRun), cable);
        var sample = card.Active.DisplayReading;
        var original = book.AnalyzeLive(Current.Id, sample, Now);
        Assert.Equal(EstimateStatus.DischargeRange, original.Status);
        var result = book.AnalyzeDeviceLive(card, sample, Now);
        if (overlap) Assert.Null(result.Range);
        else Assert.Equal(original, result);
        Assert.Equal(original, book.AnalyzeLive(Current.Id, sample, Now));
    }

    [Fact]
    public void SimultaneousDisagreementIsExcludedFromTheForecastJustLikeTheChart()
    {
        var current = Observe(Current, [80, 79, 78, 77, 76, 75, 74, 73, 72]);
        var live = current.Active.DisplayReading;
        clock.AdvanceSeconds(2);
        book.Observe([current, One(Peer, 12)], Now);
        Assert.Equal(EstimateStatus.Available, book.AnalyzeLive(Current.Id, live, Now).Status);
        var bound = Join(current, Peer, simultaneous: true);
        Assert.Null(book.AnalyzeDeviceLive(bound, live, Now).Remaining);
        Assert.Null(book.AnalyzeDeviceLive(bound, live, Now).Range);
        Assert.Equal(EstimateStatus.Available, book.AnalyzeDeviceLive(current, live, Now).Status);
    }

    [Fact]
    public void ChargeSummaryUsesOnlyTheLatestConfirmedContinuousSegment()
    {
        var first = new HistoryPoint(600, 30, Phase.Charging, Origin.VendorHid, false);
        var second = first with { Second = 1200, Percent = 40 };
        var resume = second with { Second = 1800, Percent = 60, BreakBefore = true };
        var last = second with { Second = 2400, Percent = 70 };
        var unplugged = last with { Second = 3000, Percent = 75, Phase = Phase.Discharging };
        Assert.Equal(new ChargingSummary(1800, 2400, 10), BatteryHistory.LastCharge([first, second, resume, last, unplugged]));
        Assert.Null(BatteryHistory.LastCharge([first, second, resume]));
        Assert.Null(BatteryHistory.LastCharge([first, second with { Percent = 30 }]));
        Assert.Null(BatteryHistory.LastCharge([first, second with { Percent = 29 }]));
        Assert.Null(BatteryHistory.LastCharge([first, second with { Percent = 90 }]));
        Assert.Null(BatteryHistory.LastCharge([first, second with { Source = Origin.Gatt }]));
        Assert.Null(BatteryHistory.LastCharge([first, second with { Second = 3000 }]));
        Assert.Null(BatteryHistory.LastCharge([first with { Phase = Phase.External }, second]));
        Assert.Null(BatteryHistory.LastCharge([]));
    }
}
