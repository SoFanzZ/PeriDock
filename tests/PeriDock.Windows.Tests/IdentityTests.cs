using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Discovery;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Tests;

public sealed class IdentityTests
{
    private static readonly Guid Container = Guid.Parse("56781234-0000-0000-0000-000000000001");
    private static readonly string First = new('A', 12);
    private static readonly string Second = new('B', 12);

    private static DeviceCard Headset(string instance, LinkKind link, string? radio = null, Guid? container = null)
    {
        var endpoint = new Endpoint(new(instance, link), "Same Name", DeviceKind.Headset, LinkState.Online)
        {
            ContainerHint = DeviceNames.ContainerHint(container), RadioHint = BluetoothInventory.RadioHint(radio)
        };
        var view = new ChannelView(endpoint, LinkState.Online, Failure.None, [], [], false);
        return new(endpoint.Id, endpoint.Name, new(), view, [view], false);
    }

    [Fact]
    public void MatchingByRadioOffersAChoiceWithoutCombiningChannelsOrLeakingTheHint()
    {
        var ble = Headset("BLE", LinkKind.BluetoothLE, "aa:aa:aa:aa:aa:aa");
        var classic = Headset("BT", LinkKind.Bluetooth, First);
        var cards = new[] { ble, classic };
        Assert.Equal(classic.Id, DeviceAssociations.Suggest(ble, cards)?.Id);
        Assert.Equal(2, DeviceLayout.Cards(cards.Select(c => c.Active), new()).Count);
        var vm = new PanelViewModel();
        vm.Display(cards, DateTimeOffset.UtcNow, false);
        vm.Open(ble.Id);
        Assert.True(vm.HasSuggestion);
        Assert.Null(vm.MergeId);
        vm.SelectSuggestion();
        Assert.Equal(classic.Id, vm.MergeId);
        Assert.False(vm.Selected!.Combined);
        var report = DiagnosticReport.Create(cards, new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UtcNow, includeHardware: true);
        Assert.DoesNotContain(First, report);
        Assert.DoesNotContain(ble.Device.RadioHint!, report);
    }

    [Fact]
    public void AmbiguousNamesSharedContainersAndConflictingRadioIdentitiesAreNeverEnough()
    {
        var ble = Headset("BLE", LinkKind.BluetoothLE, First, Container);
        var other = Headset("BT", LinkKind.Bluetooth, Second, Container);
        var cable = Headset("USB", LinkKind.Cable, null, Container);
        var clone = Headset("CLONE", LinkKind.BluetoothLE, First, Container);
        var plain = Headset("PLAIN", LinkKind.Bluetooth);
        Assert.Null(DeviceAssociations.Suggest(ble, [ble, other]));
        Assert.Null(DeviceAssociations.Suggest(ble, [ble, plain]));
        Assert.Null(DeviceAssociations.Suggest(ble, [ble, clone]));
        Assert.Null(DeviceAssociations.Suggest(ble, [ble, other, cable]));
        Assert.Equal(cable, DeviceAssociations.Suggest(ble, [ble, cable]));
        Assert.Null(DeviceNames.ContainerHint(Guid.Empty));
        Assert.Null(DeviceNames.ContainerHint(new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF")));
        Assert.Null(BluetoothInventory.RadioHint("00:00:00:00:00:00"));
    }

    [Fact]
    public void WatcherRemovalUsesTheSameOpaqueKeyAsEnumeration()
    {
        const string id = "private-test-id";
        var off = WindowsDiscovery.GetRemoval(DeviceInformationKind.AssociationEndpoint, id, false, false);
        Assert.Equal(new DeviceRemoval(DeviceNames.Key("bt:" + id)), off);
        Assert.Equal(off, WindowsDiscovery.GetRemoval(DeviceInformationKind.AssociationEndpoint, id, true, null));
        Assert.Null(WindowsDiscovery.GetRemoval(DeviceInformationKind.AssociationEndpoint, id, false, null));
        Assert.Null(WindowsDiscovery.GetRemoval(DeviceInformationKind.AssociationEndpoint, id, false, true));
        var removed = WindowsDiscovery.GetRemoval(DeviceInformationKind.DeviceInterface, id, true, null);
        Assert.Equal(new DeviceRemoval(DeviceNames.Key(id), true), removed);
        Assert.Null(WindowsDiscovery.GetRemoval(DeviceInformationKind.DeviceInterface, id, false, false));
        Assert.NotEqual(off, removed);
    }

    [Fact]
    public void AnExactIdentityWinsEvenInASharedContainer()
    {
        var snapshot = new LevelSnapshot([new(First, Container, 0), new(Second, Container, 80)], Failure.None);
        Assert.Equal((0, Failure.None), BluetoothInventory.MatchLevel(First.ToLowerInvariant(), Container, snapshot));
        Assert.Equal((80, Failure.None), BluetoothInventory.MatchLevel(Second, null, snapshot));
        Assert.Equal((null, Failure.InvalidReport), BluetoothInventory.MatchLevel(null, Container, snapshot));
    }

    [Fact]
    public void AContainerCannotOverrideConflictingAddressesOrResolveDisagreement()
    {
        var other = new LevelSnapshot([new(Second, Container, 70)], Failure.None);
        Assert.Equal((null, Failure.InvalidReport), BluetoothInventory.MatchLevel(First, Container, other));
        var shared = new LevelSnapshot([new(Second, Container, 70), new(First, Container, 70)], Failure.None);
        Assert.Equal((null, Failure.InvalidReport), BluetoothInventory.MatchLevel(null, Container, shared));
        var split = new LevelSnapshot([new(First, Container, 41), new(First, Container, 42)], Failure.None);
        Assert.Equal((null, Failure.InvalidReport), BluetoothInventory.MatchLevel(First, Container, split));
    }

    [Fact]
    public void AUniqueUnaddressedNodeAndAZeroRemainUsable()
    {
        var single = new LevelSnapshot([new(null, Container, 0), new(null, Container, 0)], Failure.None);
        Assert.Equal((0, Failure.None), BluetoothInventory.MatchLevel(First, Container, single));
        Assert.Equal((null, Failure.None), BluetoothInventory.MatchLevel(First, Guid.Empty, single));
        Assert.Equal((null, Failure.Timeout), BluetoothInventory.MatchLevel(First, Container, single with { Error = Failure.Timeout }));
    }

    [Theory]
    [InlineData("000000000000")]
    [InlineData("FFFFFFFFFFFF")]
    [InlineData("abcdefgh1234")]
    [InlineData("short")]
    public void APlaceholderIsNeverAnAddressMatch(string invalid)
    {
        var levels = new LevelSnapshot([new(invalid, null, 15)], Failure.None);
        Assert.Equal((null, Failure.None), BluetoothInventory.MatchLevel(invalid, null, levels));
    }
}
