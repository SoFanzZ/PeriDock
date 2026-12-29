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

    internal static HidInterface StatusMetadata(HidProfile profile, HidInterface port)
    {
        if (profile.Protocol == HidProtocol.QuantumRadio) return port with { DirectionalReports = new(0x87, 0x86) };
        if (!profile.AutoReadCandidate) return port;
        return profile switch
        {
            { Protocol: HidProtocol.RazerFeature } => port with
                { UnnumberedFeature = true, InputLength = port.Page == 1 ? 9 : 0 },
            { Protocol: HidProtocol.HidPlus } => port with
                { DedicatedReport = port.InputLength == 20 ? (byte)0x11 : (byte)0x10 },
            { Vid: 0x3837, Pid: 0x4031 } => port with { DedicatedReport = 0x4d, CollectionNumber = 2 },
            { Reports: { } ids } when ids.Output != ids.Input =>
                port with { DedicatedReport = null, DirectionalReports = new(ids.Output, ids.Input) },
            _ => port with { DedicatedReport = profile.Channel.DedicatedReport ?? profile.Reports?.Input }
        };
    }

    private static Collection CableNode(HidProfile profile)
    {
        var status = Node(profile, "status", profile.Channel);
        return status with { Info = StatusMetadata(profile, status.Info) };
    }

    // Additional, metadata-only functions on the documented cable layouts.
    // Status and explicit catalogue companions are built by the caller.
    internal static IEnumerable<HidInterface> CableEvidence(HidProfile p)
    {
        if (p.Link != LinkKind.Cable) yield break;
        if (p.FamilyMatch)
            yield return Port(p, p.Kind == DeviceKind.Keyboard ? "keyboard" : "pointer", InputFunction(p.Kind) with { Interface = 0 });
        else if (p.Protocol == HidProtocol.DriverCore)
            yield return Port(p, "pointer", new(1, 2, 8, 0, 0, 0));
        if (p.Protocol is HidProtocol.CounterBoard or HidProtocol.VgnBoard or HidProtocol.NuPhy)
            yield return Port(p, "keyboard", new(1, 6, 9, 2, 0, 0));
        if (p.Protocol == HidProtocol.NuPhy)
        {
            yield return Port(p, "pointer", new(1, 2, 8, 0, 0, 2));
            yield return Port(p, "media", new(12, 1, 3, 0, 0, 2));
            yield return Port(p, "aux", new(1, 6, 16, 0, 0, 2));
            yield return Port(p, "power", new(1, 0x80, 3, 0, 0, 2));
            yield return Port(p, "extra", new(1, 12, 2, 0, 0, 2));
        }
        if (p.Protocol == HidProtocol.ByV4)
        {
            yield return Port(p, "keyboard", new(1, 6, 9, 2, 0, 1));
            yield return Port(p, "feature", new(0xff00, 1, 0, 0, 64, 3));
        }
        if (p is { Vid: 0x3434, Pid: 0xd048 })
            yield return Port(p, "pointer", new(1, 2, 8, 0, 0, 0));
    }

    [Fact]
    public void CableProfilesCannotBorrowWindowsPowerFromAnotherFunction()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Cable))
        {
            var status = CableNode(p);
            var group = new List<Collection> { status };
            if (p.Companion is { } other)
            {
                var peer = Node(p, "companion", other);
                group.Add(p.Protocol == HidProtocol.HidPlus ? peer with { Info = StatusMetadata(p, peer.Info) } : peer);
            }
            if (p is { Protocol: HidProtocol.RazerFeature, Channel.Page: 12 })
                group.Add(Node(p, "pointer", new(1, 2, 9, 0, 0, 0)));
            if (p.SecondRole is { } role) group.Add(Node(p, "role", role));
            group.AddRange(CableEvidence(p).Select(port => status with { Info = port }));
            Assert.Equal(LinkKind.Cable, Assemble(group).Link);
            Assert.Equal(p.AutoReadCandidate, Assemble(group).AutoReadCandidate);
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
    public void ASecondProductWithTheSameInputUsageCannotSupplyPowerOrAuthorizeCableAccess()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Cable))
        {
            var status = CableNode(p);
            var group = new List<Collection> { status };
            if (p.Companion is { } other) group.Add(Node(p, "companion", other));
            if (p.SecondRole is { } role) group.Add(Node(p, "role", role));
            var body = Node(p, "body", InputFunction(p.Kind));
            if (Assemble([.. group, body]).Link != LinkKind.Cable) continue;
            var sibling = body with { Product = "Unrelated Peripheral", Info = body.Info with { HandleKey = "foreign", Interface = 4 } };
            var powered = sibling with { BatteryPercent = 7, Charging = 1 };
            foreach (var mixed in new[]
            {
                Assemble([.. group, body, powered]),
                Assemble([powered, body with { BatteryPercent = 7 }, .. group]),
                Assemble([.. group, body, sibling])
            })
            {
                Assert.Null(mixed.SystemPercent);
                Assert.Null(mixed.SystemCharging);
                Assert.False(mixed.AutoReadCandidate, p.Model);
                Assert.False(mixed.StandardBatteryPreview);
                Assert.Null(HidCatalog.Match(mixed));
            }
        }
    }

    private static HidShape InputFunction(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => new(1, 2, 5, 0, 0),
        DeviceKind.Keyboard => new(1, 6, 9, 2, 0),
        DeviceKind.Gamepad => new(1, 5, 9, 0, 0),
        _ => new(0x0b, 5, 9, 0, 0)
    };

    [Theory]
    [InlineData(0x373b, 0x12f7, false)] // verified
    [InlineData(0x3554, 0xf5f6, false)] // automatic
    [InlineData(0x3554, 0xf5f6, true)]  // remembered
    public async Task ChangingOnlyAnInputIdentityStopsActiveAndVerifiedCableQueries(int vid, int pid, bool remember)
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        var status = Node(p, "status", p.Channel);
        status = status with { Info = status.Info with { DedicatedReport = 8 } };
        var aux = Node(p, "aux", p.Companion!.Value);
        var body = Node(p, "body", InputFunction(p.Kind));
        var sibling = body with { Info = body.Info with { HandleKey = "sibling", Interface = 4 },
            Product = p.Products[^1].ToLowerInvariant() };
        var direct = Assemble([status, aux, body, sibling]);
        var replay = new Replay();
        var inventory = new ChangingInventory { Devices = [direct] };
        await using var monitor = new DeviceMonitor(inventory,
            [new HidBatteryAdapter(replay, TimeProvider.System)], new() { AutomaticReading = !remember },
            TimeProvider.System, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        if (remember)
        {
            Assert.Empty(replay.Queries);
            var intent = PreviewIntent.From(Assert.Single(monitor.Snapshot())) with { Remember = true };
            Assert.NotNull(monitor.ApplyPreview(intent));
            await monitor.RefreshAsync();
        }
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        var before = Assert.Single(monitor.Snapshot());
        Assert.Equal(73, before.Percent);
        var mixed = Assemble([status, aux, body, sibling with { Product = "Another Mouse" }]);
        Assert.Equal(direct.Id, mixed.Id);
        inventory.Devices = [mixed];
        await monitor.RefreshAsync();
        var blocked = Assert.Single(monitor.Snapshot());
        Assert.Null(blocked.Percent);
        Assert.False(blocked.Active.PreviewEnabled);
        Assert.False(blocked.Active.CanRememberReading);
        Assert.Equal(ReadingMode.Manual, blocked.Active.ReadingMode);
        await monitor.RefreshAsync(true);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        inventory.Devices = [direct];
        await monitor.RefreshAsync();
        var recovered = Assert.Single(monitor.Snapshot());
        Assert.Equal(before.Active.ReadingMode, recovered.Active.ReadingMode);
        Assert.Equal([StatusQuery.Battery, StatusQuery.Battery], replay.Queries);
        Assert.Equal(73, recovered.Percent);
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
        foreach (string name in new[] { "Mouse Receiver", "2.4G DONGLE", "鼠标接收器", "2.4G USB Adapter",
                     "Gaming Mouse Transceiver", "2.4 GHz adaptor", "无线适配器", "无线收发器" })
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
    public void HidPlusFallbackCannotCombineTwoDifferentGSeriesProducts()
    {
        const string product = "G999 LIGHTSPEED Wireless Gaming Mouse";
        Collection Part(string key, int mi, ushort page, ushort usage, int input, int output, byte? report = null) =>
            new(new string('A', 32), product, "unused",
                new(key, 0x046d, 0xc0ac, 1, mi, page, usage, input, output, 0) { DedicatedReport = report },
                new string('B', 32), null, null);
        var pointer = Part("pointer", 0, 1, 2, 14, 0);
        Collection[] peers = [
            Part("keys", 1, 1, 6, 9, 2), Part("media", 1, 12, 1, 5, 0), Part("system", 1, 1, 0x80, 2, 0),
            Part("short", 2, 0xff00, 1, 7, 7, 0x10), Part("long", 2, 0xff00, 2, 20, 20, 0x11)
        ];
        Assert.True(Assemble([pointer, .. peers]).AutoReadCandidate);
        foreach (var label in new[] { "G998 LIGHTSPEED Wireless Gaming Mouse", "USB Receiver", "DFU Bootloader" })
        {
            var foreign = pointer with { Product = label };
            foreach (var device in new[] { Assemble([foreign, .. peers]), Assemble([.. peers, foreign]) })
            {
                Assert.False(device.AutoReadCandidate);
                Assert.Null(HidCatalog.Match(device));
            }
        }
    }

    [Fact]
    public void APartialRadioIsNeverAnOrdinaryUsbBattery()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link is LinkKind.Receiver or LinkKind.NearLink))
        {
            var only = Node(p, "generic", InputFunction(p.Kind));
            // A NearLink receiver may only have a neutral display name while
            // Windows is still enumerating the dedicated battery collection.
            if (p.Link == LinkKind.NearLink) only = only with { Product = "Gaming Mouse" };
            var partial = Assemble([only with { BatteryPercent = 24, Charging = 1 }]);
            if (p is { Vid: 0x363c, Pid: 0xed00 })
            {
                Assert.Equal(LinkKind.Receiver, partial.Link);
                Assert.Equal(1, partial.Key.Slot);
                Assert.True(HidCatalog.RadioOnly(p.Vid, p.Pid));
            }
            else if (p.Link == LinkKind.NearLink)
            {
                Assert.Equal(LinkKind.NearLink, partial.Link);
                Assert.Null(partial.Key.Slot);
                Assert.Equal(Discovered(p).Id, partial.Id);
                Assert.True(HidCatalog.RadioOnly(p.Vid, p.Pid));
            }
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
