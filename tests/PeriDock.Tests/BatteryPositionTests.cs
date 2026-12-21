using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BatteryPositionTests
{
    private readonly Clock clock = new();

    [Theory]
    [InlineData(false, 4, 0, 0x27ad, 0x010d)]
    [InlineData(true, 4, 0, 0x27ad, 0)]
    [InlineData(true, 4, 0, 0x27ad, 0xffff)]
    [InlineData(true, 6, 0, 0x27ad, 0x010d)]
    [InlineData(true, 4, 1, 0x27ad, 0x010d)]
    [InlineData(true, 4, 0, 0x2700, 0x010d)]
    public void RequiresSigUnsignedBytePercentage(bool assigned, byte format, int exponent, ushort unit, ushort id) =>
        Assert.Null(BatteryServiceCodec.Description(assigned, format, exponent, unit, id));

    [Fact]
    public void PositionsRequireUniqueEvidenceAndNeverInferCaseFromMainOrOrder()
    {
        var left = BatteryServiceCodec.Description(true, 4, 0, 0x27ad, 0x010d);
        var labels = BatteryServiceCodec.Positions([("bas-0042", 0x010e), ("bas-0081", left),
            ("bas-0046", 0x0106), ("bas-0092", 0x0108)]);
        Assert.Equal(BatteryPosition.Left, labels["bas-0081"]);
        Assert.Equal(BatteryPosition.Right, labels["bas-0042"]);
        Assert.Equal(BatteryPosition.Main, labels["bas-0046"]);
        Assert.Equal(BatteryPosition.Unspecified, labels["bas-0092"]);
        Assert.Empty(BatteryServiceCodec.Positions([("a", left), ("b", left)]));
        Assert.Empty(BatteryServiceCodec.Positions([("a", null), ("b", left)]));
        Assert.Empty(BatteryServiceCodec.Positions([("a", left), ("a", 0x010e)]));
        Assert.Empty(BatteryServiceCodec.Positions(Enumerable.Range(1, Observation.MaxParts + 1)
            .Select(i => ($"test-{i}", (ushort?)i))));
    }

    [Fact]
    public void ConflictingLevelStatusIdentifierCannotLabelTheOtherEar()
    {
        var left = clock.Cell(39, "bas-0100", source: Origin.Gatt) with { Position = BatteryPosition.Left };
        Assert.Null(BatteryServiceCodec.WithStatus(left, [1, 0x41, 0, 0x0e, 1]));
        var value = BatteryServiceCodec.WithStatus(left, [1, 0x41, 0, 0x0d, 1]);
        Assert.Equal(BatteryPosition.Left, value?.Position);
        Assert.Equal(ChargeState.Discharging, value?.Charge);
        Assert.False((left with { Position = (BatteryPosition)500 }).IsValid);
    }

    [Fact]
    public void DeltaKeepsSiblingButACompleteReadRetiresMissingPartsFromAlerts()
    {
        var ep = new Endpoint(new("demo", LinkKind.BluetoothLE), "模拟耳机", DeviceKind.Headset, LinkState.Online);
        var data = new Telemetry(time: clock);
        var low = clock.Cell(8, "left", source: Origin.Gatt);
        Cell Right(int percent) => clock.Cell(percent, "right", source: Origin.Gatt);
        ChannelView View() => data.View(ep, false, clock.GetUtcNow());
        data.Apply(Observation.Report(low, Right(71)) with { IsSnapshot = true }, clock.GetUtcNow());
        clock.Advance();
        data.Apply(Observation.Report(Right(70)), clock.GetUtcNow());
        Assert.Equal(2, View().Current.Count);
        Assert.Equal(8, View().Percent);
        clock.Advance();
        data.Apply(Observation.Report(Right(68)) with { IsSnapshot = true }, clock.GetUtcNow());
        Assert.Equal(68, View().Percent);
        Assert.Single(View().Current);
        Assert.Equal(low, Assert.Single(View().Last, x => x.Value.Part == "left").Value);
        var sink = new Notifications();
        var card = Assert.Single(DeviceLayout.Cards([View()], new()));
        Assert.False(Alerts.Review(card, new(), sink, clock.GetUtcNow()));
        Assert.Empty(sink.Sent);
        clock.Advance();
        data.Apply(Observation.Report(clock.Cell(7, "left", source: Origin.Gatt)), clock.GetUtcNow());
        Assert.Equal(7, View().Percent);
        Assert.Equal(2, View().Current.Count);
    }

    [Fact]
    public void LosingALabelKeepsHistoryKeysAndDoesNotResetAlerts()
    {
        var earphones = new Endpoint(new("demo", LinkKind.BluetoothLE), "模拟耳机", DeviceKind.Headset, LinkState.Online);
        var cells = new Telemetry(time: clock);
        var left = clock.Cell(15, "bas-00A1", source: Origin.Gatt) with { Position = BatteryPosition.Left };
        var right = clock.Cell(51, "bas-001F", source: Origin.Gatt) with { Position = BatteryPosition.Right };
        var settings = new Preferences();
        var sink = new Notifications();
        var history = new BatteryHistory(null, clock.GetUtcNow());
        IReadOnlyList<DeviceCard> Capture() => DeviceLayout.Cards([cells.View(earphones, false, clock.GetUtcNow())], settings);

        Assert.True(cells.Apply(Observation.Report(left, right), clock.GetUtcNow()));
        Assert.True(Alerts.Review(Assert.Single(Capture()), settings, sink, clock.GetUtcNow()));
        Assert.True(history.Observe(Capture(), clock.GetUtcNow(), 7));
        var alert = Assert.Single(sink.Sent);
        Assert.Equal("bas-00A1", alert.Part);
        Assert.Equal(BatteryPosition.Left, alert.Position);
        Assert.Equal(DeviceKind.Headset, alert.Kind);

        clock.Advance(11);
        Assert.True(cells.Apply(Observation.Report(clock.Cell(14, left.Part, source: Origin.Gatt)), clock.GetUtcNow()));
        Assert.False(Alerts.Review(Assert.Single(Capture()), settings, sink, clock.GetUtcNow()));
        Assert.True(history.Observe(Capture(), clock.GetUtcNow(), 7));
        Assert.Equal(2, history.For(earphones.Id, left.Part, clock.GetUtcNow().AddHours(-1)).Count);
        Assert.Single(sink.Sent);
        Assert.Equal(2, cells.Last.Count);
    }
}
