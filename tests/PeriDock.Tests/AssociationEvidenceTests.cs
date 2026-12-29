using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic catalogue descriptors and card snapshots. No live devices or hardware I/O.
public sealed class AssociationEvidenceTests
{
    private static Endpoint Profile(int vid, int pid)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        return HidCatalog.Classify(CatalogTests.Fixture(profile) with { Key = new($"usb{pid}", LinkKind.Usb) });
    }

    private static DeviceCard Card(Endpoint device, bool missing = false, string? alias = null)
    {
        var channel = new ChannelView(device, missing ? LinkState.Offline : device.Connection,
            missing ? Failure.Disconnected : Failure.None, [], [], false) { Discovered = !missing };
        return new(device.Id, alias ?? device.Label ?? device.Name, new(alias), channel, [channel], false);
    }

    private static void Pair(DeviceCard a, DeviceCard b, AssociationReason expected)
    {
        Assert.Same(b, DeviceAssociations.Suggest(a, [a, b], out var direct));
        Assert.Same(a, DeviceAssociations.Suggest(b, [a], out var reverse));
        Assert.Equal(expected, direct);
        Assert.Equal(expected, reverse);
    }

    [Theory]
    [InlineData(0x373b, 0x12f7, 0x1303)]
    [InlineData(0x373b, 0x108b, 0x108c)]
    [InlineData(0x373e, 0x001c, 0x001e)]
    [InlineData(0x373e, 0x0054, 0x0084)]
    [InlineData(0x373e, 0x0032, 0x0033)]
    [InlineData(0x373e, 0x0066, 0x0067)]
    [InlineData(0x373e, 0x0046, 0x0047)]
    [InlineData(0x1915, 0xae11, 0xae1c)]
    [InlineData(0x1915, 0xae11, 0xae8c)]
    [InlineData(0x1915, 0xac11, 0xac1c)]
    [InlineData(0x093a, 0xe010, 0xeb02)]
    public void ValidatedCataloguePairsIncludeRememberedModesButDoNotGroupOrReadThem(int vendor, int wired, int wireless)
    {
        var cable = Card(Profile(vendor, wired) with { Connection = LinkState.Online });
        var radio = Profile(vendor, wireless);
        var live = Card(radio);
        Pair(cable, live, AssociationReason.KnownModel);
        var remembered = Card(new(radio.Key, radio.Label!, radio.Kind, LinkState.Offline, radio.Vendor,
            Label: radio.Label), missing: true, alias: "custom name");
        Pair(cable, remembered, AssociationReason.KnownModel);
        Assert.Equal(AssociationReason.KnownModel, Assert.Single(DeviceAssociations.ExplainCandidates(cable, [remembered])).Reason);
        Assert.Equal(2, DeviceLayout.Cards([cable.Active, remembered.Active], new()).Count);
        Assert.Null(remembered.Percent);
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with { UsbMatch = UsbMatch.LayoutMismatch })]));
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with { Connection = LinkState.Online })]));
    }

    [Fact]
    public void NuPhyBluetoothRecognitionReturnsOnlyAnExistingCatalogueLabel()
    {
        foreach (var entry in NuPhyReceiver.Known.Concat(NuPhyReceiver.Qmk))
        {
            var keyboard = new Endpoint(new("ble", LinkKind.BluetoothLE), entry.Model[6..] + "-3",
                DeviceKind.Keyboard, LinkState.Online);
            Assert.Equal(entry.Model, DeviceAssociations.BluetoothModel(keyboard));
            Assert.Null(DeviceAssociations.BluetoothModel(keyboard with { Name = "Personal " + keyboard.Name }));
            Assert.Null(DeviceAssociations.BluetoothModel(keyboard with { Vendor = Vendor.Atk }));
            Assert.Null(DeviceAssociations.BluetoothModel(keyboard with { Kind = DeviceKind.Mouse }));
            Assert.Null(DeviceAssociations.BluetoothModel(keyboard with { Key = new("usb", LinkKind.Cable) }));
        }
    }

    [Fact]
    public void AThirdModeCanJoinAReviewedGroupButTwoIdenticalKeyboardsBlockTheOffer()
    {
        var bluetooth = Card(new(new("bt", LinkKind.BluetoothLE), "Node 75 LP-1", DeviceKind.Keyboard, LinkState.Online));
        var dongle = HidCatalog.Classify(new(new("dongle", LinkKind.Usb), "Node 75 LP Dongle", DeviceKind.Other,
            LinkState.Unknown, Interfaces: [new("u1", 0x19f5, 0x2620, 0x0043, 3, 1, 0, 65, 65, 0)]));
        var receiver = Card(dongle);
        var cable = new BoundConnection("missing", LinkKind.Cable, false, false, true)
            { Kind = DeviceKind.Keyboard, Model = "NuPhy Node 75 LP" };
        var group = bluetooth with { UndiscoveredChannels = 1, BoundConnections = [cable] };
        Pair(group, receiver, AssociationReason.KnownModel);
        var other = Card(dongle with { Key = new("other", LinkKind.Receiver, 1) }, missing: true);
        var hidden = other with { Options = other.Options with { Hidden = true } };
        Assert.Null(DeviceAssociations.Suggest(group, [receiver, hidden]));
        Assert.Null(DeviceAssociations.Suggest(receiver, [hidden, group]));
        Assert.Null(DeviceAssociations.Suggest(group, [Card(dongle with { ReceiverSlots = 2 })]));
        Assert.Null(DeviceAssociations.Suggest(group, [Card(dongle with { Label = "NuPhy Node 75 HP" })]));
        Assert.Null(DeviceAssociations.Suggest(group, [Card(dongle with { Label = "NuPhy Node 75 LP ISO" })]));
        Assert.Null(DeviceAssociations.Suggest(group, [Card(dongle with { Key = new("cable", LinkKind.Cable) })]));
    }

    [Fact]
    public void NamesRequireBothTransitionsAndOneUniqueComplementaryMode()
    {
        var cable = new Endpoint(new("cable", LinkKind.Cable), "USB Example K380 Keyboard", DeviceKind.Keyboard,
            LinkState.Online) { RecentTransition = true };
        var bt = new Endpoint(new("bt", LinkKind.Bluetooth), "Example K380-2", DeviceKind.Keyboard,
            LinkState.Offline) { RecentTransition = true };
        var owner = Card(cable);
        var peer = Card(bt);
        Pair(owner, peer, AssociationReason.Model);
        Pair(Card(cable with { Name = "K380" }), Card(bt with { Name = "K380-1" }), AssociationReason.Model);
        Assert.Null(DeviceAssociations.Suggest(Card(cable with { Name = "ATK K380" }),
            [Card(bt with { Name = "NuPhy K380" })]));
        Assert.Null(DeviceAssociations.Suggest(owner, [Card(bt with { RecentTransition = false })]));
        Assert.Null(DeviceAssociations.Suggest(peer, [Card(cable with { RecentTransition = false })]));
        Assert.Null(DeviceAssociations.Suggest(owner, [Card(bt with { Connection = LinkState.Online })]));
        Assert.Null(DeviceAssociations.Suggest(owner, [Card(bt with { Name = "Example K380+" }, alias: owner.Title)]));
        Assert.Null(DeviceAssociations.Suggest(owner, [Card(bt with { Kind = DeviceKind.Mouse })]));
        Assert.Null(DeviceAssociations.Suggest(owner, [peer, Card(cable with { Key = new("other", LinkKind.Cable) })]));
        foreach (string name in new[] { "Wireless Mouse 8K Dongle-M", "USB HID Keyboard", "2.4G", "BT5.0", "无线键盘", "M1" })
            Assert.Null(DeviceAssociations.Suggest(Card(cable with { Name = name }), [Card(bt with { Name = name })]));
    }

    [Fact]
    public void ContradictoryOrSharedPhysicalHintsOverrideMatchingModelsAndContainers()
    {
        string hint = new('A', 32), unit = new('B', 32);
        var cable = Card(Profile(0x373b, 0x12f7) with { ContainerHint = hint, PhysicalIdentity = unit });
        var radio = Profile(0x373b, 0x1303) with { ContainerHint = hint, PhysicalIdentity = unit };
        Pair(cable, Card(radio), AssociationReason.PhysicalIdentity);
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with { PhysicalIdentity = new('C', 32) })]));
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with { PhysicalIdentity = new('Z', 32) })]));
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with { PhysicalIdentity = new('0', 32) })]));
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio with
            { Key = new(cable.Device.BusId, LinkKind.Receiver, 1) })]));
        Assert.Null(DeviceAssociations.Suggest(cable, [Card(radio), Card(radio with
            { Key = new("duplicate", LinkKind.Receiver, 1), ContainerHint = null })]));
    }
}
