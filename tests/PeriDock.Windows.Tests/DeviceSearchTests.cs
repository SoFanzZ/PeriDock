using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void SearchTracksUrgentEarWhileTheLowerCaseIsCharging()
    {
        var vm = new PanelViewModel();
        var headset = Fixture().Single(c => c.Device.Kind == DeviceKind.Headset).Active;
        void Show(ChargeState right, bool offline = false)
        {
            RecordedCell[] cells =
            [
                new(new("case", 3, null, Origin.Gatt, Now, Now, ChargeState.Charging, Position: BatteryPosition.Case), Now),
                new(new("right", 7, null, Origin.Gatt, Now, Now, right, Position: BatteryPosition.Right), Now)
            ];
            var channel = headset with
            {
                Current = offline ? [] : cells, Last = cells,
                State = offline ? LinkState.Offline : LinkState.Online,
                Error = offline ? Failure.Disconnected : Failure.None
            };
            vm.Display(DeviceLayout.Cards([channel], new()), Now, false);
        }
        Show(ChargeState.Discharging);
        Assert.True(vm.BeginSearch());
        foreach (string query in new[] { "紧急", "低电量 充电中", "右耳 紧急", "充电盒 右耳 电量紧急" })
        {
            vm.SearchText = query;
            var row = Assert.Single(vm.Rows);
            Assert.True(row.IsCritical);
            Assert.Equal("充电盒充电中", row.Status);
        }
        vm.SearchText = "紧急";
        Show(ChargeState.Charging);
        Assert.Empty(vm.Rows);
        Show(ChargeState.Full);
        Assert.Empty(vm.Rows);
        Show(ChargeState.Discharging);
        Assert.Single(vm.Rows);
        Show(ChargeState.Discharging, offline: true);
        Assert.Empty(vm.Rows);
        vm.SearchText = "右耳";
        Assert.Empty(vm.Rows);
    }

    [Theory]
    [InlineData(LinkState.Unknown)]
    [InlineData(LinkState.NoResponse)]
    public void SearchDistinguishesAnUnconfirmedReceiverFromAPhysicalDisconnect(LinkState state)
    {
        var model = new PanelViewModel();
        model.Working(false);
        var receiver = Fixture()[0].Active with
        {
            State = state, Error = Failure.Timeout, Current = [], Last = []
        };
        model.Display(DeviceLayout.Cards([receiver], new()), Now, false);
        Assert.True(model.BeginSearch());
        model.SearchText = "未连接";
        Assert.Empty(model.Rows);
        model.SearchText = "待确认";
        var row = Assert.Single(model.Rows);
        Assert.Equal("请唤醒确认", row.Status);
        Assert.Empty(row.Value);
        Assert.True(row.ShowExplanation);
        Assert.Empty(row.ReadingSummary);
    }

    [Theory]
    [InlineData("测试", 4)]
    [InlineData("蓝牙   已连接", 1)]
    [InlineData("低电量", 1)]
    [InlineData("未连接 键盘", 1)]
    [InlineData("离线  BLE", 1)]
    [InlineData("鼠标 2.4g", 1)]
    [InlineData("mouse 2.4G", 1)]
    [InlineData("KEYBOARD BLE", 1)]
    [InlineData("８Ｋ", 1)]
    [InlineData("  ", 4)]
    [InlineData("not-found", 0)]
    public void SearchMatchesAllTermsInAnyOrderWithoutStartingDiscovery(string query, int matches)
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        vm.Display(Fixture(), Now, false);
        vm.Requested += (_, _) => throw new InvalidOperationException();
        Assert.True(vm.BeginSearch());
        vm.SearchText = query;
        Assert.Equal(matches, vm.Rows.Count);
        Assert.Equal(matches, Assert.Single(vm.Sections).Count);
        Assert.Equal(matches == 0, vm.ShowPlaceholder);
        Assert.Equal(matches == 0, vm.Empty);
        Assert.Null(vm.Lowest);
        Assert.Equal(query, vm.SearchText);
        vm.EndSearch();
        Assert.Equal(4, vm.Rows.Count);
        Assert.False(vm.Searching);
        Assert.Empty(vm.SearchText);
        Assert.NotNull(vm.Lowest);
    }

    [Fact]
    public void SearchFindsBoundModelAfterRestartWithoutExposingPrivateKeysOrDriverAddress()
    {
        var model = new PanelViewModel();
        var settings = new Preferences();
        var bt = KeyboardModes.Ble;
        var other = new ChannelKey("private-receiver", LinkKind.Receiver).Id;
        settings.Groups[bt.Id] = settings.Groups[other] = bt.Id;
        settings.KnownConnections[other] = new(DeviceKind.Keyboard, Vendor.NuPhy, null)
            { ReceiverModel = "Node 75 LP Dongle" };
        var card = Assert.Single(DeviceLayout.Cards([new(bt, LinkState.Online, Failure.None, [], [], false)], settings));
        model.Display([card with { Title = "办公室", Options = new(DriverUrl: "https://private-driver.example/") }], Now, false);
        Assert.True(model.BeginSearch());
        foreach (string query in new[] { "办公室 Dongle 2.4g", "蓝牙 Node 75", "ＬＰ 接收器" })
        {
            model.SearchText = query;
            Assert.Equal(bt.Id, Assert.Single(model.Rows).Id);
        }
        foreach (string query in new[] { "private-receiver", "private-driver" })
        {
            model.SearchText = query;
            Assert.Empty(model.Rows);
        }
    }

    [Fact]
    public void UsbSearchUsesTheSharedModelAndNeverSelectsBetweenIdenticalReceivers()
    {
        var source = UsbFixture(UsbBatteryProperty.Missing, "private-interface");
        DeviceCard Receiver(string key, ushort pid)
        {
            var port = source.Device.Interfaces![0] with { Vid = 0x1A2B, Pid = pid };
            var device = source.Device with { Key = new(key, LinkKind.Receiver), Kind = DeviceKind.Receiver,
                Name = "同名接收器", Interfaces = [port, port with { Interface = 1 }] };
            var channel = source.Active with { Device = device };
            return source with { Id = key, Title = device.Name, Channels = [channel], Active = channel };
        }
        var vm = new PanelViewModel();
        vm.Display([Receiver("private-a", 0x3C4D), Receiver("private-b", 0x3C4D), Receiver("private-c", 0x3E4F)], Now, false);
        vm.Requested += (_, _) => throw new InvalidOperationException();
        Assert.True(vm.BeginSearch());
        foreach (string query in new[] { "1a2b:3c4d", "１Ａ２Ｂ：３Ｃ４Ｄ", "VID_1a2b&PID_3c4d",
            @"USB\VID_1A2B&PID_3C4D&REV_0001", @"HID\VID_1a2b&PID_3c4d&MI_00&Col01", "PID_3c4d 接收器" })
        {
            vm.SearchText = query;
            Assert.Equal(2, vm.Rows.Count);
            Assert.All(vm.Rows, row =>
            {
                Assert.Contains("1A2B:3C4D", row.ChannelDetails);
                Assert.DoesNotContain("private", row.ChannelDetails);
            });
        }
        vm.SearchText = "VID_1A2B";
        Assert.Equal(3, vm.Rows.Count);
        foreach (string query in new[] { "private-a", "private-interface", "1A2B:0001", "VID_1A2B&PID_3C4DD",
            @"USB\VID_1A2B&PID_3C4D\private-a", @"HID\VID_1A2B&PID_3C4D&REV_0001\private-b" })
        {
            vm.SearchText = query;
            Assert.Empty(vm.Rows);
        }
        Assert.True(vm.Home);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public void UsbModelFollowsLiveInterfacesAndRejectsMissingOrConflictingIdentifiers()
    {
        var card = UsbFixture(UsbBatteryProperty.Missing);
        var port = Assert.Single(card.Device.Interfaces!);
        Assert.Null(DeviceRow.UsbModel(card.Device with { Interfaces = [port, port with { Pid = 0x0002 }] }));
        Assert.Null(DeviceRow.UsbModel(card.Device with { Interfaces = [port with { Vid = 0 }] }));
        Assert.Null(DeviceRow.UsbModel(card.Device with { Key = new("test", LinkKind.BluetoothLE) }));
        var vm = new PanelViewModel();
        var other = Fixture().Single(c => c.Device.Kind == DeviceKind.Keyboard);
        vm.Display([other with { Channels = [other.Active, card.Active] }], Now, false);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "1234:5678";
        Assert.Contains("1234:5678", Assert.Single(vm.Rows).ChannelDetails);
        vm.Display([other with { MissingLinks = [LinkKind.Cable] }], Now.AddSeconds(1), false);
        Assert.Empty(vm.Rows);
    }

    [Fact]
    public void SearchFindsAliasesAndBoundNamesWhileProtectingGroupOrderAndPrivateMetadata()
    {
        var keyboard = Fixture().Single(c => c.Device.Kind == DeviceKind.Keyboard);
        var cable = keyboard.Active with
        {
            Device = new(new("unlisted-id", LinkKind.Cable), "Node 75 LP-1", DeviceKind.Keyboard, LinkState.Offline, Vendor.NuPhy)
        };
        var hidden = keyboard with
        {
            Title = "家用键盘", Options = new(Alias: "家用键盘", Hidden: true, DriverUrl: "https://example.org/private"),
            Channels = [keyboard.Active, cable], MissingLinks = [LinkKind.Receiver]
        };
        var vm = new PanelViewModel();
        vm.Display([hidden], Now, false);
        var group = vm.Sections[2];
        Assert.False(group.Expanded);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "隐藏 家用 nUpHy NODE75 lp1 USB 蓝牙 2.4G";
        var row = Assert.Single(vm.Rows);
        Assert.False(vm.BeginReorder(row));
        vm.SearchText = "测试键盘";
        Assert.Same(row, Assert.Single(vm.Rows));
        vm.SearchText = "private";
        Assert.Empty(vm.Rows);
        vm.SearchText = "unlisted-id";
        Assert.Empty(vm.Rows);
        vm.EndSearch();
        Assert.Same(group, vm.Sections[2]);
        Assert.False(group.Expanded);
        Assert.Empty(vm.Rows);
        Assert.Equal(1, group.Count);
    }

    [Fact]
    public void RefreshDuringRenameKeepsTheEditorAndCannotChangeTheSearchTarget()
    {
        var cards = Fixture().ToArray();
        var vm = new PanelViewModel();
        vm.Display(cards, Now, true);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "鼠标";
        var mouse = Assert.Single(vm.Rows);
        vm.BeginRename.Execute(mouse.Id);
        var original = mouse.Rename;
        Assert.NotNull(original);
        Assert.False(vm.BeginSearch());
        vm.SearchText = "耳机";
        vm.Display(cards.Reverse().ToArray(), Now.AddSeconds(10), true);
        Assert.Same(original, mouse.Rename);
        Assert.Contains(mouse, vm.Rows);
        vm.CancelRename();
        Assert.Equal(DeviceKind.Headset, Assert.Single(vm.Rows).Card.Device.Kind);
        vm.Navigate(manage: true);
        Assert.False(vm.Searching);
        Assert.True(vm.Manage);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "键盘";
        vm.Navigate(settings: true);
        Assert.Empty(vm.SearchText);
        Assert.False(vm.Searching);
        Assert.False(vm.BeginSearch());
    }

    private static void CheckDeviceSearch(MainWindow window, PanelViewModel vm, DeviceCard[] cards,
        Action<string, double, int> layout)
    {
        var hidden = cards.Single(c => c.Device.Kind == DeviceKind.Keyboard) with
        {
            Id = "hidden-example", Title = "书房键盘", Options = new(Alias: "书房键盘", Hidden: true)
        };
        vm.Display([.. cards, hidden], Now, false);
        Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.F));
        layout("search-blank", 1, 345);
        Assert.True(vm.Searching);
        Assert.False(vm.ShowHeading);
        Assert.False(vm.ShowSearchButton);
        Assert.Equal(5, vm.Rows.Count);
        Assert.True(window.FindBox.ActualWidth > 180);
        window.FindBox.SetCurrentValue(TextBox.TextProperty, "蓝牙 键盘");
        layout("search-keyboard", 1, 430);
        Assert.Equal(2, vm.Rows.Count);
        Assert.Equal(2, Descendants<Button>(window.DeviceList).Count(b => b.Command == vm.SelectDevice));
        Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.ImeProcessed, source: window.FindBox));
        window.FindBox.SetCurrentValue(TextBox.TextProperty, "查不到的设备");
        layout("search-empty", 1, 345);
        Assert.Equal("clear-search", vm.EmptyCommand);
        Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.Enter, source: window.FindBox));
        window.ClearSearch();
        Assert.Equal(5, vm.Rows.Count);
        vm.SearchText = "书房";
        layout("search-hidden", 1, 345);
        Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Enter, source: window.FindBox));
        Assert.Equal(hidden.Id, vm.Selected?.Id);
        Assert.False(window.TryHandleShortcut(ModifierKeys.Control, Key.F));
        Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
        Assert.True(vm.Searching);
        Assert.Equal("书房", vm.SearchText);
        Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
        Assert.False(vm.Searching);
        Assert.False(vm.Manage);
        vm.Display(cards, Now, false);
        layout("search-restored", 1, 430);
        Assert.Equal(Visibility.Visible, window.FindButton.Visibility);
    }
}
