using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Catalogue descriptors plus synthetic input interfaces, virtual time and test reads only.
public sealed class ReceiverActivityTests
{
    private readonly Clock clock = new();

    private static IEnumerable<HidProfile> Radios => HidCatalog.Profiles.Where(p =>
        p.Link is LinkKind.Receiver or LinkKind.NearLink && p.Kind is DeviceKind.Mouse or DeviceKind.Keyboard);

    private static Endpoint Fixture(HidProfile profile, char instance)
    {
        var raw = CatalogTests.Fixture(profile);
        var ports = raw.Interfaces!.Select(p => p with { HandleKey = instance + p.HandleKey }).ToList();
        ushort usage = (ushort)(profile.Kind == DeviceKind.Mouse ? 2 : 6);
        int existing = ports.FindIndex(p => p.Page == 1 && p.Usage == usage);
        if (existing >= 0)
            ports[existing] = ports[existing] with { HandleKey = instance + "-input",
                InputLength = ports[existing].InputLength == 0 ? (ushort)8 : ports[existing].InputLength };
        else
            ports.Add(ports[0] with { HandleKey = instance + "-input", Interface = 0, Page = 1,
                Usage = usage, InputLength = 8, OutputLength = 0, FeatureLength = 0, DedicatedReport = null });
        return HidCatalog.Classify(raw with { Key = new(new string(instance, 32), LinkKind.Usb),
            ContainerHint = new string(instance, 32), Interfaces = ports });
    }

    private static HidProfile Direct(DeviceKind kind) => Radios.First(p => p.Kind == kind && p.Preview &&
        !p.PollSensitive && !HidCatalog.IsListenOnly(p.Protocol) && p.Slots == 0 && p.SecondRole == null);

    private static async Task AllowAsync(DeviceMonitor monitor, params Endpoint[] radios)
    {
        await monitor.RefreshAsync();
        foreach (var d in radios)
            if (d.PreviewProtocol) monitor.SetPreview(d.Id, true);
        if (radios.Any(d => d.PreviewProtocol)) await monitor.RefreshAsync(true);
    }

