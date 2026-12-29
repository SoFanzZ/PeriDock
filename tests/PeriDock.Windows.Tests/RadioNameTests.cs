using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    private static HidInventory.Collection[] GenericRadio(Endpoint d, string label, string? bus) =>
        d.Interfaces!.Select(p => new HidInventory.Collection(d.BusId, label, "unused", p, d.ContainerHint,
            null, null, BusProduct: bus)).ToArray();

    [Fact]
    public async Task GenericAudioAndKeyboardProductsUseOnlyExistingPassivePorts()
    {
        int audio = 0, keyboard = 0;
        foreach (var p in HidCatalog.Profiles.Where(p => p.Link == LinkKind.Receiver &&
            p.Kind is DeviceKind.Headset or DeviceKind.Keyboard))
        {
            var d = Discovered(p);
            var label = p.Kind == DeviceKind.Headset ? "USB Audio Device" : "Wireless Keyboard";
            var nodes = GenericRadio(d, label, d.Name);
            var resolved = HidInventory.Assemble(nodes);
            if (!p.AutoReadCandidate)
            {
                Assert.False(resolved.AutoReadCandidate, p.Model);
                continue;
            }
            if (!d.ListenOnly && d.AutomaticTrigger != AutomaticReadTrigger.Push) continue;
            Assert.True(resolved.AutoReadCandidate, p.Model);
            Assert.Equal(d.AutomaticTrigger, resolved.AutomaticTrigger);
            Assert.Equal(d.BatteryProtocol, resolved.BatteryProtocol);
            var replay = new Replay();
            await using var monitor = new DeviceMonitor(new SingleEndpoint(resolved),
                [new HidBatteryAdapter(replay, TimeProvider.System)], new(), TimeProvider.System,
                automaticReadReady: () => true);
            await monitor.RefreshAsync(true);
            Assert.Empty(replay.Opened);
            Assert.Empty(replay.Queries);
            Assert.Equal(1, replay.Listeners);
            Assert.Empty(monitor.ReceiverActivityTargets());
            var active = Assert.Single(monitor.Snapshot()).Active;
            Assert.Null(active.Percent);
            Assert.True(active.Device.ListenOnly);
            var t = HidCatalog.Match(active.Device)!;
            var input = t.PushOnly ? PushBattery.Input(t) : t.Collection;
            Assert.NotNull(input.StatusBusKey);
            Assert.True(WindowsHid.ProductMatches(input, resolved.Name, label, false, (d.Name, d.ContainerHint)));
            Assert.False(WindowsHid.ProductMatches(input, resolved.Name, label, false, ("Other", d.ContainerHint)));
            Assert.False(HidInventory.Assemble(GenericRadio(d, label, "Firmware Updater")).AutoReadCandidate);
            if (p.Kind == DeviceKind.Headset) audio++;
            else keyboard++;
        }
        Assert.Equal((16, 2), (audio, keyboard));
    }

    [Fact]
    public void GenericNamesWithReviewedBusEvidenceKeepTheOriginalStatusChannel()
    {
        int total = 0, generic = 0, restored = 0;
        foreach (var profile in HidCatalog.Profiles.Where(p => p.AutoReadCandidate &&
            AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Activity))
        {
            var d = Discovered(profile);
            string label = d.Kind switch
            {
                DeviceKind.Keyboard => "Wireless Keyboard",
                DeviceKind.Receiver => "USB Receiver",
                _ => "Wireless Mouse"
            };
            bool SameRoute(Endpoint e) => e.AutoReadCandidate && e.AutomaticTrigger == AutomaticReadTrigger.Activity &&
                e.BatteryProtocol == d.BatteryProtocol && e.Link == d.Link;
            var plain = HidInventory.Assemble(GenericRadio(d, label, null));
            var named = HidInventory.Assemble(GenericRadio(d, label, d.Name));
            total++;
            if (SameRoute(plain))
            {
                generic++;
                Assert.True(SameRoute(named), profile.Model);
                var mixed = HidInventory.Assemble(GenericRadio(d, label, null).Select(node =>
                    node.Info.Page == 1 ? node with { BusProduct = d.Name } : node).ToArray());
                Assert.True(SameRoute(mixed), profile.Model);
                Assert.Equal(plain.Name, mixed.Name);
                Assert.Null(HidCatalog.Match(mixed)!.Collection.StatusBusKey);
                continue;
            }
            // USB Receiver alone cannot prove the owner of a LIGHTSPEED slot.
            if (profile.Protocol == HidProtocol.HidPlus)
            {
                Assert.False(named.AutoReadCandidate);
                continue;
            }
            Assert.True(SameRoute(named), profile.Model);
            var target = HidCatalog.Match(named)!;
            var port = target.Collection;
            Assert.Equal(HidCatalog.Match(d)!.Collection.HandleKey, port.HandleKey);
            Assert.NotNull(port.StatusBusKey);
            Assert.True(WindowsHid.ProductMatches(port, named.Name, label, false, (d.Name, d.ContainerHint)));
            Assert.False(WindowsHid.ProductMatches(port, named.Name, null, false, (d.Name, d.ContainerHint)));
            Assert.False(WindowsHid.ProductMatches(port, named.Name, label, false, (d.Name, new string('C', 32))));
            Assert.False(WindowsHid.ProductMatches(port, named.Name, label, false, ("Updater", d.ContainerHint)));
            Assert.False(WindowsHid.ProductMatches(port, named.Name, label + " DFU", false, (d.Name, d.ContainerHint)));
            restored++;
        }
        Assert.Equal((569, 483, 85), (total, generic, restored));
    }

    [Theory]
    [InlineData(0x373e, 0x0084, "LunaFury TYPE 33-ES 2.4G Receiver")]
    [InlineData(0x1915, 0xae8a, "Ninjutso Sora V2 8K")]
    [InlineData(0x1915, 0xae8c, "Ninjutso Sora V2 8K")]
    public async Task RecoveredReceiverStillRequiresRealSourceAndHonorsCooldown(int vid, int pid, string model)
    {
        var p = HidCatalog.Profiles.Single(x => x.Vid == vid && x.Pid == pid);
        var d = Discovered(p);
        var nodes = GenericRadio(d, "Wireless Mouse", model);
        var status = nodes.Single(n => n.Info.HandleKey == "status");
        var input = nodes.Single(n => n.Info.HandleKey == "pointer");
        var assembled = HidInventory.Assemble(nodes);
        Assert.True(assembled.AutoReadCandidate);
        Assert.Equal(d.BatteryProtocol, assembled.BatteryProtocol);
        Assert.Equal(assembled.Name, HidInventory.Assemble(nodes.Reverse().ToArray()).Name);
        Assert.True(HidInventory.Assemble([status, input with { Product = model, BusProduct = null }]).AutoReadCandidate);
        var plainInput = input with { BusProduct = null };
        Assert.True(HidInventory.Assemble([status, plainInput]).AutoReadCandidate);
        Assert.True(HidInventory.Assemble([status with { Product = model, BusProduct = null }, plainInput]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status with { Product = model, BusProduct = null, UsesBusName = true },
            plainInput]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { BusProduct = "Different mouse" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { Product = "Different mouse" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { Info = input.Info with { Revision = 0xffff } }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { ContainerHint = new string('C', 32) }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status with { BusProduct = null }, input]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status with { Product = "Wireless Mouse Firmware" }, input]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { BusProduct = "DFU" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input, status with { Info = status.Info with { HandleKey = "other" } }]).AutoReadCandidate);

        var clock = new CatalogClock();
        var replay = new Replay();
        await using var monitor = new DeviceMonitor(new SingleEndpoint(assembled),
            [new HidBatteryAdapter(replay, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync(true);
        Assert.Empty(replay.Queries);
        var source = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.False(monitor.RequestReceiverWake(source with { InterfaceKey = "foreign" }));
        Assert.True(monitor.RequestReceiverWake(source));
        clock.Advance(TimeSpan.FromSeconds(1));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.NotNull(Assert.Single(monitor.Snapshot()).Percent);
        await monitor.RefreshAsync(true);
        Assert.Single(replay.Queries);
        Assert.Empty(monitor.ReceiverActivityTargets());
    }

    [Fact]
    public void MaintenanceLabelsNeverInheritAWorkingGenericRadioPath()
    {
        var d = Discovered(HidCatalog.Profiles.Single(x => x.Vid == 0x37b0 && x.Pid == 0x0001));
        var nodes = GenericRadio(d, "Wireless Mouse", null);
        Assert.True(HidInventory.Assemble(nodes).AutoReadCandidate);
        foreach (var maintenance in new[] { "USB Recovery", "升级模式", " IAP ", "ISP", "Device Loader", "Boot" })
        {
            var conflicted = HidInventory.Assemble(nodes.Select(n => n with { BusProduct = maintenance }).ToArray());
            Assert.False(conflicted.AutoReadCandidate);
            Assert.Null(HidCatalog.Match(conflicted));
        }
    }

    [Fact]
    public void DisplayTrimmingKeepsBothOriginalBusAndContainerBoundAtOpen()
    {
        var d = Discovered(HidCatalog.Profiles.Single(x => x.Vid == 0x373e && x.Pid == 0x0084));
        const string bus = " TYPE33ES ";
        var resolved = HidInventory.Assemble(GenericRadio(d, "Wireless Mouse", bus));
        Assert.Equal("TYPE33ES", resolved.Name);
        var port = HidCatalog.Match(resolved)!.Collection;
        Assert.True(WindowsHid.ProductMatches(port, resolved.Name, "Wireless Mouse", false, (bus, d.ContainerHint)));
        Assert.False(WindowsHid.ProductMatches(port, resolved.Name, "Wireless Mouse", false, (bus, new string('D', 32))));
        Assert.False(WindowsHid.ProductMatches(port, resolved.Name, "Wireless Mouse", false, ("TYPE33EL", d.ContainerHint)));
    }
}
