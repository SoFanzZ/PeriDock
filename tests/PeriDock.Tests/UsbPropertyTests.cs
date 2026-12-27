using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// All values are synthetic, independently of what an attached keyboard reports.
public sealed class UsbPropertyTests
{
    private static readonly Endpoint Usb = new(new("input", LinkKind.Usb), "Test",
        DeviceKind.Keyboard, LinkState.Online, SystemPercent: 42);

    [Fact]
    public void GenericUsagesIdentifyOnlyAnUnambiguousFunction()
    {
        var keyboard = new HidInterface("k", 1, 1, 1, 0, 1, 6, 9, 2, 0);
        var mouse = keyboard with { HandleKey = "m", Usage = 2 };
        var pad = keyboard with { HandleKey = "p", Usage = 5 };
        var generic = Usb with { Kind = DeviceKind.Other, SystemPercent = null, Connection = LinkState.Unknown };
        Endpoint Classify(params HidInterface[] items) => HidCatalog.Classify(generic with { Interfaces = items });
        Assert.Equal(DeviceKind.Keyboard, Classify(keyboard, keyboard).Kind);
        Assert.Equal(DeviceKind.Mouse, Classify(mouse).Kind);
        Assert.Equal(DeviceKind.Gamepad, Classify(pad).Kind);
        Assert.Equal(DeviceKind.Other, Classify(pad, keyboard).Kind);
        Assert.Null(HidCatalog.Match(Classify(pad)));
        Assert.Equal(DeviceKind.Other, Classify(mouse, keyboard).Kind);
        Assert.Equal(DeviceKind.Other, Classify(keyboard with { Page = 0xff01 }).Kind);
        Assert.Equal(DeviceKind.Other, Classify(mouse with { InputLength = 0 }).Kind);
        Assert.Equal(LinkState.Unknown, Classify(keyboard).Connection);
        Assert.Null(HidCatalog.Match(Classify(keyboard)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(78)]
    [InlineData(100)]
    public async Task StandardPropertyHasNoInferredChargeOrSensorTimestamp(int level)
    {
        await using var adapter = new UsbPropertyAdapter(new Clock());
        var endpoint = Usb with { SystemPercent = level };
        Assert.Equal(Capability.Percent, adapter.Capabilities(endpoint));
        var cell = Assert.Single((await adapter.ReadAsync(endpoint, default)).Cells);
        Assert.Equal(level, cell.Percent);
        Assert.Equal(Origin.Windows, cell.Source);
        Assert.Null(cell.SampledAt);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        Assert.Equal(PowerSource.Unknown, cell.Power);
    }

    [Fact]
    public async Task PropertiesRequireAnOnlineIdentifiedPeripheralAndNeverEnableAReceiver()
    {
        await using var adapter = new UsbPropertyAdapter(new Clock());
        foreach (var item in new[]
        {
            Usb with { SystemPercent = null }, Usb with { SystemPercent = -1 }, Usb with { SystemPercent = 101 },
            Usb with { Connection = LinkState.Offline }, Usb with { Connection = LinkState.Unknown },
            Usb with { Kind = DeviceKind.Other }, Usb with { Kind = DeviceKind.Receiver },
            Usb with { PreviewProtocol = true }, Usb with { DiscoveryError = Failure.AccessDenied },
            Usb with { Key = new("ble", LinkKind.BluetoothLE) }, Usb with { Key = new("rx", LinkKind.Receiver, 1) }
        })
        {
            Assert.False(adapter.Matches(item));
            Assert.Empty((await adapter.ReadAsync(item, default)).Cells);
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.ReadAsync(Usb, new(true)));
    }

    [Fact]
    public async Task UsbUnplugDropsTheValueAndReplugDoesNotRenewAnUnchangedCache()
    {
        var inventory = new Inventory(Usb);
        var clock = new Clock();
        await using var monitor = new DeviceMonitor(inventory, [new UsbPropertyAdapter(clock)], new(), clock);
        await monitor.RefreshAsync();
        Assert.Equal(42, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Remove(new DeviceRemoval(Usb.BusId));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        await monitor.RefreshAsync();
        var cached = Assert.Single(monitor.Snapshot());
        Assert.Null(cached.Percent);
        Assert.Equal(Failure.Cached, cached.Active.Error);
        inventory.Items = [Usb with { SystemPercent = 41 }];
        await monitor.RefreshAsync();
        Assert.Equal(41, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [Usb with { SystemPercent = null, Connection = LinkState.Unknown }];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task CableWithoutBatteryStaysOnlineAndNeverBorrowsOfflineBluetoothLevel()
    {
        var cable = Usb with { Key = new("wire", LinkKind.Cable), SystemPercent = null };
        var ble = Usb with { Key = new("ble", LinkKind.BluetoothLE), Connection = LinkState.Offline };
        var inventory = new Inventory(cable);
        var clock = new Clock();
        await using var monitor = new DeviceMonitor(inventory,
            [new UsbPropertyAdapter(clock), new BluetoothAdapter(clock)], new(), clock);
        await monitor.RefreshAsync();
        var single = Assert.Single(monitor.Snapshot());
        Assert.True(single.Online);
        Assert.Equal(PanelGroup.Connected, single.PanelGroup);
        Assert.False(monitor.HasDueReads());
        inventory.Items = [ble, cable];
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(ble.Id, cable.Id));
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(LinkKind.Cable, card.Device.Link);
        Assert.True(card.Online);
        Assert.Null(card.Percent);
        Assert.Null(card.ConfirmedBattery);
        Assert.Empty(TaskbarDevices.Select([card], false));
        inventory.Items = [ble with { Connection = LinkState.Online, SystemPercent = 53 }];
        await monitor.RefreshAsync();
        Assert.Equal(53, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [ble, cable];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.True(Assert.Single(monitor.Snapshot()).Online);
    }
}
