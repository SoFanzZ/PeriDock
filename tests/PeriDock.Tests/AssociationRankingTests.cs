using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class AssociationRankingTests
{
    private static DeviceCard Card(string id, string name, LinkKind link = LinkKind.Cable,
        DeviceKind kind = DeviceKind.Keyboard, Vendor vendor = Vendor.Other, string? label = null,
        string? alias = null, bool hidden = false, Failure error = Failure.None,
        string? container = null, string? radio = null)
    {
        var endpoint = new Endpoint(new(id, link), name, kind, LinkState.Offline, vendor, Label: label)
        {
            ContainerHint = container, RadioHint = radio
        };
        var channel = new ChannelView(endpoint, endpoint.Connection, error, [], [], false);
        return new(endpoint.Id, alias ?? label ?? name, new(alias, Hidden: hidden), channel, [channel], false);
    }

    [Theory]
    [InlineData("Node 75 LP-1", "NuPhy Node 75 LP")]
    [InlineData("node75LP-2 (Bluetooth)", "NuPhy Node-75_LP (2.4G)")]
    [InlineData("BT Node.75 lp-3", "USB NODE75LP")]
    public void RealModelBeatsSharedAliasAndOtherKeyboardsWithoutSuggestingABinding(string bluetooth, string model)
    {
        var selected = Card("ble", bluetooth, LinkKind.BluetoothLE, vendor: Vendor.NuPhy, alias: "桌面");
        var matching = Card("match", "HID Keyboard", LinkKind.Receiver, label: model, alias: "Work");
        var other = Card("other", "NuPhy Air75 LP", vendor: Vendor.NuPhy, alias: "桌面");
        DeviceCard[] cards = [other, selected, matching];
        var ranked = DeviceAssociations.RankCandidates(selected, cards);
        Assert.Equal([matching.Id, other.Id], ranked.Select(c => c.Id));
        Assert.Null(DeviceAssociations.Suggest(selected, cards));
        Assert.False(selected.CanSplit);
    }

    [Fact]
    public void ExplicitAndPanelHiddenDevicesComeAfterEvenUnrelatedVisibleOnes()
    {
        var selected = Card("source", "Node 75 LP", LinkKind.Bluetooth);
        var hidden = Card("hidden", selected.Title, hidden: true);
        var unsupported = Card("unsupported", selected.Title, error: Failure.Unsupported);
        var unnamed = Card("unknown", selected.Title, LinkKind.Usb, DeviceKind.Other);
        var unrelated = Card("mouse", "Mouse", kind: DeviceKind.Mouse);
        var result = DeviceAssociations.RankCandidates(selected, [unnamed, unsupported, hidden, unrelated]);
        Assert.Same(unrelated, result[0]);
        Assert.All(result.Skip(1), c => Assert.Equal(PanelGroup.Hidden, c.PanelGroup));
    }

    [Fact]
    public void AbsentModeInAGroupStillContributesModelAndConflictingKinds()
    {
        var keyboard = Card("node", "Node 75 LP-1", LinkKind.BluetoothLE);
        var receiver = Card("receiver", "接收器", LinkKind.Receiver, DeviceKind.Receiver);
        var saved = new BoundConnection("absent", LinkKind.Cable, false, false, false)
            { Kind = DeviceKind.Keyboard, Model = "NuPhy Node 75 LP" };
        var group = receiver with { UndiscoveredChannels = 1, BoundConnections = [saved] };
        var other = Card("other", "Air 75");
        Assert.Same(group, DeviceAssociations.RankCandidates(keyboard, [other, group])[0]);
        Assert.Null(DeviceAssociations.GetConflict(keyboard, group));
        Assert.Null(DeviceAssociations.GetConflict(keyboard, receiver));
        Assert.Null(DeviceAssociations.GetConflict(keyboard, Card("generic", "USB", kind: DeviceKind.Other)));
        var mouse = Card("mouse", "Node 75 LP", kind: DeviceKind.Mouse);
        var mixed = mouse with { UndiscoveredChannels = 1, BoundConnections = [saved] };
        Assert.NotNull(DeviceAssociations.GetConflict(mouse, group));
        Assert.NotNull(DeviceAssociations.GetConflict(mouse, mixed));
        Assert.NotNull(DeviceAssociations.GetConflict(mixed, keyboard));
        Assert.Same(other, DeviceAssociations.RankCandidates(keyboard, [mixed, other])[0]);
    }

    [Fact]
    public void SharedRadioBeatsANameAndAContainerWithConflictingRadios()
    {
        string common = new('A', 32), other = new('B', 32), container = new('C', 32);
        var source = Card("ble", "Pods 2", LinkKind.BluetoothLE, DeviceKind.Headset, container: container, radio: common);
        var actual = Card("bt", "Stereo", LinkKind.Bluetooth, DeviceKind.Headset, radio: common);
        var conflict = Card("bt2", source.Title, LinkKind.Bluetooth, DeviceKind.Headset, container: container, radio: other);
        var ranked = DeviceAssociations.RankCandidates(source, [conflict, actual]);
        Assert.Same(actual, ranked[0]);
        Assert.Null(DeviceAssociations.Suggest(source, ranked));
    }

    [Theory]
    [InlineData("USB HID Keyboard", "USB HID Keyboard")]
    [InlineData("无线键盘", "无线键盘")]
    [InlineData("M1", "M10")]
    [InlineData("X-1", "X-2")]
    [InlineData("X1+", "X1")]
    public void GenericLabelsAndPartialModelNumbersDoNotOutrankAComplementaryLink(string name, string similar)
    {
        var source = Card("source", name, LinkKind.Bluetooth);
        var weak = Card("weak", similar, LinkKind.Bluetooth);
        var alternate = Card("alternate", "Z99");
        Assert.Same(alternate, DeviceAssociations.RankCandidates(source, [weak, alternate])[0]);
    }

    [Fact]
    public void KnownVendorAndComplementaryModeBreakTiesThenIdKeepsOrderingStable()
    {
        var source = Card("source", "Air75", LinkKind.Bluetooth, vendor: Vendor.NuPhy);
        var a = Card("a", source.Title, vendor: Vendor.NuPhy);
        var b = Card("b", source.Title, vendor: Vendor.NuPhy);
        var same = Card("same", source.Title, LinkKind.Bluetooth, vendor: Vendor.NuPhy);
        var unknown = Card("unknown", source.Title);
        var wrong = Card("wrong", source.Title, vendor: Vendor.Atk);
        DeviceCard[] cards = [wrong, same, b, a, unknown];
        var first = DeviceAssociations.RankCandidates(source, cards);
        var second = DeviceAssociations.RankCandidates(source, cards.Reverse());
        Assert.Equal([a.Id, b.Id, same.Id, unknown.Id, wrong.Id], first.Select(c => c.Id));
        Assert.Equal(first, second);
    }
}
