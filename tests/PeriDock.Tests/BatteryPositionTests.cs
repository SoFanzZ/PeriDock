using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BatteryPositionTests
{
    [Fact]
    public void CachedBatteryStatusLabelsMustAgreeWithEveryExplicitHeadsetRole()
    {
        var roles = BatteryServiceCodec.HeadsetRoles([
            ("a", null, "Battery Level", "Left Earbud Battery Level Status"),
            ("b", 0x010e, "右耳", "Right Battery Level Status"),
            ("c", null, null, "Charging Case Battery Level Status")]);
        Assert.Equal(BatteryPosition.Left, roles["a"]);
        Assert.Equal(BatteryPosition.Right, roles["b"]);
        Assert.Equal(BatteryPosition.Case, roles["c"]);
        Assert.Empty(BatteryServiceCodec.HeadsetRoles([("a", null, "left", "right")]));
        Assert.Empty(BatteryServiceCodec.HeadsetRoles([("a", 0x010e, null, "left")]));
        Assert.Empty(BatteryServiceCodec.HeadsetRoles([("a", null, null, "case"), ("b", null, "case", null)]));
        Assert.Equal(BatteryPosition.Unspecified, BatteryServiceCodec.HeadsetRoles(
            [("a", null, null, "probably left")])["a"]);
    }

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

    [Theory]
    [InlineData(0x0111)]
    [InlineData(0x1000)]
    [InlineData(0xffff)]
    public void UnassignedStatusIdentifiersCannotSupplyAValueOrRemoval(ushort id)
    {
        var now = clock.GetUtcNow();
        byte lo = (byte)id, hi = (byte)(id >> 8);
        Assert.Null(BatteryServiceCodec.ReadStatus([3, 0x41, 0, lo, hi, 47]));
        Assert.Null(BatteryServiceCodec.StatusNotification([1, 0, 0, lo, hi], "a", now, now));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", id, "right")]));
        Assert.Empty(BatteryServiceCodec.Positions([("a", id)]));
    }

    [Fact]
    public void CachedPositionAndStandardDescriptionMustAgreeEvenWhenWireIdMatches()
    {
        Assert.Null(BatteryServiceCodec.ReadStatus([1, 0x41, 0, 0x0e, 1], BatteryPosition.Left, 0x010e));
        Assert.Null(BatteryServiceCodec.ReadStatus([0, 0, 0], BatteryPosition.Left, 0x010e));
        Assert.NotNull(BatteryServiceCodec.ReadStatus([1, 0x41, 0, 1, 0], BatteryPosition.Left, 1));
        Assert.NotNull(BatteryServiceCodec.ReadStatus([1, 0x41, 0, 0x10, 1], BatteryPosition.Case, 0x0110));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", 0, "right")]));
        Assert.Empty(BatteryServiceCodec.Positions([("a", 0)]));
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
    public void AbsentIsNotZeroAndCannotReviveWindowsOrEraseAnotherBattery()
    {
        var ep = new Endpoint(new("demo", LinkKind.BluetoothLE), "模拟耳机", DeviceKind.Headset, LinkState.Online);
        var data = new Telemetry(time: clock);
        var left = clock.Cell(8, "left", source: Origin.Gatt);
        var right = clock.Cell(80, "right", source: Origin.Gatt);
        ChannelView View() => data.View(ep, false, clock.GetUtcNow());
        data.Apply(Observation.Report(left, right), clock.GetUtcNow());
        clock.Advance();
        var removed = new Observation(LinkState.Online, []) { Absent = [new("left", clock.GetUtcNow())] };
        Assert.False(data.Apply(removed, clock.GetUtcNow()));
        Assert.Equal(right, Assert.Single(View().Current).Value);
        Assert.Equal(left, View().Last.Single(p => p.Value.Part == "left").Value);
        Assert.Equal(80, View().Percent);
        Assert.Empty(removed.Cells);
        var notices = new Notifications();
        Assert.False(Alerts.Review(Assert.Single(DeviceLayout.Cards([View()], new())), new(), notices, clock.GetUtcNow()));
        Assert.Empty(notices.Sent);
        clock.Advance();
        var lastOut = removed with { Absent = [new("right", clock.GetUtcNow())] };
        data.Apply(lastOut, clock.GetUtcNow());
        Assert.Empty(View().Current);
        Assert.Null(View().Percent);
        Assert.Equal(Failure.Unavailable, View().Error);
        clock.Advance();
        data.Apply(Observation.Report(clock.Cell(88, source: Origin.Windows)), clock.GetUtcNow());
        Assert.Empty(View().Current);
        Assert.True(data.Apply(Observation.Report(clock.Cell(60, "right", source: Origin.Gatt)), clock.GetUtcNow()));
        Assert.Equal(60, Assert.Single(View().Current).Value.Percent);
    }

    [Fact]
    public void AbsenceRequiresDistinctBoundedPartsAndValidTimestamps()
    {
        var now = clock.GetUtcNow();
        var snapshot = Observation.Report(clock.Cell(20, "left", source: Origin.Gatt)) with
            { IsSnapshot = true, Absent = [new("right", now)] };
        Assert.True(snapshot.IsValidUpdate(now));
        Assert.False((snapshot with { Absent = [new("left", now)] }).IsValidUpdate(now));
        Assert.False((snapshot with { Absent = [new("", now)] }).IsValidUpdate(now));
        Assert.False((snapshot with { Absent = [new("right", now.AddSeconds(1))] }).IsValidUpdate(now));
        Assert.False((snapshot with { Absent = [new("right", now), new("right", now)] }).IsValidUpdate(now));
        Assert.False((snapshot with { Absent = Enumerable.Range(1, Observation.MaxParts)
            .Select(i => new AbsentBattery($"p{i}", now)).ToArray() }).IsValidUpdate(now));
        Assert.False((snapshot with { Cells = [clock.Cell(41, "left", source: Origin.Windows)] }).IsValidUpdate(now));
    }

    [Fact]
    public void HeadsetLabelsMatchWholePartsOnly()
    {
        var roles = BatteryServiceCodec.HeadsetPositions(
            [("1", null, " 左耳电池 "), ("2", null, "right earphone"), ("3", null, "充电舱"), ("4", null, "Left earphone Pro")]);
        Assert.Equal(BatteryPosition.Left, roles["1"]);
        Assert.Equal(BatteryPosition.Right, roles["2"]);
        Assert.Equal(BatteryPosition.Case, roles["3"]);
        Assert.Equal(BatteryPosition.Unspecified, roles["4"]);
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("1", 0x010d, "右耳电池")]));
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
