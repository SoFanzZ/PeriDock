using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    [Theory]
    [InlineData(0x1532, 0x00b7, "Razer DeathAdder V3 Pro 2.4G Receiver", "Razer DeathAdder V4 Pro 2.4G Receiver")]
    [InlineData(0x1532, 0x00b6, "DeathAdder-V3 Pro USB Cable", "DeathAdder-V3 Pro 2.4G Receiver")]
    [InlineData(0x0b05, 0x1a94, "ASUS ROG Harpe Ace Aim Lab Edition 2.4GHz Dongle", "ROG Harpe Ace Extreme")]
    public void AdditionalProductSpellingsRequireSameGenerationAndReviewedInterface(ushort vid, ushort pid,
        string product, string unrelated)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        var device = Discovered(profile);
        Assert.True(device.AutoReadCandidate);
        var alias = device with { Name = product };
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(alias));
        Assert.True(target.AutoReadCandidate);
        Assert.Equal(profile.Protocol, target.Protocol);
        Assert.Null(HidCatalog.Match(device with { Name = unrelated }));
        Assert.Null(HidCatalog.Match(device with { Name = product + " DFU" }));
        Assert.Null(HidCatalog.Match(alias with { Interfaces = [.. device.Interfaces!, target.Collection with { HandleKey = "duplicate" }] }));
    }

    [Theory]
    [InlineData(0x373e, 0x0084, "LunaFury TYPE 33-ES 2.4G Receiver", "LunaFury TYPE33ES")]
    [InlineData(0x373e, 0x0054, "TYPE33ES USB Cable", "LunaFury TYPE33ES")]
    [InlineData(0x373e, 0x0054, "LunaFury TYPE 33 EL Wired", "LunaFury TYPE33EL")]
    [InlineData(0x1915, 0xae1c, "Sora-V2 2.4GHz dongle", "Ninjutso Sora V2")]
    [InlineData(0x1915, 0xae11, "Sora V2 Wired", "Ninjutso Sora V2")]
    [InlineData(0x1915, 0xae8c, "Ninjutso Sora V2 8K 2.4G Receiver", "Ninjutso Sora V2 8K")]
    public void KnownTransportAliasesStillNeedAnIndependentProductForBusFallback(int vid, int pid,
        string name, string model)
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        var status = CableNode(p) with { Product = name, UsesBusName = true };
        var input = Node(p, "input", InputFunction(p.Kind)) with { Product = name };
        var device = HidInventory.Assemble([status, input]);
        Assert.True(device.AutoReadCandidate);
        Assert.Equal(model, device.Label);
        Assert.Equal(AutomaticHidPolicy.Trigger(p), device.AutomaticTrigger);
        var port = HidCatalog.Match(device)!.Collection;
        Assert.NotNull(port.StatusBusKey);
        Assert.True(WindowsHid.ProductMatches(port, name, null, false, (name, input.ContainerHint)));
        Assert.False(WindowsHid.ProductMatches(port, name, null, false, (name, new string('F', 32))));
        Assert.False(HidInventory.Assemble([status, input with { UsesBusName = true }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { Product = "HID Mouse Device" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { Product = name + " DFU" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, input with { ContainerHint = null }]).AutoReadCandidate);
    }

    [Theory]
    [InlineData(0x373e, 0x0084, "TYPE33ES Wired")]
    [InlineData(0x373e, 0x0084, "TYPE33ES DFU 2.4G Receiver")]
    [InlineData(0x373e, 0x0054, "TYPE33ES 2.4G Receiver")]
    [InlineData(0x373e, 0x0054, "TYPE33ES+ Wired")]
    [InlineData(0x1915, 0xae1c, "Sora V2 8K 2.4GHz Receiver")]
    [InlineData(0x1915, 0xae1c, "Wireless Mouse 2.4G Receiver")]
    [InlineData(0x1915, 0xae11, "Sora V2 2.4GHz Receiver")]
    [InlineData(0x1915, 0xae11, "Sora V2 Bootloader Wired")]
    [InlineData(0x1915, 0xae8c, "Ninjutso Sora V3 8K Receiver")]
    public void ATransportSuffixCannotHideAnotherSkuOrFirmwareMode(int vid, int pid, string name)
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        Assert.Null(HidCatalog.Match(Discovered(p) with { Name = name }));
    }

    [Fact]
    public void EveryManagedActivePathYieldsToOtherMonitorsWithoutTurningActivityIntoPolling()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.AutoReadCandidate))
        {
            var device = Discovered(p) with { AutomaticRead = true };
            if (device.ListenOnly || device.AutomaticTrigger == AutomaticReadTrigger.Push) continue;
            void Check(Endpoint d, Func<string, bool> running) => WindowsHid.GuardAutomaticAccess(d, p.Protocol, running);
            if (device.AutomaticTrigger == AutomaticReadTrigger.Activity)
            {
                Assert.Equal(Failure.PreviewDisabled, Assert.Throws<DeviceException>(() => Check(device, _ => false)).Reason);
                Assert.Equal(Failure.PreviewDisabled, Assert.Throws<DeviceException>(() =>
                    Check(device with { AutomaticTrigger = AutomaticReadTrigger.Poll }, _ => false)).Reason);
                device = device with { RespondingToInput = true };
            }
            Check(device, _ => false);
            var error = Assert.Throws<DeviceException>(() => Check(device, name => name == "batteryhub-taskbar"));
            Assert.Equal(Failure.Busy, error.Reason);
            Assert.Equal(ReadStage.SoftwareConflict, error.Stage);
        }
    }

    [Theory]
    [InlineData(HidProtocol.NinjaStatus, 0x1915, 0xae1c, "Ninjaforce", "ATK HUB")]
    [InlineData(HidProtocol.NinjaStatus, 0x1915, 0xae11, "Ninjutso", "VXE HUB")]
    [InlineData(HidProtocol.DriverCore, 0x373e, 0x0084, "LunaFury", "LAMZU")]
    [InlineData(HidProtocol.DriverCore, 0x373e, 0x001d, "LAMZU", "LunaFury")]
    [InlineData(HidProtocol.CompX, 0x373b, 0x1303, "ATK HUB", "Pulsar Fusion")]
    [InlineData(HidProtocol.CompX, 0x3554, 0xf508, "Pulsar Fusion", "ATK HUB")]
    [InlineData(HidProtocol.CompX, 0x3554, 0xf503, "VGN HUB", "LAMZU")]
    [InlineData(HidProtocol.CompX, 0x3554, 0xf50f, "LAMZU", "VGN HUB")]
    [InlineData(HidProtocol.EvisionHubKeys, 0x320f, 0x22fb, "ATK HUB", "DriverCore")]
    [InlineData(HidProtocol.QuantumUsb, 0x0ecb, 0x2126, "QuantumENGINE", "ATK HUB")]
    [InlineData(HidProtocol.QuantumLegacy, 0x0ecb, 0x206b, "JBL QuantumENGINE", "NGenuity")]
    [InlineData(HidProtocol.CloudAlpha2, 0x03f0, 0x08be, "NGenuity", "JBL QuantumENGINE")]
    [InlineData(HidProtocol.RogDirect, 0x0b05, 0x19f4, "ArmouryCrate", "LunaFury")]
    public void VendorConflictsAreScopedToTheMatchedMailbox(HidProtocol protocol, ushort vid, ushort pid,
        string related, string unrelated)
    {
        Assert.False(WindowsHid.ProductMailboxFree(protocol, name => name == related, vid, pid));
        Assert.True(WindowsHid.ProductMailboxFree(protocol, name => name == unrelated, vid, pid));
    }

    [Fact]
    public void InconclusiveProcessInspectionDoesNotAssertAConflictingApplication()
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == 0x1915 && p.Pid == 0xae1c);
        var device = Discovered(p) with { AutomaticRead = true };
        var error = Assert.Throws<DeviceException>(() =>
            WindowsHid.GuardAutomaticAccess(device, p.Protocol, _ => throw new UnauthorizedAccessException()));
        Assert.Equal(Failure.Busy, error.Reason);
        Assert.Equal(ReadStage.Open, error.Stage);
    }
}
