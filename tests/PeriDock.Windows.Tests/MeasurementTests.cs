using System.IO;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class MeasurementTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("PeriDock-measure-").FullName;
    private string MonitorPath => Path.Combine(folder, "monitor.json");

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch.AddDays(42);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void OutputContainsAggregateEvidenceAndRuntimeCountersOnly()
    {
        var clock = new Clock();
        var telemetry = new Telemetry();
        var device = new Endpoint(new("private-token", LinkKind.Receiver), "private-name",
            DeviceKind.Mouse, LinkState.Unknown);
        var measurement = new Measurement(folder, clock);
        var expected = clock.Now;
        telemetry.Apply(Observation.Report(new Cell("private-part", 76, null, Origin.VendorHid, expected, expected)), expected);
        var view = telemetry.View(device, false, expected);
        measurement.Sample(DeviceLayout.Cards([view], new()), false);
        using var doc = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("fresh").GetInt32());
        Assert.Equal(1, root.GetProperty("receiver").GetInt32());
        Assert.Equal(expected.ToUnixTimeSeconds(), root.GetProperty("receiverEvidence").GetInt64());
        Assert.True(root.GetProperty("elevated").ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null);
        Assert.True(root.GetProperty("managedBytes").GetInt64() > 0);
        Assert.True(root.GetProperty("gen0").GetInt32() >= 0);
        Assert.True(root.GetProperty("gen2").GetInt32() >= 0);
        Assert.True(root.GetProperty("poolThreads").GetInt32() >= 0);
        Assert.DoesNotContain("private-", root.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("percent", root.ToString(), StringComparison.OrdinalIgnoreCase);
        clock.Now = clock.Now.AddSeconds(1);
        var newer = new RecordedCell(new Cell(Cell.Main, 75, null, Origin.VendorHid, clock.Now, clock.Now), clock.Now);
        var mixed = view with { Last = [.. view.Last, newer] };
        measurement.Sample(DeviceLayout.Cards([mixed], new()), false);
        using var same = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        Assert.Equal(expected.ToUnixTimeSeconds(), same.RootElement.GetProperty("utcSeconds").GetInt64());
        measurement.Sample(DeviceLayout.Cards([mixed with { Current = [newer] }], new()), false);
        using var next = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        Assert.Equal(clock.Now.ToUnixTimeSeconds(), next.RootElement.GetProperty("receiverEvidence").GetInt64());
        measurement.Sample([], true);
        using var paused = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        Assert.True(paused.RootElement.GetProperty("paused").GetBoolean());
        Assert.Equal(JsonValueKind.Null, paused.RootElement.GetProperty("receiverEvidence").ValueKind);
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void HiddenSamplesCanDetectAnInterveningOpenAndClose()
    {
        var clock = new Clock();
        var measurement = new Measurement(folder, clock);
        measurement.Sample([], false);
        using var initial = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        Assert.False(initial.RootElement.GetProperty("panelVisible").GetBoolean());
        Assert.Equal(0, initial.RootElement.GetProperty("panelTransitions").GetInt32());
        measurement.SetPanelVisible(true);
        measurement.SetPanelVisible(true);
        measurement.SetPanelVisible(false);
        measurement.Sample([], false);
        using var updated = JsonDocument.Parse(File.ReadAllText(MonitorPath));
        Assert.False(updated.RootElement.GetProperty("panelVisible").GetBoolean());
        Assert.Equal(2, updated.RootElement.GetProperty("panelTransitions").GetInt32());
    }

    [Fact]
    public void APreexistingFileIsNeverReplacedByANewMeasurement()
    {
        File.WriteAllText(MonitorPath, "unrelated");
        var measurement = new Measurement(folder, new Clock());
        measurement.Sample([], false);
        measurement.Sample([], true);
        Assert.Equal("unrelated", File.ReadAllText(MonitorPath));
        Assert.Single(Directory.GetFiles(folder));
    }
}
