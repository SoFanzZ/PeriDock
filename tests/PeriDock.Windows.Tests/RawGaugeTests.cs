using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Discovery;
using Windows.System.Power;

namespace PeriDock.Windows.Tests;

public sealed class RawGaugeTests
{
    private static readonly Endpoint Pad = new(new("gamepad", LinkKind.GamepadWireless), "fixture",
        DeviceKind.Gamepad, LinkState.Online);

    [Fact]
    public void NewRawCapacityAtTheSameRoundedPercentCanReplaceAnExpiredProperty()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var data = new Telemetry(time: time);
        bool Apply(int value, int full) => data.Apply(GamepadInventory.Interpret(
            new(BatteryStatus.Discharging, value, full), time.GetUtcNow()), time.GetUtcNow());
        ChannelView View() => data.View(Pad, false, time.GetUtcNow());
        Assert.True(Apply(500, 1000));
        Assert.Equal(50, View().Percent);
        time.Advance(TimeSpan.FromMinutes(11));
        Assert.False(Apply(500, 1000));
        Assert.Null(View().Percent);
        Assert.False(Apply(1000, 2000));
        Assert.Null(View().Percent);
        time.Advance(TimeSpan.FromSeconds(10));
        Assert.True(Apply(999, 2000));
        var view = View();
        Assert.Equal(50, view.Percent);
        Assert.Equal(time.GetUtcNow(), view.LastSuccess);
        Assert.Null(view.DisplayReading!.Value.SampledAt);
        Assert.Equal(new RawGauge(GaugeKind.WindowsCapacity, 999, 0, 2000), view.DisplayReading.Value.Gauge);
        var card = new DeviceCard(Pad.Id, Pad.Name, new(), view, [view], false);
        Assert.Contains("999/2000", new DeviceRow(card, time.GetUtcNow()).Explanation);
        Assert.False(new BatteryHistory(null, time.GetUtcNow()).Observe([card], time.GetUtcNow()));
    }

    [Fact]
    public void ARestartCanLearnTheScaleWithoutRevalidatingTheOldLevel()
    {
        var now = DateTimeOffset.UnixEpoch;
        var sample = Assert.Single(GamepadInventory.Interpret(new(BatteryStatus.Discharging, 700, 1000), now).Cells);
        string payload = System.Text.Json.JsonSerializer.Serialize(new RecordedCell(sample, now));
        Assert.DoesNotContain("Gauge", payload);
        var stored = System.Text.Json.JsonSerializer.Deserialize<RecordedCell>(payload)!;
        Assert.Null(stored.Value.Gauge);
        var data = new Telemetry([stored]);
        var later = now.AddMinutes(11);
        Assert.False(data.Apply(Observation.Report(sample with { ReadAt = later }), later));
        Assert.Null(data.View(Pad, false, later).Percent);
        Assert.True(data.Apply(GamepadInventory.Interpret(new(BatteryStatus.Discharging, 699, 1000), later), later));
        Assert.Equal(70, data.View(Pad, false, later).Percent);
    }

    [Fact]
    public void StandardHidKeepsItsRangeAndRejectsInconsistentProjections()
    {
        var now = DateTimeOffset.UnixEpoch;
        var field = new BatteryFeature(1, 0, 8, 5, 255, false);
        var sample = Assert.Single(BatteryProtocols.Standard.Decode(field, new(55), now).Cells);
        Assert.True(sample.IsValid);
        Assert.Equal(20, sample.Percent);
        Assert.Equal(new RawGauge(GaugeKind.HidStrength, 55, 5, 255), sample.Gauge);
        Assert.False((sample with { Percent = 21 }).IsValid);
        Assert.False((sample with { Gauge = sample.Gauge! with { Maximum = 50 } }).IsValid);
        Assert.False((sample with { Gauge = sample.Gauge! with { Kind = GaugeKind.RelativePercent } }).IsValid);
        Assert.False((sample with { Gauge = sample.Gauge! with { Kind = (GaugeKind)101 } }).IsValid);
        Assert.False((sample with { Source = Origin.Windows }).IsValid);
        var endpoint = new Endpoint(new("hid", LinkKind.Usb), "fixture", DeviceKind.Mouse, LinkState.Online);
        var data = new Telemetry();
        data.Apply(Observation.Report(sample), now);
        var view = data.View(endpoint, false, now);
        var row = new DeviceRow(new(endpoint.Id, endpoint.Name, new(), view, [view], false), now);
        Assert.Contains("5–255", row.Explanation);
        var small = Assert.Single(BatteryProtocols.Standard.Decode(field with { Maximum = 10 }, new(8), now).Cells);
        Assert.True(small.IsValid);
        Assert.Null(small.Percent);
        Assert.Equal(new BatterySteps(3, 5), small.Steps);
        Assert.False((small with { Steps = new(2, 5) }).IsValid);
    }
}
