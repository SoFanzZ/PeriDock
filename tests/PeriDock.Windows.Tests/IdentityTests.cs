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

    private static DeviceCard MouseRoute(string name, DeviceKind kind, LinkKind link,
        LinkState state, Failure error, DeviceSettings? settings = null)
    {
        var endpoint = new Endpoint(new(name, link), name, kind, state);
        var view = new ChannelView(endpoint, state, error, [], [], false);
        return new(endpoint.Id, settings?.Alias ?? name, settings ?? new(), view, [view], false);
    }

    internal static (DeviceCard Live, DeviceCard Saved) KeyboardTransition()
    {
        const string model = "NuPhy Node 75 LP";
        var bluetooth = new Endpoint(new("new", LinkKind.BluetoothLE), "Node 75 LP-1",
            DeviceKind.Keyboard, LinkState.Online, Vendor.NuPhy) { RecentTransition = true };
        var active = new ChannelView(bluetooth, LinkState.Online, Failure.None, [], [], false);
        var receiver = new Endpoint(new("receiver", LinkKind.Receiver), model,
            DeviceKind.Keyboard, LinkState.Offline, Vendor.NuPhy, Label: model);
        var offline = new ChannelView(receiver, LinkState.Offline, Failure.Disconnected, [], [], false)
            { Discovered = false };
        return (new(bluetooth.Id, bluetooth.Name, new(Low: 23), active, [active], false),
            new(receiver.Id, "办公键盘", new("办公键盘", Low: 28), offline, [offline], false));
    }

    [Fact]
    public void HomeOffersOneRecentModeWithoutPollingHistoryOrChangingBindings()
    {
        var (live, saved) = KeyboardTransition();
        var channel = live.Active with { Device = live.Device with { RecentTransition = false } };
        var settled = live with { Active = channel, Channels = [channel] };
        int reads = 0;
        var vm = new PanelViewModel { ReadRememberedConnections = () => { reads++; return [saved]; } };
        var now = DateTimeOffset.UtcNow;
        vm.Display([settled], now, false);
        Assert.False(vm.HasHomeAssociation);
        Assert.Equal(0, reads);
        vm.Display([live], now, false);
        var offer = Assert.IsType<AssociationOffer>(vm.HomeAssociation);
        Assert.Contains(live.Title, offer.First);
        Assert.Contains("蓝牙", offer.First);
        Assert.DoesNotContain("蓝牙 LE", offer.First);
        Assert.Contains(saved.Title, offer.Second);
        Assert.Contains("2.4G", offer.Second);
        Assert.DoesNotContain(live.Id, offer.First);
        Assert.Single(vm.Rows);
        Assert.Null(vm.Selected);
        Assert.Empty(vm.Others);
        vm.Display([live with { }], now.AddSeconds(1), false);
        Assert.Same(offer, vm.HomeAssociation);
        Assert.Equal(1, reads);
        vm.SetPaused(true);
        Assert.Null(vm.HomeAssociation);
        vm.SetPaused(false);
        Assert.True(vm.HasHomeAssociation);
        vm.Navigate(manage: true);
        Assert.Null(vm.HomeAssociation);
        vm.Navigate(manage: false);
        Assert.True(vm.HasHomeAssociation);
        vm.Display([settled], now.AddMinutes(1), false);
        Assert.Null(vm.HomeAssociation);
        vm.Open(settled.Id);
        Assert.True(vm.HasSuggestion);
        Assert.Contains("已知型号相同", vm.AssociationHint);
    }

    [Fact]
    public void HomeReviewPreselectsAnOfflineGroupAndKeepsTheChoiceOfSharedSettings()
    {
        var (live, saved) = KeyboardTransition();
        var cable = saved.Device with { Key = new("other", LinkKind.Cable) };
        var group = saved with { Channels = [saved.Active, saved.Active with { Device = cable }] };
        var settings = new Preferences();
        settings.KnownConnections[live.Id] = settings.KnownConnections[group.Id] =
            new(DeviceKind.Keyboard, Vendor.NuPhy, null);
        var vm = new PanelViewModel();
        vm.InitializeAssociationPrompts(settings);
        vm.Display([live], DateTimeOffset.UtcNow, false, [group]);
        var offer = Assert.IsType<AssociationOffer>(vm.HomeAssociation);
        Assert.Contains("有线", offer.Second);
        offer.Review.Execute(null);
        Assert.False(vm.HasHomeAssociation);
        Assert.True(vm.FocusConnections);
        Assert.Equal(live.Id, vm.Selected?.Id);
        Assert.Equal(group.Id, vm.MergeId);
        Assert.True(vm.UseOtherSettings && vm.CanChooseSettings);
        Assert.Equal("确认绑定", vm.AddConnectionLabel);
        var binding = Assert.IsType<ConnectionBinding>(vm.PrepareBinding(live));
        Assert.True(binding.RequireSuggestion);
        Assert.Equal(group.Id, binding.Primary);
        Assert.Equal(group.Options, binding.Keep);
        vm.UseCurrentSettings = true;
        Assert.Equal(live.Options, vm.PrepareBinding(live)?.Keep);
        Assert.False(vm.Selected!.Combined);
        vm.Navigate();
        Assert.Null(vm.HomeAssociation);
    }

    [Fact]
    public void AnUncustomisedOfflineModeCannotDisplaceTheOnlyCustomisedSettings()
    {
        var (live, saved) = KeyboardTransition();
        saved = saved with { Options = new(), Title = saved.Device.Name };
        var vm = new PanelViewModel();
        vm.Display([live], DateTimeOffset.UtcNow, false, [saved]);
        Assert.IsType<AssociationOffer>(vm.HomeAssociation).Review.Execute(null);
        Assert.True(vm.UseCurrentSettings);
        Assert.Equal(live.Options, vm.PrepareBinding(live)?.Keep);
        vm.UseOtherSettings = true;
        Assert.Equal(saved.Options, vm.PrepareBinding(live)?.Keep);
    }

    [Fact]
    public void DeferIsSessionOnlyAndRejectPersistsWithoutRemovingManualChoices()
    {
        var (live, saved) = KeyboardTransition();
        var settings = new Preferences();
        var now = DateTimeOffset.UtcNow;
        PanelViewModel Start()
        {
            var panel = new PanelViewModel();
            panel.InitializeAssociationPrompts(settings);
            panel.Display([live], now, false, [saved]);
            return panel;
        }
        var vm = Start();
        var original = Assert.IsType<AssociationOffer>(vm.HomeAssociation);
        vm.Requested += (_, _) => Assert.Fail("Deferral or a stale button sent a command.");
        original.Later.Execute(null);
        original.Review.Execute(null);
        original.Dismiss.Execute(null);
        Assert.True(vm.Home);
        Assert.False(vm.HasHomeAssociation);
        vm.Open(live.Id);
        Assert.False(vm.HasSuggestion);
        Assert.Empty(settings.DismissedAssociations);
        vm = Start();
        var fresh = Assert.IsType<AssociationOffer>(vm.HomeAssociation);
        vm.Requested += (action, id) =>
        {
            Assert.Equal("dismiss-association", action);
            Assert.Equal(live.Id, id);
            Assert.Equal(saved.Id, vm.SuggestedPeer);
            settings.DismissedAssociations.Add(DeviceAssociations.SuggestionKey(saved.Id, live.Id));
            vm.RefreshAssociationPrompts(settings);
        };
        fresh.Dismiss.Execute(null);
        Assert.Null(vm.HomeAssociation);
        vm = Start();
        Assert.Null(vm.HomeAssociation);
        vm.Open(live.Id);
        Assert.False(vm.HasSuggestion);
        vm.Target = Assert.Single(vm.Others);
        Assert.False(vm.PrepareBinding(live)?.RequireSuggestion);
    }

    [Fact]
    public void ReviewChecksAgainForAmbiguityAndRetiresThePromptOnDisconnection()
    {
        var (live, saved) = KeyboardTransition();
        var clone = saved with { Id = "same-model" };
        IReadOnlyList<DeviceCard> history = [saved];
        var vm = new PanelViewModel { ReadRememberedConnections = () => history };
        vm.Display([live], DateTimeOffset.UtcNow, false);
        var offer = Assert.IsType<AssociationOffer>(vm.HomeAssociation);
        history = [saved, clone];
        offer.Review.Execute(null);
        Assert.Null(vm.MergeId);
        Assert.False(vm.HasSuggestion);
        Assert.Contains("连接已变化", vm.Notice);
        vm.Navigate();
        Assert.Null(vm.HomeAssociation);
        history = [saved];
        vm.Display([], DateTimeOffset.UtcNow, false);
        vm.Display([live], DateTimeOffset.UtcNow, false);
        Assert.True(vm.HasHomeAssociation);
        vm.Display([], DateTimeOffset.UtcNow, false);
        Assert.Null(vm.HomeAssociation);
    }

    [Fact]
    public void OldReceiverAppearsOnlyInBindingChoicesAndCanOwnTheNewCable()
    {
        var cable = MouseRoute("测试鼠标", DeviceKind.Mouse, LinkKind.Cable, LinkState.Online, Failure.None);
        var saved = new DeviceSettings("常用鼠标", Low: 25, ShowOnTaskbar: true, TaskbarColor: 0x001122);
        var receiver = MouseRoute("无线接收器", DeviceKind.Other, LinkKind.Receiver,
            LinkState.Offline, Failure.Disconnected, saved);
        var headset = Headset("BT", LinkKind.Bluetooth);
        var panel = new PanelViewModel();
        panel.Display([headset, cable], DateTimeOffset.UtcNow, false, [receiver]);
        panel.Navigate(manage: true);
        Assert.Equal(2, panel.Rows.Count);
        panel.Navigate(settings: true);
        Assert.DoesNotContain(panel.TaskbarChoices, row => row.Id == receiver.Id);
        panel.Open(cable.Id);
        var first = panel.Others[0];
        Assert.Equal(receiver.Id, first.Id);
        Assert.Equal("2.4G", first.Link);
        Assert.Equal("未连接 · 历史记录", first.Status);
        Assert.False(panel.HasMergeTarget);
        Assert.False(panel.HasSuggestion);
        panel.MergeId = first.Id;
        Assert.True(panel.CanChooseSettings && panel.UseOtherSettings);
        Assert.Contains("共用「常用鼠标」（2.4G）", panel.BindingNote);
        Assert.Contains("低电 25%", panel.BindingNote);
        Assert.Contains("任务栏显示", panel.BindingNote);
        Assert.Contains("#001122", panel.BindingNote);
        Assert.DoesNotContain("紧急", panel.BindingNote);
        Assert.Equal(new ConnectionBinding(receiver, cable, saved), panel.PrepareBinding(cable));
        panel.UseOtherSettings = false;
        Assert.Contains("共用「测试鼠标」（有线）", panel.BindingNote);
        Assert.Contains("低电 20%", panel.BindingNote);
        Assert.Contains("任务栏不显示", panel.BindingNote);
        Assert.Equal(new ConnectionBinding(cable, receiver, cable.Options), panel.PrepareBinding(cable));
        panel.UseOtherSettings = true;
        panel.Alias = "本页刚刚编辑";
        Assert.Contains("一并保存", panel.BindingNote);
        Assert.Contains("本页刚刚编辑", panel.BindingNote);
        Assert.DoesNotContain("常用鼠标", panel.BindingNote);
        Assert.False(panel.UseOtherSettings || panel.CanChooseSettings);
        var edited = panel.PrepareBinding(cable);
        Assert.Equal(cable.Id, edited?.Primary);
        Assert.Equal(panel.Alias, edited?.Keep.Alias);
        panel.Low = "0";
        Assert.Contains("请先检查", panel.BindingNote);
        Assert.False(panel.HasErrors);
        Assert.Null(panel.PrepareBinding(cable));
    }

    [Fact]
    public void BindingKeepsAnExplicitSelectionThroughReplugAndDropsAnExpiredChoice()
    {
        var receiver = MouseRoute("接收器", DeviceKind.Mouse, LinkKind.Receiver, LinkState.Offline, Failure.Disconnected);
        var cable = MouseRoute("鼠标", DeviceKind.Mouse, LinkKind.Cable, LinkState.Unknown,
            Failure.Unsupported, new(Hidden: true));
        var panel = new PanelViewModel();
        panel.Display([receiver, cable], DateTimeOffset.UtcNow, false, [cable]);
        panel.Open(receiver.Id);
        var choice = Assert.Single(panel.Others);
        Assert.Equal("有线", choice.Link);
        Assert.Equal("暂未适配 · 已隐藏", choice.Status);
        panel.MergeId = choice.Id;
        Assert.False(panel.UseOtherSettings);
        panel.Display([receiver], DateTimeOffset.UtcNow, false, [cable]);
        Assert.Equal(choice.Id, panel.MergeId);
        Assert.Contains("历史记录", Assert.Single(panel.Others).Status);
        var live = MouseRoute("鼠标", DeviceKind.Mouse, LinkKind.Cable, LinkState.Online, Failure.None);
        panel.Display([receiver, live], DateTimeOffset.UtcNow, false);
        Assert.Equal(choice.Id, panel.MergeId);
        Assert.Equal("已连接", Assert.Single(panel.Others).Status);
        panel.Display([receiver], DateTimeOffset.UtcNow, false);
        Assert.Null(panel.MergeId);
        Assert.False(panel.CanMerge);
        Assert.Null(panel.PrepareBinding(receiver));
    }

    [Fact]
    public void ConfirmationExpiresWhenTheTargetOrDetectedTypeChanges()
    {
        var cable = MouseRoute("M1", DeviceKind.Mouse, LinkKind.Cable, LinkState.Online, Failure.None);
        DeviceCard Option(string id, DeviceKind kind) =>
            MouseRoute(id, kind, LinkKind.Receiver, LinkState.Offline, Failure.Disconnected, new("相同别名"));
        var first = Option("first", DeviceKind.Other);
        var second = Option("second", DeviceKind.Keyboard);
        var panel = new PanelViewModel();
        panel.Display([cable, first, second], DateTimeOffset.UtcNow, false);
        panel.Open(cable.Id);
        panel.MergeId = first.Id;
        Assert.True(panel.CanBind && panel.UseOtherSettings);
        first = Option("first", DeviceKind.Keyboard);
        panel.Display([cable, first, second], DateTimeOffset.UtcNow, false);
        Assert.True(panel.HasKindConflict);
        Assert.False(panel.CanBind || panel.UseOtherSettings);
        Assert.Null(panel.PrepareBinding(cable));
        panel.KindConfirmed = true;
        panel.UseOtherSettings = true;
        Assert.True(panel.CanBind);
        Assert.NotNull(panel.PrepareBinding(cable)?.Confirmation);
        Assert.Equal(first.Id, panel.PrepareBinding(cable)?.Primary);
        panel.MergeId = second.Id;
        Assert.False(panel.CanBind || panel.KindConfirmed);
        panel.KindConfirmed = true;
        panel.Display([cable, first, Option("second", DeviceKind.Headset)], DateTimeOffset.UtcNow, false);
        Assert.False(panel.CanBind || panel.KindConfirmed);
        Assert.Contains("耳机", panel.KindWarning);
        panel.KindConfirmed = true;
        panel.Navigate();
        panel.Open(cable.Id);
        Assert.False(panel.HasMergeTarget || panel.KindConfirmed || panel.CanBind);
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
        Assert.Contains(classic.Title, vm.AssociationHint);
        vm.Target = Assert.Single(vm.Others);
        Assert.Equal(classic.Id, vm.MergeId);
        Assert.False(vm.Selected!.Combined);
        var report = DiagnosticReport.Create(cards, new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UtcNow, includeHardware: true);
        Assert.DoesNotContain(First, report);
        Assert.DoesNotContain(ble.Device.RadioHint!, report);
    }

    [Fact]
    public void NewPairIsOfferedOnceAndChoosingItOnlyPreparesTheExistingReview()
    {
        var ble = Headset("BLE", LinkKind.BluetoothLE, First);
        var classic = Headset("BT", LinkKind.Bluetooth, First);
        var existing = new Preferences();
        existing.KnownConnections[ble.Id] = new(DeviceKind.Headset, Vendor.Other, null);
        var vm = new PanelViewModel();
        vm.InitializeAssociationPrompts(existing);
        vm.Display([ble, classic], DateTimeOffset.UtcNow, false);
        vm.Open(ble.Id);
        Assert.True(vm.HasSuggestion);
        Assert.Null(vm.Target);
        vm.Display([classic, ble], DateTimeOffset.UtcNow, false);
        Assert.True(vm.HasSuggestion);
        Assert.True(vm.SelectSuggestedConnection());
        Assert.Equal("确认绑定", vm.AddConnectionLabel);
        Assert.False(vm.HasSuggestion);
        Assert.Equal(classic.Id, vm.MergeId);
        Assert.True(vm.PrepareBinding(ble)?.RequireSuggestion);
        Assert.False(vm.Selected!.Combined);
        var third = Headset("other", LinkKind.BluetoothLE, First);
        vm.Display([ble, classic, third], DateTimeOffset.UtcNow, false);
        Assert.Null(vm.MergeId);
        Assert.Equal("绑定", vm.AddConnectionLabel);
        Assert.False(vm.SelectSuggestedConnection());
        vm.Navigate();
        vm.Display([ble, classic], DateTimeOffset.UtcNow, false);
        vm.Open(classic.Id);
        Assert.False(vm.HasSuggestion);
        vm.Target = Assert.Single(vm.Others);
        Assert.False(vm.PrepareBinding(classic)?.RequireSuggestion);
    }

    [Fact]
    public void DismissedOldAndHiddenPairsKeepManualChoicesWithoutOfferingABinding()
    {
        var ble = Headset("BLE", LinkKind.BluetoothLE, First);
        var classic = Headset("BT", LinkKind.Bluetooth, First);
        var dismissed = new Preferences { DismissedAssociations = [DeviceAssociations.SuggestionKey(classic.Id, ble.Id)] };
        var existing = new Preferences();
        existing.KnownConnections[ble.Id] = existing.KnownConnections[classic.Id] = new(DeviceKind.Headset, Vendor.Other, null);
        foreach (var settings in new[] { dismissed, existing, new Preferences() })
        {
            var peer = settings == dismissed || settings == existing ? classic :
                classic with { Options = classic.Options with { Hidden = true } };
            var vm = new PanelViewModel();
            vm.InitializeAssociationPrompts(settings);
            vm.Display([ble, peer], DateTimeOffset.UtcNow, false);
            vm.Open(ble.Id);
            Assert.False(vm.HasSuggestion);
            Assert.False(vm.SelectSuggestedConnection());
            Assert.Equal(classic.Id, Assert.Single(vm.Others).Id);
        }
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
        Assert.Equal(new BluetoothInventory.BatteryMatch(0, Failure.None), BluetoothInventory.MatchLevel(First.ToLowerInvariant(), Container, snapshot));
        Assert.Equal(new BluetoothInventory.BatteryMatch(80, Failure.None), BluetoothInventory.MatchLevel(Second, null, snapshot));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(null, Container, snapshot));
    }

    [Fact]
    public void AContainerCannotOverrideConflictingAddressesOrResolveDisagreement()
    {
        var other = new LevelSnapshot([new(Second, Container, 70)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(First, Container, other));
        var shared = new LevelSnapshot([new(Second, Container, 70), new(First, Container, 70)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(null, Container, shared));
        var split = new LevelSnapshot([new(First, Container, 41), new(First, Container, 42)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(First, Container, split));
    }

    [Fact]
    public void AUniqueUnaddressedNodeAndAZeroRemainUsable()
    {
        var single = new LevelSnapshot([new(null, Container, 0), new(null, Container, 0)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(0, Failure.None), BluetoothInventory.MatchLevel(First, Container, single));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.None), BluetoothInventory.MatchLevel(First, Guid.Empty, single));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.Timeout), BluetoothInventory.MatchLevel(First, Container, single with { Error = Failure.Timeout }));
    }

    [Theory]
    [InlineData("000000000000")]
    [InlineData("FFFFFFFFFFFF")]
    [InlineData("abcdefgh1234")]
    [InlineData("short")]
    public void APlaceholderIsNeverAnAddressMatch(string invalid)
    {
        var levels = new LevelSnapshot([new(invalid, null, 15)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.None), BluetoothInventory.MatchLevel(invalid, null, levels));
    }
}
