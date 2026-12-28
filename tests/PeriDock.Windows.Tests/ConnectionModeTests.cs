using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

// Synthetic channels for the view model and the off-screen WPF test. No hardware access.
internal static class KeyboardModes
{
    internal static readonly Endpoint Ble = new(new("keyboard", LinkKind.BluetoothLE),
        "蓝牙测试键盘", DeviceKind.Keyboard, LinkState.Online, Vendor.NuPhy);
    internal static readonly Endpoint Radio = new(new("radio", LinkKind.Receiver, 1),
        "测试键盘接收器", DeviceKind.Keyboard, LinkState.Unknown, Vendor.NuPhy);
    internal static readonly Endpoint Cable = new(new("cable", LinkKind.Cable),
        "有线测试键盘", DeviceKind.Keyboard, LinkState.Unknown, Vendor.NuPhy);

    internal static DeviceCard Card(DateTimeOffset now, bool includeRadio, bool radioPresent, bool reading = true)
    {
        var settings = new Preferences();
        settings.Groups[Ble.Id] = Ble.Id;
        settings.Groups[Cable.Id] = Ble.Id;
        if (includeRadio) settings.Groups[Radio.Id] = Ble.Id;
        var cells = new RecordedCell[] { new(new(Cell.Main, 72, null, Origin.Gatt, now, now), now) };
        var channels = new List<ChannelView>
        {
            reading ? new(Ble, LinkState.Online, Failure.None, cells, cells, false)
                : new(Ble, LinkState.Offline, Failure.Disconnected, cells, [], false)
        };
        if (radioPresent) channels.Add(new(Radio, LinkState.Unknown, Failure.Unsupported, [], [], false));
        return Assert.Single(DeviceLayout.Cards(channels, settings));
    }

    internal static DeviceCard RememberedRadio()
    {
        var offline = new ChannelView(Radio, LinkState.Offline, Failure.Disconnected, [], [], false);
        return new(Radio.Id, Radio.Name, new(), offline, [offline], false);
    }

    internal static DeviceCard Node75Radio(DateTimeOffset now, bool bluetooth = false)
    {
        var receiver = HidCatalog.Classify(new Endpoint(new("radio", LinkKind.Usb), "Node 75 LP Dongle",
            DeviceKind.Other, LinkState.Unknown, Interfaces:
            [
                new("a", 0x19f5, 0x2620, 0x43, 0, 1, 6, 9, 2, 0),
                new("b", 0x19f5, 0x2620, 0x43, 1, 1, 6, 20, 2, 0),
                new("c", 0x19f5, 0x2620, 0x43, 2, 1, 2, 6, 0, 0),
                new("d", 0x19f5, 0x2620, 0x43, 2, 1, 0x80, 3, 0, 0),
                new("e", 0x19f5, 0x2620, 0x43, 2, 0xc, 1, 3, 0, 0),
                new("f", 0x19f5, 0x2620, 0x43, 3, 1, 0, 65, 65, 0)
            ]));
        var prefs = new Preferences();
        prefs.Groups[Ble.Id] = prefs.Groups[receiver.Id] = prefs.Groups[Cable.Id] = Ble.Id;
        var ble = Card(now, false, false, bluetooth).Active;
        var radio = new ChannelView(receiver, LinkState.Unknown, Failure.Unsupported, [], [], false);
        return Assert.Single(DeviceLayout.Cards([ble, radio], prefs));
    }

    internal static DeviceCard WiredOnly()
    {
        var cable = HidCatalog.Classify(new Endpoint(new("cable", LinkKind.Usb), "Node 75 LP",
            DeviceKind.Keyboard, LinkState.Unknown, Interfaces:
            [
                new("a", 0x19f5, 0x1030, 0x28, 0, 1, 6, 9, 2, 0),
                new("f", 0x19f5, 0x1030, 0x28, 3, 1, 0, 65, 65, 0)
            ]));
        var wired = new ChannelView(cable, LinkState.Online, Failure.Unsupported, [], [], false);
        var settings = new Preferences();
        settings.Groups[Ble.Id] = Ble.Id;
        settings.Groups[cable.Id] = Ble.Id;
        return Assert.Single(DeviceLayout.Cards([wired], settings));
    }
}