    [Fact]
    public async Task EverySingleSourceRuleHonorsItsOwnReadingPolicy()
    {
        int mice = 0, keyboards = 0, passive = 0, sensitive = 0, shared = 0, nearLink = 0;
        foreach (var profile in Radios)
        {
            var endpoint = Fixture(profile, 'A');
            Assert.Equal(profile.Protocol.ToString(), endpoint.BatteryProtocol);
            if (endpoint.ListenOnly) { passive++; continue; }
            if (endpoint.PollSensitive) sensitive++;
            else if (endpoint.FixedReceiverRoles || endpoint.ReceiverSlots != 0) { shared++; continue; }
            var reads = 0;
            var adapter = new TestBrand((_, _) => Task.FromResult(++reads == 1
                ? Observation.Fault(Failure.Disconnected, LinkState.Offline) : Observation.Report(clock.Cell(67))));
            await using var monitor = new DeviceMonitor(new Inventory(endpoint), [adapter], new(), clock,
                automaticReadReady: () => true);
            await AllowAsync(monitor, endpoint);
            Assert.Equal(1, reads);
            clock.AdvanceSeconds(15);
            if (endpoint.PollSensitive)
            {
                Assert.Empty(monitor.ReceiverActivityTargets());
                continue;
            }
            var target = Assert.Single(monitor.ReceiverActivityTargets());
            Assert.Equal(profile.Kind, target.Kind);
            Assert.Equal("A-input", target.InterfaceKey);
            Assert.True(monitor.RequestReceiverWake(target));
            clock.AdvanceSeconds(1);
            await monitor.CheckReceiverLinksAsync(false);
            Assert.Equal(2, reads);
            Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
            Assert.Empty(monitor.ReceiverActivityTargets());
            if (profile.Link == LinkKind.NearLink) nearLink++;
            else if (profile.Kind == DeviceKind.Keyboard) keyboards++;
            else mice++;
        }
        Assert.Equal((112, 17, 74, 26, 1, 1), (mice, keyboards, passive, sensitive, shared, nearLink));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SingleKeyDuringDiscoveryWaitsForTheNewInventory(bool unplug)
    {
        var d = Fixture(Direct(DeviceKind.Keyboard), 'A');
        var discovery = new DiscoveryTests.SlowDiscovery { Items = [d], Calls = 1 };
        int reads = 0;
        var adapter = new TestBrand((_, _) => Task.FromResult(++reads == 1
            ? Observation.Fault(Failure.Disconnected, LinkState.Offline) : Observation.Report(clock.Cell(50))));
        await using var monitor = new DeviceMonitor(discovery, [adapter], new(), clock, automaticReadReady: () => true);
        await AllowAsync(monitor, d);
        var expected = Assert.Single(monitor.ReceiverActivityTargets());
        discovery.Calls = 0;
        var scan = monitor.RefreshAsync();
        try
        {
            await discovery.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(expected, Assert.Single(monitor.ReceiverActivityTargets()));
            Assert.True(monitor.RequestReceiverWake(expected));
            clock.AdvanceSeconds(1);
            await monitor.CheckReceiverLinksAsync(false);
            Assert.Equal(1, reads);
            if (unplug) discovery.Remove(new(d.BusId));
        }
        finally { discovery.Finish.TrySetResult(); }
        await scan;
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(unplug ? 1 : 2, reads);
        Assert.False(monitor.RequestReceiverWake(expected));
    }

    [Theory]
    [InlineData(DeviceKind.Mouse)]
    [InlineData(DeviceKind.Keyboard)]
    public async Task IdenticalProductsNeverWakeOneAnotherEvenInABurst(DeviceKind kind)
    {
        var profile = Direct(kind);
        var a = Fixture(profile, 'A');
        var b = Fixture(profile, 'B');
        if (kind == DeviceKind.Keyboard)
            b = b with { Interfaces = b.Interfaces!.Select(p => p.Page == 1 && p.Usage == 6
                ? p with { HandleKey = "B-kbd-reference", InputSourceAlias = "B-input" } : p).ToArray() };
        int readsA = 0, readsB = 0;
        var adapter = new TestBrand((device, _) =>
        {
            if (device.Id == a.Id) readsA++; else readsB++;
            return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
        });
        var inventory = new Inventory(a, b);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Empty(monitor.ReceiverActivityTargets());
        Assert.Equal((0, 0), (readsA, readsB));
        await AllowAsync(monitor, a, b);
        int scans = inventory.ScanCount;
        var target = monitor.ReceiverActivityTargets().Single(t => t.InterfaceKey == "B-input");
        Assert.False(monitor.RequestReceiverWake(target with { InterfaceKey = "A-input" }));
        Assert.False(monitor.RequestReceiverWake(target with { Kind = DeviceKind.Other }));
        Assert.True(monitor.RequestReceiverWake(target));
        for (int n = 0; n < 8000; n++) Assert.False(monitor.RequestReceiverWake(target));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((1, 1), (readsA, readsB));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((1, 2), (readsA, readsB));
        Assert.Equal("A-input", Assert.Single(monitor.ReceiverActivityTargets()).InterfaceKey);
        for (int n = 0; n < 3600; n++)
        {
            clock.AdvanceSeconds(1);
            Assert.False(monitor.RequestReceiverWake(target));
            await monitor.CheckReceiverLinksAsync(n % 2 == 0);
        }
        Assert.Equal((1, 2, scans), (readsA, readsB, inventory.ScanCount));
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("suspend")]
    [InlineData("revoke")]
    [InlineData("watcher")]
    [InlineData("disabled")]
    public async Task RevalidateBeforeTouchingTheInterface(string interruption)
    {
        var d = Fixture(Direct(DeviceKind.Keyboard), 'A');
        int reads = 0;
        bool ready = true;
        var adapter = new TestBrand((_, _) =>
        {
            reads++;
            return Task.FromResult(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
        });
        var inventory = new Inventory(d);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock, automaticReadReady: () => ready);
        await AllowAsync(monitor, d);
        var target = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.True(monitor.RequestReceiverWake(target));
        switch (interruption)
        {
            case "removed": inventory.Remove(new(d.BusId)); break;
            case "suspend": monitor.Suspend(); break;
            case "revoke": monitor.RevokePreviews(); break;
            case "watcher": ready = false; break;
            case "disabled": monitor.SetPreview(d.Id, false); break;
        }
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(1, reads);
        Assert.False(monitor.RequestReceiverWake(target));
    }

    [Theory]
    [InlineData(Failure.InvalidReport, 1)]
    [InlineData(Failure.Busy, 1)]
    [InlineData(Failure.Unsupported, 1)]
    [InlineData(Failure.AccessDenied, 1)]
    [InlineData(Failure.Disconnected, 2)]
    [InlineData(Failure.Disconnected, 0)]
    public async Task NoSpeculativeAccessOnAmbiguousInterfacesOrProtocolErrors(Failure reason, int inputs)
    {
        var d = Fixture(Direct(DeviceKind.Mouse), 'A');
        var ports = d.Interfaces!.ToList();
        if (inputs == 2) ports.Add(ports[^1] with { HandleKey = "another" });
        if (inputs == 0) ports.RemoveAt(ports.Count - 1);
        d = d with { Interfaces = ports };
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Fault(reason)));
        await using var monitor = new DeviceMonitor(new Inventory(d), [adapter], new(), clock, automaticReadReady: () => true);
        await AllowAsync(monitor, d);
        Assert.Empty(monitor.ReceiverActivityTargets());
        Assert.Null(monitor.NextReceiverCheckDelay());
    }
}
