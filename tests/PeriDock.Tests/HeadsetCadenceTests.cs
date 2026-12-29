using PeriDock.Application;
using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HeadsetCadenceTests
{
    private static readonly Endpoint Headphones = new(new("headphones", LinkKind.Receiver), "Headset",
        DeviceKind.Headset, LinkState.Online) { BatteryProtocol = "QuantumRadio", PollSensitive = true };

    [Theory]
    [InlineData("QuantumRadio")]
    [InlineData("CloudAlpha")]
    [InlineData("HecateRadio")]
    [InlineData("AstroBase")]
    public void ADelayedPollDoesNotFlickerOrRenewEvidence(string protocol)
    {
        var device = Headphones with { BatteryProtocol = protocol };
        var clock = new Clock();
        var samples = new Telemetry(null, clock);
        var captured = clock.GetUtcNow();
        Assert.True(samples.Apply(Observation.Report(clock.Cell(17)), captured));
        Assert.Equal(TimeSpan.FromMinutes(10), PollPolicy.Next(device, Failure.None, 0, false));
        clock.AdvanceSeconds(632);
        var now = clock.GetUtcNow();
        var view = samples.View(device, false, now);
        Assert.Equal(17, view.Percent);
        Assert.Equal(captured, view.DisplayReading!.EvidenceAt);
        Assert.False(view.IsMeasuredAt(view.DisplayReading, now));
        Assert.False(samples.HasFreshEvidence(device, now));
        Assert.Null(ReadingPolicy.ForHistory(view, view.DisplayReading, now));
        Assert.Null(samples.View(device, true, now).Percent);
        clock.AdvanceSeconds(14);
        Assert.True(samples.View(device, false, clock.GetUtcNow()).Stale);
        clock.AdjustClock(-1);
        Assert.Null(samples.View(device, false, clock.GetUtcNow()).Percent);
        Assert.True(samples.Apply(Observation.Report(clock.Cell(15)), clock.GetUtcNow()));
        Assert.Equal(15, samples.View(device, false, clock.GetUtcNow()).Percent);
        samples.Invalidate(LinkState.Offline, Failure.Disconnected);
        Assert.Null(samples.View(device, false, clock.GetUtcNow()).Percent);
    }

    [Fact]
    public void OnlyTheSlowWirelessAudioGaugeGetsDisplaySlack()
    {
        var clock = new Clock();
        var samples = new Telemetry(null, clock);
        samples.Apply(Observation.Report(clock.Cell(52)), clock.GetUtcNow());
        clock.AdvanceSeconds(601);
        var now = clock.GetUtcNow();
        Assert.Null(samples.View(Headphones with { PollSensitive = false }, false, now).Percent);
        Assert.Equal(TimeSpan.FromMinutes(20), PollPolicy.Next(Headphones, Failure.Timeout, 2, false));
        Assert.Equal(TimeSpan.FromMinutes(4), ReadingPolicy.MaxAge(DeviceKind.Headset, Origin.BluetoothAdvert));
        Assert.Equal(TimeSpan.FromMinutes(10), ReadingPolicy.MaxAge(DeviceKind.Headset, Origin.Windows));
    }
}
