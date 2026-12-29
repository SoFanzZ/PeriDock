using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HidPlusDirectTests
{
    // Synthetic unlisted SKU. This does not claim real hardware support.
    private static Endpoint Direct(ushort pid = 0xc0ac, int mi = 2) =>
        new(new(new string('A', 32), LinkKind.Usb), "G999 LIGHTSPEED Wireless Gaming Mouse",
            DeviceKind.Other, LinkState.Unknown, Interfaces:
            [
                new("pointer", 0x046d, pid, 1, 0, 1, 2, 14, 0, 0),
                new("keys", 0x046d, pid, 1, 1, 1, 6, 9, 2, 0),
                new("media", 0x046d, pid, 1, 1, 12, 1, 5, 0, 0),
                new("system", 0x046d, pid, 1, 1, 1, 0x80, 2, 0, 0),
                new("short", 0x046d, pid, 1, mi, 0xff00, 1, 7, 7, 0) { DedicatedReport = 0x10 },
                new("long", 0x046d, pid, 1, mi, 0xff00, 2, 20, 20, 0) { DedicatedReport = 0x11 }
            ]) { ContainerHint = new string('B', 32) };

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(2, false)]
    public async Task UnlistedCableRespectsUserChoiceAndOnlyTargetsTheDirectDevice(int mi, bool enabled)
    {
        Assert.DoesNotContain(HidCatalog.Profiles, p => p.Vid == 0x046d && p.Pid == 0xc0ac);
        Assert.True(HidCatalog.NeedsReportMetadata(0x046d, 0xc0ac));
        var device = HidCatalog.Classify(Direct(mi: mi));
        Assert.True(device.AutoReadCandidate && device.PreviewProtocol);
        Assert.Equal(LinkKind.Cable, device.Link);
        Assert.Equal(DeviceKind.Mouse, device.Kind);
        Assert.Equal("Logitech G 系列鼠标", device.Label);
        var clock = new Clock();
        var reads = new List<Endpoint>();
        var adapter = new TestBrand((endpoint, _) =>
        {
            reads.Add(endpoint);
            return Task.FromResult(Observation.Report(clock.Cell(62)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter],
            new Preferences { AutomaticReading = enabled }, clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Empty(monitor.ReceiverActivityTargets());
        if (!enabled) { Assert.Empty(reads); return; }
        var actual = Assert.Single(reads);
        Assert.True(actual.AutomaticRead);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(actual));
        Assert.Equal(HidProtocol.HidPlus, target.Protocol);
        Assert.True(HidPlus.IsFamilyCable(target));
        Assert.Equal(0xff, HidPlus.Address(actual, target));
        Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public void FallbackIsNotAnOverrideForAnotherModelTransportOrUsage()
    {
        var d = Direct();
        foreach (var name in new[] { "G999", "Gaming Mouse", "G999 Receiver", "G999 LIGHTSPEED Receiver",
            "G999 Wireless Gaming Mouse Bootloader", "Logitech G999 Firmware", "G999x Wireless Gaming Mouse" })
            Assert.Null(HidCatalog.Match(d with { Name = name }));
        Assert.Null(HidCatalog.Match(Direct(0xc09b)));
        Assert.Null(HidCatalog.Match(Direct(0xc543)));
        Assert.Null(HidCatalog.Match(Direct(0xc0b0)));
        Assert.Null(HidCatalog.Match(d with { Kind = DeviceKind.Receiver }));
        Assert.Null(HidCatalog.Match(d with { Key = new(d.BusId, LinkKind.Receiver, 1) }));
        Assert.Null(HidCatalog.Match(d with { Key = new(d.BusId, LinkKind.BluetoothLE) }));
        Assert.Null(HidCatalog.Match(d with { ReceiverSlots = 1 }));
        Assert.Null(HidCatalog.Match(d with { UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting }));
        Assert.Null(HidCatalog.Match(d with { Interfaces = d.Interfaces!.Select(p => p with { Vid = 1 }).ToArray() }));
        Assert.False(HidCatalog.Classify(d with { SystemPercent = 40 }).AutoReadCandidate);
    }

    [Fact]
    public void BothExclusiveStatusReportsAndTheWholeTopologyMustStillBePresentAtReadTime()
    {
        var endpoint = HidCatalog.Classify(Direct()) with { AutomaticRead = true };
        var ports = endpoint.Interfaces!;
        void Reject(int index, HidInterface replacement)
        {
            var changed = ports.ToArray();
            changed[index] = replacement;
            Assert.Null(HidCatalog.Match(endpoint with { Interfaces = changed }));
        }
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [.. ports, ports[4]] }));
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = ports.Skip(1).ToArray() }));
        Reject(0, ports[0] with { Usage = 5 });
        Reject(1, ports[0] with { HandleKey = "second-pointer" });
        Reject(2, ports[2] with { FeatureLength = 4 });
        Reject(3, ports[3] with { Revision = 2 });
        Reject(4, ports[4] with { Interface = 1 });
        Reject(5, ports[5] with { HandleKey = "SHORT" });
        foreach (var i in new[] { 4, 5 })
        {
            Reject(i, ports[i] with { DedicatedReport = null });
            Reject(i, ports[i] with { DedicatedReport = 0x12 });
            Reject(i, ports[i] with { DirectionalReports = new(0x10, 0x11) });
            Reject(i, ports[i] with { OutputLength = 0 });
        }
    }

    [Theory]
    [InlineData(0x04, Failure.Disconnected)]
    [InlineData(0x07, Failure.Busy)]
    [InlineData(0x08, Failure.Disconnected)]
    [InlineData(0x09, Failure.Busy)]
    [InlineData(0x02, Failure.Unsupported)]
    public void ReceiverErrorsDoNotTurnTemporaryFailuresIntoUnsupportedDevices(byte code, Failure expected)
    {
        var request = HidPlus.Request.Ping(20, 1);
        byte[] error = [0x10, 1, 0x8f, 0, request.Data.Span[3], code, 0];
        Assert.Equal(expected, Assert.Throws<DeviceException>(() => request.Check(error)).Reason);
        error[1] = 2;
        Assert.Equal(Failure.InvalidReport, Assert.Throws<DeviceException>(() => request.Check(error)).Reason);
    }
}