public sealed class ConnectionModeTests
{
    private sealed class KeyboardInventory : IDiscovery
    {
        public event Action? Changed { add { } remove { } }
        public event Action<DeviceRemoval>? Removed;
        public void Replug() => Removed?.Invoke(new(KeyboardModes.Cable.BusId));
        public Task<ScanResult> ScanAsync(CancellationToken token) =>
            Task.FromResult(new ScanResult([KeyboardModes.Ble, KeyboardModes.Cable]));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PickerBindsOnlyTheTwoConnectionsThatWereOnScreen(bool startOnCable)
    {
        var inventory = new KeyboardInventory();
        var prefs = new Preferences();
        prefs.Devices[KeyboardModes.Ble.Id] = new("shared keyboard", Low: 36);
        await using var monitor = new DeviceMonitor(inventory, [], prefs, TimeProvider.System);
        await monitor.RefreshAsync();
        var panel = new PanelViewModel();
        var source = startOnCable ? KeyboardModes.Cable : KeyboardModes.Ble;
        var peer = startOnCable ? KeyboardModes.Ble : KeyboardModes.Cable;
        void Display() => panel.Display(monitor.Snapshot(), DateTimeOffset.UtcNow, false);
        Display();
        panel.Open(source.Id, connections: true);
        panel.MergeId = peer.Id;
        panel.UseOtherSettings = startOnCable;
        Assert.True(panel.CanBind);
        inventory.Replug();
        await monitor.RefreshAsync();
        ConnectionBinding Confirm() => Assert.IsType<ConnectionBinding>(
            panel.PrepareBinding(monitor.Snapshot().Single(c => c.Id == source.Id)));
        Assert.False(monitor.TryMerge(Confirm()));
        Assert.Equal(2, monitor.Snapshot().Count);
        Display();
        Assert.Equal(peer.Id, panel.MergeId);
        Assert.True(monitor.TryMerge(Confirm()));
        var joined = Assert.Single(monitor.Snapshot());
        Assert.Equal("shared keyboard", joined.Title);
        Assert.Equal(36, joined.Options.Low);
    }

    [Fact]
    public void EachModeUsesItsOwnNameEvenWithASharedAliasAndAnUnpluggedMember()
    {
        var active = KeyboardModes.WiredOnly().Active;
        var prefs = new Preferences();
        prefs.Groups[KeyboardModes.Ble.Id] = prefs.Groups[active.Device.Id] = KeyboardModes.Ble.Id;
        prefs.Devices[KeyboardModes.Ble.Id] = new("共用别名");
        prefs.KnownConnections[active.Device.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, "NuPhy Node 75 LP");
        var ble = new ChannelView(KeyboardModes.Ble with { Label = " " }, LinkState.Online, Failure.None, [], [], false);
        var group = Assert.Single(DeviceLayout.Cards([ble], prefs));
        var pair = BoundModeRow.For(group);
        Assert.Equal(2, pair.Length);
        Assert.Equal("共用别名", group.Title);
        Assert.Equal(KeyboardModes.Ble.Name, Assert.Single(pair, r => r.Name == "蓝牙").Model);
        Assert.Equal("NuPhy Node 75 LP", Assert.Single(pair, r => r.Name == "有线").Model);
        var switched = BoundModeRow.For(Assert.Single(DeviceLayout.Cards([active], prefs)));
        Assert.Equal("NuPhy Node 75 LP", Assert.Single(switched, r => r.Name == "有线").Model);
        var unknown = Assert.Single(switched, r => r.Name == "蓝牙");
        Assert.Equal("未记录名称", unknown.Model);
        Assert.DoesNotContain(unknown.Id, unknown.DetachLabel);
    }

    [Fact]
    public void TwoMouseReceiversKeepDistinctNamesAndRemoveOnlyTheirOwnChannel()
    {
        var current = new Endpoint(new("receiverA", LinkKind.Receiver), "无线接收器", DeviceKind.Mouse,
            LinkState.Online, Vendor.Atk, Label: "无线鼠标 · ATK 接收器 M");
        string other = new ChannelKey("receiverB", LinkKind.Receiver).Id;
        var prefs = new Preferences();
        prefs.Groups[current.Id] = prefs.Groups[other] = prefs.Groups[new ChannelKey("wired", LinkKind.Cable).Id] = current.Id;
        prefs.KnownConnections[other] = new(DeviceKind.Mouse, Vendor.Lamzu, null) { ReceiverModel = "LAMZU Maya X" };
        var card = Assert.Single(DeviceLayout.Cards([new(current, LinkState.Online, Failure.None, [], [], false)], prefs));
        var vm = new PanelViewModel();
        var removed = new List<string?>();
        vm.Requested += (action, id) => { if (action == "detach") removed.Add(id); };
        vm.Display([card], DateTimeOffset.UtcNow, false);
        vm.Open(card.Id);
        Assert.False(vm.MixedKinds);
        var first = Assert.Single(vm.BoundModes, r => r.Name == "2.4G 1");
        var second = Assert.Single(vm.BoundModes, r => r.Name == "2.4G 2");
        Assert.Equal(current.Label, first.Model);
        Assert.Equal("LAMZU Maya X", second.Model);
        Assert.Contains(first.Model, first.DetachLabel);
        Assert.Contains(second.Model, second.DetachLabel);
        vm.DetachConnection.Execute(second);
        vm.DetachConnection.Execute(first);
        Assert.Equal([other, current.Id], removed);
    }

