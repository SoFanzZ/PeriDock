using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class UsbInventoryTests
{
    private static readonly Endpoint Usb = new(new("hid", LinkKind.Usb), "Test", DeviceKind.Keyboard, LinkState.Unknown);

    private static Endpoint WithLevels(Endpoint device, IEnumerable<int?> levels)
    {
        var properties = new BatteryProperties();
        foreach (var level in levels) properties.Add(level, null);
        return HidInventory.WithBatteryProperty(device, properties);
    }

    [Theory]
    [InlineData(UsbBatteryProperty.Missing)]
    [InlineData(UsbBatteryProperty.Invalid)]
    [InlineData(UsbBatteryProperty.Conflicting)]
    public async Task ConflictingEvidenceCannotBeOverwrittenByAStalePercent(UsbBatteryProperty reason)
    {
        var mixed = Usb with { Connection = LinkState.Online, SystemPercent = 72, SystemCharging = true,
            UsbMatch = UsbMatch.Ambiguous, UsbProperty = reason };
        await using var adapter = new UsbPropertyAdapter(TimeProvider.System);
        Assert.False(adapter.Matches(mixed));
        Assert.Equal(Capability.None, adapter.Capabilities(mixed));
        if (mixed.ConflictingUsbIdentity) Assert.Same(mixed, WithLevels(mixed, [28]));
    }

    [Fact]
    public void AutomaticCableProfilesDoNotOverrideWindowsOrAmbiguousProperties()
    {
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Cable && p.AutoReadCandidate))
        {
            HidInterface Port(string key, HidShape shape) =>
                new(key, profile.Vid, profile.Pid, 1, shape.Interface ?? 1, shape.Page, shape.Usage,
                    shape.Input ?? 0, shape.Output ?? 0, shape.Feature ?? 0);
            var ports = new List<HidInterface>
            {
                Port("status", profile.Channel) with { DedicatedReport = profile.Channel.DedicatedReport ?? profile.Reports?.Input }
            };
            if (profile.Companion is { } other) ports.Add(Port("other", other));
            var candidate = HidCatalog.Classify(Usb with { Name = profile.Products[0], Interfaces = ports });
            Assert.True(candidate.AutoReadCandidate);
            var system = WithLevels(candidate, [0]);
            Assert.Equal(0, system.SystemPercent);
            Assert.False(system.PreviewProtocol);
            Assert.False(system.AutoReadCandidate);
            Assert.False(system.ListenOnly);
            Assert.Null(system.BatteryProtocol);
            var lost = WithLevels(system, [null]);
            Assert.True(lost.PreviewProtocol);
            Assert.True(lost.AutoReadCandidate);
            Assert.Equal(candidate.BatteryProtocol, lost.BatteryProtocol);
            Assert.False(WithLevels(candidate, [20, 40]).AutoReadCandidate);
            Assert.False(WithLevels(candidate, [255]).AutoReadCandidate);
        }
    }

    [Fact]
    public async Task NewWiredCatalogEntryKeepsAWorkingWindowsPropertyWithoutHidAccess()
    {
        var cable = HidCatalog.Classify(Usb with
        {
            Name = "PRO X 2",
            Interfaces = [new("a", 0x046d, 0xc09b, 1, 2, 0xff00, 1, 7, 7, 0),
                new("b", 0x046d, 0xc09b, 1, 2, 0xff00, 2, 20, 20, 0)]
        });
        Assert.True(cable.PreviewProtocol);
        var available = WithLevels(cable, [64, 64]);
        Assert.False(available.PreviewProtocol);
        await using var hid = new HidBatteryAdapter(new DeniedTransport(), TimeProvider.System);
        await using var system = new UsbPropertyAdapter(TimeProvider.System);
        Assert.False(hid.Matches(available));
        Assert.True(system.Matches(available));
        Assert.Equal(Failure.Unsupported, (await hid.ReadAsync(available, default)).Error);
        Assert.Equal(64, Assert.Single((await system.ReadAsync(available, default)).Cells).Percent);
        var lost = WithLevels(available, [null]);
        Assert.True(lost.PreviewProtocol);
        Assert.Null(lost.SystemPercent);
        Assert.False(system.Matches(lost));
        Assert.True(hid.Matches(lost));
        Assert.True(WithLevels(cable, [52, 53]).PreviewProtocol);
    }

    private sealed class DeniedTransport : IStatusTransport
    {
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected vendor access");
    }

    [Fact]
    public void OnlyOneConsistentPropertyMayAuthorizeAReading()
    {
        var info = WithLevels(Usb, [null, 65, 65]);
        Assert.Equal(65, info.SystemPercent);
        Assert.Equal(UsbBatteryProperty.Available, info.UsbProperty);
        Assert.Equal(LinkState.Online, info.Connection);
        Assert.Equal(UsbBatteryProperty.Missing, WithLevels(Usb, []).UsbProperty);
        Assert.Equal(UsbBatteryProperty.Missing, WithLevels(Usb, [null]).UsbProperty);
        Assert.Equal(UsbBatteryProperty.Conflicting, WithLevels(Usb, [55, 56]).UsbProperty);
        foreach (int?[] levels in new int?[][] { [255], [-1, 55], [55, 101], [55, 56, 255] })
            Assert.Equal(UsbBatteryProperty.Invalid, WithLevels(Usb, levels).UsbProperty);
        foreach (int?[] levels in new int?[][] { [], [null], [255], [55, 56], [-1, 55], [55, 101] })
        {
            var failed = WithLevels(Usb, levels);
            Assert.Null(failed.SystemPercent);
            Assert.Equal(Usb.Connection, failed.Connection);
            Assert.Null(WithLevels(info, levels).SystemPercent);
        }
    }

    [Fact]
    public void ASystemPropertyCannotAuthorizeAccessoryRadioOrBluetoothReadings()
    {
        foreach (var device in new[]
        {
            Usb with { Kind = DeviceKind.Other }, Usb with { Kind = DeviceKind.Receiver },
            Usb with { Name = "Keyboard Dongle" }, Usb with { Name = "Mouse Receiver" },
            Usb with { Name = "键盘接收器" }, Usb with { PreviewProtocol = true },
            Usb with { Key = new("radio", LinkKind.Receiver, 1) }, Usb with { Key = new("ble", LinkKind.BluetoothLE) },
            Usb with { Connection = LinkState.Offline }
        })
            Assert.Same(device, WithLevels(device, [100]));
    }
}
