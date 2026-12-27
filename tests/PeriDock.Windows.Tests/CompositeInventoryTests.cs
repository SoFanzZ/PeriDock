using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using static PeriDock.Windows.Discovery.HidInventory;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    private static Collection Node(HidProfile profile, string handle, HidShape shape) =>
        new(new string('A', 32), profile.Products.FirstOrDefault(s => !HidCatalog.NamedReceiver(s)) ?? profile.Products[0],
            "unused", Port(profile, handle, shape), new string('B', 32), null, null);

    [Fact]
    public void CableProfilesCannotBorrowWindowsPowerFromAnotherFunction()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Cable))
        {
            var status = Node(p, "status", p.Channel);
            if (p.AutoReadCandidate && p.Reports is { } reports)
                status = status with { Info = status.Info with { DedicatedReport = reports.Input } };
            var group = new List<Collection> { status };
            if (p.Companion is { } other) group.Add(Node(p, "companion", other));
            if (p.SecondRole is { } role) group.Add(Node(p, "role", role));
            Assert.Equal(LinkKind.Cable, Assemble(group).Link);
            var foreign = p.Kind == DeviceKind.Keyboard
                ? Node(p, "mouse", new(1, 2, 5, 0, 0)) with { Product = "Mouse" }
                : Node(p, "keyboard", new(1, 6, 9, 2, 0)) with { Product = "Keyboard" };
            group.Add(foreign with { BatteryPercent = 24, Charging = 1 });
            foreach (var order in new[] { group.ToArray(), group.AsEnumerable().Reverse().ToArray() })
            {
                var mixed = Assemble(order);
                Assert.Null(mixed.SystemPercent);
                Assert.Null(mixed.SystemCharging);
                Assert.False(mixed.AutoReadCandidate, p.Model);
                Assert.False(mixed.StandardBatteryPreview);
            }
        }
    }

    [Fact]
    public void CableChargeBitsNeedTheSameOwnerEvenAtEqualLevels()
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == 0x3554 && p.Pid == 0xf5f6);
        var status = Node(p, "status", p.Channel);
        status = status with { Info = status.Info with { DedicatedReport = 8 } };
        var companion = Node(p, "companion", p.Companion!.Value);
        var mouse = Node(p, "body", new(1, 2, 5, 0, 0)) with { BatteryPercent = 36 };
        var keyboard = Node(p, "keyboard", new(1, 6, 9, 2, 0)) with { Product = "Keyboard" };
        Assert.True(Assemble([status, companion]).AutoReadCandidate);
        var direct = Assemble([status, companion, mouse, keyboard]);
        Assert.Equal(36, direct.SystemPercent);
        Assert.Null(direct.SystemCharging);
        foreach (var foreign in new[] { keyboard with { BatteryPercent = 36, Charging = 1 },
                     keyboard with { BatteryPercent = 29, Charging = 0 }, keyboard with { BatteryPercent = 255 } })
        {
            var mixed = Assemble([status, companion, mouse, foreign]);
            Assert.Null(mixed.SystemPercent);
            Assert.Null(mixed.SystemCharging);
            Assert.False(mixed.AutoReadCandidate);
        }
        var unattributed = Assemble([status with { BatteryPercent = 60, Charging = 1 }, companion, keyboard]);
        Assert.Null(unattributed.SystemPercent);
        Assert.False(unattributed.AutoReadCandidate);
    }

    [Fact]
    public void NamedRadioSiblingCannotLendItsLevelOrStartAnAutomaticCableRead()
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == 0x3554 && p.Pid == 0xf5f6);
        var status = Node(p, "status", p.Channel);
        status = status with { Info = status.Info with { DedicatedReport = 8 } };
        var companion = Node(p, "companion", p.Companion!.Value);
        var body = Node(p, "body", new(1, 2, 5, 0, 0));
        Assert.True(Assemble([status, companion, body]).AutoReadCandidate);
        var direct = Assemble([status, companion, body with { BatteryPercent = 61, Charging = 1 }]);
        Assert.Equal(61, direct.SystemPercent);
        Assert.True(direct.SystemCharging);
        foreach (string name in new[] { "Mouse Receiver", "2.4G DONGLE", "鼠标接收器" })
        {
            var radio = body with { Product = name, BatteryPercent = 61, Charging = 1 };
            foreach (var order in new[] { new[] { status, companion, radio }, [radio, companion, status] })
            {
                var mixed = Assemble(order);
                Assert.Null(mixed.SystemPercent);
                Assert.Null(mixed.SystemCharging);
                Assert.False(mixed.AutoReadCandidate);
                Assert.False(mixed.StandardBatteryPreview);
                Assert.Equal(UsbBatteryProperty.Conflicting, mixed.UsbProperty);
            }
            Assert.False(Assemble([status, companion, body with { Product = name }]).AutoReadCandidate);
        }
    }

    [Fact]
    public void APartialRadioIsNeverAnOrdinaryUsbBattery()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Receiver))
        {
            HidShape function = p.Kind switch
            {
                DeviceKind.Mouse => new(1, 2, 5, 0, 0),
                DeviceKind.Keyboard => new(1, 6, 9, 2, 0),
                DeviceKind.Gamepad => new(1, 5, 9, 0, 0),
                _ => new(0x0b, 5, 9, 0, 0)
            };
            var only = Node(p, "generic", function);
            var partial = Assemble([only with { BatteryPercent = 24, Charging = 1 }]);
            Assert.Null(partial.SystemPercent);
            Assert.Null(partial.SystemCharging);
            Assert.False(partial.AutoReadCandidate);
            Assert.False(partial.PreviewProtocol);
            Assert.Null(HidCatalog.Match(partial));
            var feature = Assemble([only with { Info = only.Info with { FeatureLength = 2,
                BatteryFeature = new(3, 0, 8, 0, 100, false) } }]);
            Assert.False(feature.StandardBatteryPreview);
            Assert.False(feature.AutoReadCandidate);
        }
    }

    private sealed class ChangingInventory : IDiscovery
    {
        public event Action? Changed { add { } remove { } }
        public event Action<DeviceRemoval>? Removed { add { } remove { } }
        public Endpoint[] Devices { get; set; } = [];
        public Task<ScanResult> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new ScanResult(Devices));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PartialRadioKeepsItsOwnBusAndLosesAnyPowerClaim(bool partialFirst)
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == 0x3554 && p.Pid == 0xf503);
        var status = Node(p, "status", p.Channel);
        var aux = Node(p, "aux", p.Companion!.Value);
        var mouse = Node(p, "ordinary", new(1, 2, 5, 0, 0)) with { BatteryPercent = 80, Charging = 1 };
        var complete = Assemble([status, aux, mouse]);
        var incomplete = Assemble([status, mouse]);
        var inventory = new ChangingInventory();
        await using var monitor = new DeviceMonitor(inventory, [new UsbPropertyAdapter(TimeProvider.System)], new(),
            TimeProvider.System, automaticReadReady: () => true);
        var sequence = partialFirst ? new[] { incomplete, complete, incomplete } : [complete, incomplete, complete];
        foreach (var step in sequence)
        {
            inventory.Devices = [step];
            await monitor.RefreshAsync(true);
            var card = Assert.Single(monitor.Snapshot());
            Assert.Equal(complete.Id, card.Device.Id);
            Assert.Null(card.Percent);
            Assert.False(card.Online);
            Assert.Empty(card.Active.Current);
            if (step == incomplete) Assert.False(card.AllowsBinding);
        }
        inventory.Devices = [complete, incomplete with { Key = new(new string('C', 32), LinkKind.Receiver, 1) }];
        await monitor.RefreshAsync(true);
        Assert.Equal(2, monitor.Snapshot().Count);
    }
}