    [Theory]
    [InlineData(DeviceKind.Other, "无电量数据", "USB 配件")]
    [InlineData(DeviceKind.Keyboard, "暂未适配", "USB 键盘")]
    [InlineData(DeviceKind.Mouse, "暂未适配", "USB 鼠标")]
    public void UnknownUsbRemainsSelectableWithoutAssumingItHasABattery(DeviceKind kind, string status, string hint)
    {
        var now = DateTimeOffset.UtcNow;
        var usb = new Endpoint(new("usb", LinkKind.Usb), "测试设备", kind, LinkState.Unknown);
        var channel = new ChannelView(usb, LinkState.Unknown, Failure.Unsupported, [], [], false);
        var card = Assert.Single(DeviceLayout.Cards([channel], new()));
        var row = new DeviceRow(card, now);
        Assert.Equal(PanelGroup.Hidden, card.PanelGroup);
        Assert.Equal(status, row.Status);
        Assert.Contains(hint, row.Explanation);
        Assert.Contains(status, row.ChannelDetails);
        Assert.Empty(row.Value);

        var vm = new PanelViewModel();
        var pair = KeyboardModes.Card(now, includeRadio: false, radioPresent: false);
        vm.Display([pair, card], now, false);
        vm.Open(pair.Id);
        Assert.Equal(status, Assert.Single(vm.Others).Status);
        vm.MergeId = card.Id;
        Assert.Equal(kind == DeviceKind.Mouse, vm.HasKindConflict);
        if (vm.HasKindConflict)
        {
            Assert.Null(vm.PrepareBinding(pair));
            vm.KindConfirmed = true;
        }
        Assert.Equal(card.Id, vm.PrepareBinding(pair)?.Secondary);
    }

    [Fact]
    public void ConnectedCableWithoutBatteryIsDistinctFromAnOfflineKeyboard()
    {
        var card = KeyboardModes.WiredOnly();
        var row = new DeviceRow(card, DateTimeOffset.UtcNow);
        Assert.True(row.Online);
        Assert.False(row.ShowValue);
        Assert.Empty(row.Value);
        Assert.False(row.ShowProgress);
        Assert.Equal("有线 · 已连接", row.Detail);
        Assert.Equal("电量不可用", row.Status);
        Assert.Contains("已连接", row.AccessibleName);
        Assert.Contains("固件", row.Explanation);
        Assert.NotNull(row.IndicatorGuide);
        Assert.Contains("蓝牙", row.Explanation);
        Assert.Contains("已连接 · 电量不可用", row.ChannelDetails);
        var mode = Assert.Single(BoundModeRow.For(card), m => m.Id == KeyboardModes.Cable.Id);
        Assert.Equal("已连接 · 电量不可用", mode.Status);
        Assert.False(mode.Current);
        Assert.StartsWith(mode.Status, new ConnectionChoice(card, remembered: false).Status);
        var vm = new PanelViewModel();
        vm.Display([card], DateTimeOffset.UtcNow, false);
        vm.Open(card.Id);
        Assert.False(vm.ShowOverview);
        Assert.False(vm.ShowHistoryOffer);
        vm.Display([KeyboardModes.Card(DateTimeOffset.UtcNow, includeRadio: false, radioPresent: false)],
            DateTimeOffset.UtcNow, false);
        Assert.True(vm.ShowOverview);
        Assert.Equal("72%", vm.Selected!.Value);
    }

    [Theory]
    [InlineData(LinkKind.Cable, "有线")]
    [InlineData(LinkKind.Receiver, "2.4G")]
    public void IdentifiedKeyboardWithNoPowerReportKeepsItsOwnLinkName(LinkKind link, string label)
    {
        var keyboard = link == LinkKind.Cable ? KeyboardModes.Cable : KeyboardModes.Radio;
        var channel = new ChannelView(keyboard, LinkState.Unknown, Failure.Unsupported, [], [], false);
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([channel], new())), DateTimeOffset.UtcNow);
        Assert.Equal(label, row.Link);
        Assert.Equal("暂未适配", row.Status);
        Assert.Contains(label, row.Explanation);
        Assert.DoesNotContain("未知 USB", row.Explanation);
        Assert.Empty(row.Value);
    }

    [Fact]
    public void ThirdModeKeepsTheOriginalGroupWhenBothPreferencesAreDefault()
    {
        var now = DateTimeOffset.UtcNow;
        var pair = KeyboardModes.Card(now, includeRadio: false, radioPresent: false);
        var third = KeyboardModes.RememberedRadio();
        var vm = new PanelViewModel();
        vm.Display([pair], now, false, [third]);
        vm.Open(pair.Id);
        Assert.Equal(2, vm.BoundModes.Count);
        Assert.All(vm.BoundModes, mode => Assert.False(mode.CanDetach));
        Assert.Equal("继续添加", vm.AddConnectionLabel);
        vm.MergeId = third.Id;
        Assert.Contains($"共用「{pair.Title}」", vm.BindingNote);
        Assert.Equal(new ConnectionBinding(pair, third, pair.Options), vm.PrepareBinding(pair));
        vm.Navigate();
        vm.Display([third], now, false, [pair]);
        vm.Open(third.Id);
        vm.MergeId = pair.Id;
        Assert.False(vm.CanChooseSettings);
        Assert.Contains($"共用「{pair.Title}」", vm.BindingNote);
        Assert.Equal(new ConnectionBinding(pair, third, pair.Options), vm.PrepareBinding(third));
        vm.Alias = "保留输入";
        Assert.Equal(third.Id, vm.PrepareBinding(third)?.Primary);
        Assert.Equal(vm.Alias, vm.PrepareBinding(third)?.Keep.Alias);
    }

    [Fact]
    public void DetachHonoursUnsavedChangesAndCannotReuseAnObsoleteButton()
    {
        var now = DateTimeOffset.UtcNow;
        var all = KeyboardModes.Card(now, includeRadio: true, radioPresent: true);
        var vm = new PanelViewModel();
        var calls = new List<(string, string?)>();
        vm.Requested += (action, id) => calls.Add((action, id));
        vm.Display([all], now, false);
        vm.Open(all.Id);
        Assert.Equal(3, vm.BoundModes.Count);
        Assert.Equal("全部解除", vm.SplitLabel);
        Assert.Equal("蓝牙", Assert.Single(vm.BoundModes, m => m.Current).Name);
        var unplugged = Assert.Single(vm.BoundModes, m => m.Id == KeyboardModes.Cable.Id);
        Assert.Equal("未连接", unplugged.Status);
        Assert.True(unplugged.CanDetach);
        vm.Low = "37";
        vm.DetachConnection.Execute(unplugged);
        Assert.Empty(calls);
        Assert.Contains("尚未保存", vm.Notice);
        vm.Low = "20";
        vm.DetachConnection.Execute(unplugged);
        Assert.Equal(("detach", KeyboardModes.Cable.Id), Assert.Single(calls));
        vm.Display([KeyboardModes.Card(now, includeRadio: false, radioPresent: false)], now, false);
        vm.DetachConnection.Execute(unplugged);
        Assert.Single(calls);
        vm.Navigate();
        Assert.Empty(vm.BoundModes);
    }

    [Fact]
    public void Node75GuideFollowsTheActiveConnectionAndCannotSupplyBatteryData()
    {
        var now = DateTimeOffset.UtcNow;
        var radio = KeyboardModes.Node75Radio(now);
        var row = new DeviceRow(radio, now);
        Assert.Equal(LinkKind.Receiver, radio.Device.Link);
        Assert.Equal("仅识别接收器", row.Status);
        Assert.Null(radio.ConfirmedBattery);
        Assert.Null(row.Percent);
        Assert.Empty(row.Value);
        Assert.False(row.HasReading || row.CanRetry || row.SinglePreview || row.ShowProgress);
        Assert.Contains("同修订", row.UsbCatalogCheck);
        Assert.Contains("蓝牙", row.Explanation);
        var guide = Assert.IsType<Node75Guide>(row.IndicatorGuide);
        Assert.Equal(["1–20%", "21–45%", "46–70%", "71–95%", "96–100%"], guide.Bands.Select(b => b.Range));
        Assert.Equal([8, 16, 24, 32, 40], guide.Bands.Select(b => b.LitWidth));
        Assert.DoesNotContain("%", row.ChannelDetails);
        var vm = new PanelViewModel();
        vm.Display([radio], now, false);
        vm.Open(radio.Id);
        Assert.Contains("Fn + 4", vm.Troubleshooting);
        Assert.False(vm.ShowOverview);
        vm.Display([KeyboardModes.Node75Radio(now, bluetooth: true)], now, false);
        Assert.Null(vm.Selected!.IndicatorGuide);
        Assert.DoesNotContain("Fn + 4", vm.Troubleshooting);
        Assert.Equal("72%", vm.Selected.Value);
        vm.Display([radio], now, false);
        Assert.Same(guide, vm.Selected.IndicatorGuide);
        Assert.Empty(vm.Selected.Value);
        Assert.DoesNotContain(vm.BoundModes, r => r.Current || r.Status.Contains('%'));
    }

    [Fact]
    public void ConnectionChecksKeepPresentEvidenceSeparateFromBoundAndHistoricalData()
    {
        var card = KeyboardModes.Node75Radio(DateTimeOffset.UtcNow);
        var checks = ConnectionCheck.For(card);
        Assert.Equal(3, checks.Count);
        var radio = checks.Single(x => x.Link == "2.4G");
        Assert.Equal("同修订实测受阻", radio.Evidence);
        Assert.Equal("历史样本", radio.Support);
        Assert.Equal("仅识别接收器", radio.State);
        Assert.Equal("未知", radio.Charging);
        Assert.Equal("暂不可读", radio.Battery);
        var missing = checks.Single(x => x.Link == "有线");
        Assert.Equal("未发现", missing.State);
        Assert.Equal("仅有绑定记录", missing.Evidence);
        Assert.Equal("待重连", missing.Support);
        var live = ConnectionCheck.For(KeyboardModes.Node75Radio(DateTimeOffset.UtcNow, bluetooth: true));
        Assert.Equal("已读到百分比", live.Single(x => x.Link == "蓝牙").Battery);
        Assert.Equal("当前可读", live.Single(x => x.Link == "蓝牙").Support);
        Assert.Equal(radio, live.Single(x => x.Link == "2.4G"));
        Assert.All(checks, row => Assert.DoesNotContain("%", row.ToString()));
        var ports = card.Device.Interfaces!;
        foreach (var other in new[]
        {
            card.Device with { Interfaces = ports.Select(i => i with { Revision = 0x44 }).ToArray() },
            card.Device with { Label = "NuPhy Node 75 LP ISO" },
            card.Device with { Name = "Node 75 HP Dongle" },
            card.Device with { Interfaces = [ports[0]] },
            card.Device with { Interfaces = ports.Select(p => p with { InputLength = 65 }).ToArray() },
            card.Device with { Interfaces = [ports[0], ports[1] with { Revision = 0x44 }] },
            card.Device with { UsbMatch = UsbMatch.LayoutMismatch }
        })
        {
            var changed = card.Active with { Device = other };
            var updated = ConnectionCheck.For(card with { Active = changed, Channels = [changed] });
            var otherRadio = updated.Single(x => x.Link == "2.4G");
            Assert.DoesNotContain("同修订", otherRadio.Evidence);
            Assert.NotEqual("历史样本", otherRadio.Support);
        }
    }

    [Fact]
    public void Node75GuideWillNotLeakToAnAliasSiblingOrDisconnectedReceiver()
    {
        var now = DateTimeOffset.UtcNow;
        var card = KeyboardModes.Node75Radio(now);
        var item = card.Active;
        foreach (var changed in new[]
        {
            item with { Discovered = false }, item with { BusReleased = true }, item with { Paused = true },
            item with { State = LinkState.Offline }, item with { Error = Failure.Busy },
            item with { Device = item.Device with { Name = "Node 75 HP Dongle" } },
            item with { Device = item.Device with { Label = "NuPhy Node 75 LP ISO" } },
            item with { Device = item.Device with { Label = null } },
            item with { Device = item.Device with { UsbMatch = UsbMatch.Preview } }
        })
        {
            var row = new DeviceRow(card with { Active = changed, Channels = [changed], Title = "NuPhy Node 75 LP" }, now);
            Assert.Null(row.IndicatorGuide);
        }
    }

    [Fact]
    public void AnUnsupportedReceiverDoesNotClaimTheBluetoothReading()
    {
        var now = DateTimeOffset.UtcNow;
        var card = KeyboardModes.Card(now, includeRadio: true, radioPresent: true, reading: false);
        var vm = new PanelViewModel();
        vm.Display([card], now, false);
        vm.Open(card.Id);
        Assert.Equal("电量暂未适配", Assert.Single(vm.BoundModes, row => row.Name == "2.4G").Status);
        Assert.DoesNotContain(vm.BoundModes, row => row.Current || row.Status.Contains('%'));
        Assert.Empty(vm.Selected!.Value);
        Assert.Contains("暂未适配", vm.Selected.Explanation);
        Assert.Contains("无法确认键盘是否在线", vm.Selected.Explanation);
    }
}
