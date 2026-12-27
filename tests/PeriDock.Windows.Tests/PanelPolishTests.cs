using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

// Synthetic view snapshots only. No Windows services or devices are opened.
public sealed class PanelPolishTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData(LinkKind.Cable)]
    [InlineData(LinkKind.Bluetooth)]
    public void PendingWindowsGaugeExplainsWhyRefreshingDoesNotConfirmTheOldLevel(LinkKind kind)
    {
        var device = new Endpoint(new("keyboard", kind), "键盘", DeviceKind.Keyboard, LinkState.Online);
        var data = new Telemetry();
        var stopped = Now.AddMinutes(20);
        var level = new Cell(Cell.Main, 7, null, Origin.Windows, Now, null, ChargeState.Charging);
        data.Apply(Observation.Report(level), Now);
        data.Apply(Observation.Report(level with { ReadAt = stopped, Charge = ChargeState.NotCharging }), stopped);
        var card = Assert.Single(DeviceLayout.Cards([data.View(device, false, stopped)], new Preferences()));
        var row = new DeviceRow(card, stopped);
        Assert.Equal("等待新电量", row.Status);
        Assert.Equal("Windows 缓存", row.Check.Access);
        Assert.Contains("百分比", row.Check.Next);
        Assert.False(row.IsCritical);
        Assert.Empty(row.ReminderNote);
    }

    [Fact]
    public void EndOfChargingHidesThePreviousLevelUntilTheNewGaugeArrives()
    {
        var device = new Endpoint(new("headset", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        var data = new Telemetry();
        void Level(int percent, int seconds, ChargeState state)
        {
            var at = Now.AddSeconds(seconds);
            data.Apply(Observation.Report(new Cell(Cell.Main, percent, null, Origin.Gatt, at, at, state)), at);
        }
        Level(6, 0, ChargeState.Charging);
        var stopped = Now.AddSeconds(1);
        data.Apply(new Observation(LinkState.Online, [])
            { Status = new(Cell.Main, stopped, ChargeState.Discharging, PowerSource.Battery) }, stopped);
        DeviceCard CardAt(DateTimeOffset at) => Assert.Single(DeviceLayout.Cards([data.View(device, false, at)],
            new Preferences { Devices = { [device.Id] = new(ShowOnTaskbar: true) } }));
        var pending = CardAt(stopped);
        var row = new DeviceRow(pending, stopped);
        Assert.Equal("等待新电量", row.Status);
        Assert.Contains("充电已结束", row.Explanation);
        Assert.False(row.HasReading);
        Assert.Equal("--", row.Value);
        Assert.Empty(row.ReminderNote);
        Assert.Empty(TaskbarDevices.Select([pending], false));
        Assert.False(row.IsCritical);
        Level(73, 2, ChargeState.Discharging);
        var after = CardAt(Now.AddSeconds(2));
        row.Update(after, Now.AddSeconds(2));
        Assert.Equal("73%", row.Value);
        Assert.False(after.Active.WaitingAfterCharge);
        Assert.Equal(73, Assert.Single(TaskbarDevices.Select([after], false)).Percent);
    }

    [Theory]
    [InlineData(ChargeState.Charging, "1 台充电中", false)]
    [InlineData(ChargeState.Discharging, "1 台低电量", true)]
    [InlineData(ChargeState.Unknown, "1 台低电量", true)]
    public void SummaryAndSearchSeparateLowFromAlreadyCharging(ChargeState state, string label, bool warning)
    {
        var source = Card("工作键盘", 8);
        var first = source.Active.Current[0];
        var cell = first with { Value = first.Value with { Charge = state } };
        var view = source.Active with { Last = [cell], Current = [cell] };
        var vm = new PanelViewModel();
        vm.Working(false);
        vm.Display([source with { Active = view, Channels = [view] }, Card("备用", 4, hidden: true)], Now, false);
        Assert.Equal("1 台常用设备  ·  1 台已连接  ·  " + label, vm.Summary);
        Assert.Equal(8, vm.Lowest?.Percent);
        Assert.Equal(warning, vm.Lowest?.IsLow);
        Assert.Equal(warning, vm.Lowest?.IsCritical);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "工作键盘 低电量";
        Assert.Equal(warning ? 1 : 0, vm.Rows.Count);
        vm.SearchText = "工作键盘 充电中";
        Assert.Equal(state == ChargeState.Charging ? 1 : 0, vm.Rows.Count);
    }

    [Fact]
    public void PickerKeepsFreshCardsWithoutRerankingAndInvalidatesForAllBindingChanges()
    {
        var vm = new PanelViewModel();
        var owner = Card("主设备", 38);
        var peer = Card("目标", 90);
        var saved = Card("已移除", 30);
        var other = Card("候选", 31);
        vm.Display([owner, peer, other], Now, false, [saved]);
        vm.Open(owner.Id);
        vm.MergeId = peer.Id;
        var choice = vm.Target;
        var events = new List<string?>();
        vm.PropertyChanged += (_, e) => events.Add(e.PropertyName);
        var newer = Card("目标", 22);
        vm.Display([newer, other, Card("主设备", 39)], Now.AddSeconds(1), false, [saved]);
        Assert.Same(choice, vm.Target);
        Assert.Same(newer, vm.Target?.Card);
        Assert.DoesNotContain(nameof(vm.HasSuggestion), events);
        Assert.DoesNotContain(nameof(vm.Target), events);
        var named = newer with { Title = "更名", Options = new(Hidden: true, Low: 35) };
        vm.Display([owner, named, other], Now.AddSeconds(2), false, [saved]);
        Assert.Same(choice, vm.Target);
        Assert.Equal("更名", vm.Target?.Title);
        Assert.Contains("已隐藏", vm.Target?.Status);
        Assert.Equal(35, vm.Target?.Options.Low);
        Assert.Same(choice, vm.Others[^1]);
        Assert.True(vm.CanChooseSettings);
        vm.Alias = "未保存";
        vm.Display([owner, named, other], Now.AddSeconds(3), false, [saved with { Title = "历史新名称" }]);
        Assert.False(vm.CanChooseSettings);
        Assert.Contains(vm.Others, x => x.Title == "历史新名称");
        var off = named.Active with { State = LinkState.Offline, Error = Failure.Disconnected, Current = [] };
        vm.Display([owner, named with { Active = off, Channels = [off] }, other], Now.AddSeconds(4), false);
        Assert.Contains("未连接", vm.Target?.Status);
        Assert.DoesNotContain(vm.Others, x => x.Id == saved.Id);
        vm.Display([owner, other], Now.AddSeconds(5), false);
        Assert.Null(vm.MergeId);
        Assert.Equal("未保存", vm.Alias);
    }

    [Fact]
    public void RepeatedBatteryTicksDoNotClearManualSelectionOrBypassIdentityConfirmation()
    {
        var vm = new PanelViewModel();
        var a = Card("主设备", 72);
        var b = Card("原设备", 41);
        vm.Display([a, b], Now, false);
        vm.Open(a.Id);
        vm.MergeId = b.Id;
        var events = new List<string?>();
        vm.Selected!.PropertyChanged += (_, e) => events.Add(e.PropertyName);
        vm.Display([a, b], Now, false);
        Assert.Empty(events);
        var changed = b.Active with { Device = b.Device with { Kind = DeviceKind.Keyboard } };
        vm.Display([a, b with { Active = changed, Channels = [changed] }], Now.AddSeconds(1), false);
        Assert.True(vm.HasKindConflict);
        Assert.Null(vm.PrepareBinding(a));
        var empty = changed with { Device = changed.Device with { ReceiverSlots = 2 }, Current = [], Last = [] };
        vm.Display([a, b with { Active = empty, Channels = [empty] }], Now.AddSeconds(2), false);
        Assert.Empty(vm.Others);
        Assert.Null(vm.Target);
    }

    private static DeviceCard Card(string name, int? percent, bool hidden = false, bool pinned = false,
        bool paused = false, bool stale = false)
    {
        var endpoint = new Endpoint(new(name, LinkKind.BluetoothLE), name, DeviceKind.Headset, LinkState.Online);
        var at = stale ? Now.AddHours(-1) : Now;
        var sample = new RecordedCell(new(Cell.Main, percent, percent == null ? BatteryTier.Low : null,
            Origin.Gatt, at, at, ChargeState.NotCharging), at);
        var view = new ChannelView(endpoint, LinkState.Online, Failure.None, [sample],
            paused || stale ? [] : [sample], paused);
        return new(endpoint.Id, name, new(Hidden: hidden, Paused: paused), view, [view], pinned);
    }

    [Fact]
    public void NotificationHintFollowsTheCurrentSettingWithoutChangingTheDeviceDraft()
    {
        int reads = 0;
        var block = NotificationBlock.User;
        var vm = new PanelViewModel { ReadNotificationBlock = () => { reads++; return block; } };
        var card = Assert.Single(DeviceLayout.Cards([Card("模拟设备", 15).Active], new Preferences()));
        vm.Display([card], Now, false);
        Assert.Equal(0, reads);
        vm.Open(card.Id);
        var row = vm.Selected!;
        Assert.True(row.NotificationsBlocked);
        Assert.True(row.CanOpenNotificationSettings);
        Assert.Contains("Windows 通知已关闭", row.ReminderNote);
        Assert.DoesNotContain("待发送", row.ReminderNote);
        vm.Low = "25";
        block = NotificationBlock.Policy;
        vm.RefreshNotificationBlock();
        Assert.False(row.CanOpenNotificationSettings);
        Assert.Contains("系统策略", row.NotificationWarning);
        block = NotificationBlock.None;
        vm.Display([card], Now, false);
        Assert.False(row.NotificationsBlocked);
        Assert.Contains("待发送", row.ReminderNote);
        Assert.Equal("25", vm.Low);
    }

    [Fact]
    public void LowestUsesOnlyVisibleCurrentPercentagesRegardlessOfCustomOrderAndPin()
    {
        var vm = new PanelViewModel();
        var pinned = Card("固定", 85, pinned: true);
        var fresh = Card("当前", 16);
        vm.Display([pinned, Card("旧值", 3, stale: true), Card("已暂停", 4, paused: true),
            Card("隐藏", 2, hidden: true), Card("档位", null), fresh], Now, true);
        Assert.True(vm.HasLowest);
        Assert.Equal(fresh.Id, vm.Lowest!.Id);
        Assert.Contains("16%", vm.LowestHint);
        vm.OpenLowest.Execute(null);
        Assert.Equal(fresh.Id, vm.Selected!.Id);
        vm.Navigate(manage: true);
        Assert.False(vm.HasLowest);
        vm.OpenLowest.Execute(null);
        Assert.True(vm.Home);
        vm.Navigate(manage: false);
        vm.SetPaused(true);
        Assert.False(vm.HasLowest);
        Assert.Empty(vm.LowestHint);
        vm.SetPaused(false);
        Assert.False(vm.HasLowest);
        vm.Display([Card("档位", null), Card("旧值", 3, stale: true)], Now, false);
        Assert.False(vm.HasLowest);
    }

    [Fact]
    public void LowestAndAccessibleTextFollowLiveRowsIncludingZero()
    {
        var vm = new PanelViewModel();
        vm.Display([Card("甲", 24), Card("乙", 83)], Now, true);
        var list = vm.Rows;
        Assert.Same(list[0], vm.Lowest);
        vm.Display([Card("甲", 24), Card("乙", 0)], Now, true);
        Assert.Same(list, vm.Rows);
        Assert.Same(list[1], vm.Lowest);
        Assert.Contains("0%", list[1].AccessibleName);
        Assert.Contains("电量紧急", list[1].AccessibleName);
        vm.Display([Card("甲", 24), Card("乙", 0, stale: true)], Now, true);
        Assert.Same(list[0], vm.Lowest);
        Assert.Contains("读数已过期", list[1].AccessibleName);
        Assert.DoesNotContain("0%", list[1].AccessibleName);
    }

    [Theory]
    [InlineData(BatteryPosition.Unspecified, false)]
    [InlineData(BatteryPosition.Left, false)]
    [InlineData(BatteryPosition.Unspecified, true)]
    [InlineData(BatteryPosition.Left, true)]
    public void SingleBatteryChangesNotifyEveryChangedScalarWithoutResettingTheCard(BatteryPosition position, bool bound)
    {
        var options = new Preferences();
        var original = Card("耳机", 75);
        options.Devices[original.Id] = new(SnoozeUntil: Now.AddMinutes(3));
        DeviceCard Frame(int level, int minute, ChargeState charge = ChargeState.Discharging)
        {
            var time = Now.AddMinutes(minute);
            var sample = new RecordedCell(new("battery", level, null, Origin.Gatt, time, time, charge, Position: position), time);
            var active = original.Active with { Current = [sample], Last = [sample] };
            if (!bound) return Assert.Single(DeviceLayout.Cards([active], options));
            var receiver = new Endpoint(new("receiver", LinkKind.Receiver), "接收器", DeviceKind.Headset, LinkState.Offline);
            options.Groups[active.Device.Id] = options.Groups[receiver.Id] =
                options.Groups[new ChannelKey("cable", LinkKind.Cable).Id] = original.Id;
            return Assert.Single(DeviceLayout.Cards([active,
                new(receiver, LinkState.Offline, Failure.Disconnected, [], [], false)], options));
        }

        var row = new DeviceRow(Frame(75, 0), Now);
        HashSet<string> raised = [];
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        var properties = typeof(DeviceRow).GetProperties().Where(p => p.PropertyType.IsValueType ||
            p.PropertyType == typeof(string)).ToArray();
        void Compare(DeviceCard frame, int minute)
        {
            var before = properties.Select(p => p.GetValue(row)).ToArray();
            raised.Clear();
            row.Update(frame, Now.AddMinutes(minute));
            Assert.DoesNotContain("", raised);
            var expected = new DeviceRow(frame, Now.AddMinutes(minute));
            for (int i = 0; i < properties.Length; i++)
            {
                var property = properties[i];
                var actual = property.GetValue(row);
                Assert.Equal(property.GetValue(expected), actual);
                if (!Equals(before[i], actual)) Assert.Contains(property.Name, raised);
            }
            Assert.Equal(expected.Parts.ToArray(), row.Parts.ToArray());
        }

        Compare(Frame(21, 0), 1);
        Compare(Frame(20, 2), 2);
        Assert.Contains("暂缓", row.ReminderNote);
        Compare(Frame(20, 2), 3);
        Assert.Contains("待发送", row.ReminderNote);
        options.Alerts[original.Id + "/battery"] = AlertSeverity.Low;
        Compare(Frame(19, 4), 4);
        Assert.Contains("已请求 Windows", row.ReminderNote);
        Assert.DoesNotContain("已发送", row.ReminderNote);
        Compare(Frame(10, 5), 5);
        Compare(Frame(0, 6), 6);
        Compare(Frame(100, 7), 7);
        row.Update(Frame(100, 8, ChargeState.Full), Now.AddMinutes(8));
        Assert.Contains("", raised);
        Assert.Equal("已充满", row.Charge);
        raised.Clear();
        row.Update(Card("耳机", 55, stale: true), Now.AddMinutes(9));
        Assert.Contains("", raised);
        Assert.False(row.HasReading);
        Assert.Empty(row.Parts);
        Assert.Equal("--", row.Value);
        Assert.Equal("读数已过期", row.Status);
        var offline = row.Card.Active with { State = LinkState.Offline };
        row.Update(row.Card with { Active = offline, Channels = [offline] }, Now.AddMinutes(10));
        Assert.Equal("未连接", row.Status);
        Assert.Empty(row.Value);
    }

    [Fact]
    public void RememberedDevicesAreRequestedOnlyWhileViewingDetailsAndRefreshOnOpen()
    {
        int reads = 0;
        var current = Card("current", 70);
        var saved = Card("saved", 40);
        var vm = new PanelViewModel { ReadRememberedConnections = () => { reads++; return [saved]; } };
        vm.Display([current], Now, false);
        vm.Navigate(manage: true);
        vm.Display([current], Now.AddMinutes(1), false);
        Assert.Equal(0, reads);
        vm.Open(current.Id);
        Assert.Equal(1, reads);
        Assert.Equal(saved.Id, Assert.Single(vm.Others).Id);
        saved = Card("second", 50);
        vm.Display([current], Now.AddMinutes(2), false);
        Assert.Equal(saved.Id, Assert.Single(vm.Others).Id);
        vm.Navigate();
        vm.Display([current], Now.AddMinutes(3), false);
        Assert.Equal(2, reads);
        Assert.Empty(vm.Others);
    }

    [Fact]
    public void EqualUsbDescriptorsSkipRebuildButReplacementAndChangedCapabilitiesDoNot()
    {
        var profile = new HidInterface("a", 0xeeee, 1, 2, 3, 0xff60, 0x61, 33, 33, 0);
        DeviceCard Frame(HidInterface port, string product = "USB")
        {
            var ep = new Endpoint(new("same", LinkKind.Receiver, 1), product, DeviceKind.Keyboard,
                LinkState.Unknown, Interfaces: [port]);
            var sample = new RecordedCell(new(Cell.Main, 42, null, Origin.VendorHid, Now, Now), Now);
            var channel = new ChannelView(ep, LinkState.Online, Failure.None, [sample], [sample], false);
            return Assert.Single(DeviceLayout.Cards([channel], new()));
        }
        var row = new DeviceRow(Frame(profile), Now);
        HashSet<string> changed = [];
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");
        var next = Frame(profile with { });
        row.Update(next, Now.AddSeconds(5));
        Assert.Same(next, row.Card);
        Assert.DoesNotContain("", changed);
        Assert.DoesNotContain(nameof(row.CardDetail), changed);
        row.Update(Frame(profile), Now.AddMinutes(1));
        Assert.Contains(nameof(row.CardDetail), changed);
        Assert.Contains("1 分钟前", row.CardDetail);
        foreach (var update in new[] { Frame(profile with { Revision = 9 }), Frame(profile with { HandleKey = "other" }),
            Frame(profile with { DedicatedReport = 9 }), Frame(profile, "replacement") })
        {
            row.Update(Frame(profile), Now);
            changed.Clear();
            row.Update(update, Now);
            Assert.Contains("", changed);
        }
    }

    [Fact]
    public void MinimumHintAndSummaryChangeEvenWhenTheLowestCardIsReused()
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        vm.Display([Card("甲", 72), Card("乙", 84)], Now, false);
        var lowest = vm.Lowest;
        HashSet<string> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");
        vm.Display([Card("甲", 72), Card("乙", 84)], Now.AddSeconds(3), false);
        Assert.DoesNotContain(nameof(vm.Summary), changed);
        Assert.DoesNotContain(nameof(vm.Lowest), changed);
        Assert.DoesNotContain(nameof(vm.LowestHint), changed);
        vm.Display([Card("甲", 10), Card("乙", 84)], Now.AddSeconds(5), false);
        Assert.Same(lowest, vm.Lowest);
        Assert.Contains(nameof(vm.LowestHint), changed);
        Assert.Contains(nameof(vm.Summary), changed);
        Assert.Contains("10%", vm.LowestHint);
        Assert.Contains("1 台低电量", vm.Summary);
        changed.Clear();
        vm.Display([Card("甲", 10), Card("乙", 4)], Now.AddSeconds(6), false);
        Assert.Contains(nameof(vm.Lowest), changed);
        Assert.Equal("乙", vm.Lowest?.Title);
        vm.Display([Card("档位", null)], Now.AddSeconds(7), false);
        Assert.Null(vm.Lowest);
        Assert.Contains("1 台低电量", vm.Summary);
        vm.Display([], Now.AddSeconds(8), false);
        Assert.Contains(nameof(vm.ShowPlaceholder), changed);
        Assert.True(vm.Empty && vm.ShowPlaceholder);
    }

    [Fact]
    public void HomeTickDoesNotRaiseHiddenEditorsAndStillNotifiesSortAndModeChanges()
    {
        var vm = new PanelViewModel();
        var card = Card("headset", 80);
        vm.Display([card], Now, false);
        HashSet<string> changed = [];
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName ?? "");
        vm.Display([card], Now.AddSeconds(4), false);
        Assert.DoesNotContain(nameof(vm.Chart), changed);
        Assert.DoesNotContain(nameof(vm.Selected), changed);
        Assert.DoesNotContain(nameof(vm.SortLabel), changed);
        vm.Display([card], Now.AddSeconds(5), true);
        Assert.Contains(nameof(vm.SortLabel), changed);
        vm.Open(card.Id);
        changed.Clear();
        vm.Display([], Now.AddSeconds(6), true);
        Assert.Contains(nameof(vm.Home), changed);
        Assert.Contains(nameof(vm.Selected), changed);
        Assert.True(vm.Home);
    }

    [Fact]
    public void BoundRowsRebuildForPeerChangesEvenWhenPrimarySamplesAreEqual()
    {
        var primary = Card("A", 80).Active;
        var peer = Card("B", 55, stale: true).Active;
        var settings = new Preferences();
        settings.Groups[peer.Device.Id] = primary.Device.Id;
        DeviceCard Group(ChannelView other) => Assert.Single(DeviceLayout.Cards([primary, other], settings));
        var row = new DeviceRow(Group(peer), Now);
        var raised = new List<string>();
        row.PropertyChanged += (_, e) => raised.Add(e.PropertyName ?? "");
        row.Update(Group(peer with { Last = peer.Last.ToArray() }), Now.AddSeconds(1));
        Assert.DoesNotContain("", raised);
        row.Update(Group(peer with { Error = Failure.Busy }), Now.AddSeconds(2));
        Assert.Contains("", raised);
        Assert.Contains("接口被占用", row.ChannelDetails);
        raised.Clear();
        row.Update(Group(peer with { State = LinkState.Offline }), Now.AddSeconds(3));
        Assert.Contains("", raised);
        Assert.Contains("未连接", row.ChannelDetails);
        raised.Clear();
        row.Update(Group(peer) with { MissingLinks = [LinkKind.Cable], UndiscoveredChannels = 1 }, Now.AddSeconds(4));
        Assert.Contains("", raised);
        Assert.Contains("有线", row.ChannelDetails);
    }

    [Fact]
    public void RetentionAndDeletionNeedDistinctConsentBeforeAnyChange()
    {
        var vm = new PanelViewModel();
        static bool Unexpected(string _) => throw new InvalidOperationException("Unexpected confirmation");
        Assert.True(vm.ConfirmHistoryChange(true, 7, Unexpected));
        vm.SetHistory(new BatteryHistory(null, Now), true, 1);
        Assert.True(vm.ConfirmHistoryChange(true, 7, Unexpected));
        Assert.True(vm.ConfirmHistoryChange(true, 1, Unexpected));
        vm.SetHistory(new BatteryHistory(null, Now), true, 7);
        Assert.True(vm.ConfirmHistoryChange(true, 7, Unexpected));
        var prompts = new List<string>();
        var restored = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.HistoryEnabled)) restored++; };
        Assert.False(vm.ConfirmHistoryChange(true, 1, question => { prompts.Add(question); return false; }));
        Assert.False(vm.ConfirmHistoryChange(false, 7, question => { prompts.Add(question); return false; }));
        Assert.Equal(2, restored);
        Assert.Collection(prompts, text => Assert.Contains("24 小时", text), text => Assert.Contains("清空", text));
        Assert.True(vm.HistoryEnabled && vm.AllowWeek);
        Assert.True(vm.ConfirmHistoryChange(true, 1, question => question == prompts[0]));
        Assert.True(vm.ConfirmHistoryChange(false, 7, question => question == prompts[1]));
        Assert.Equal(2, restored);
    }

    [Fact]
    public void EmptyStateChoosesRecoveryActionAndDismissalKeepsTheActivePage()
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        Assert.Equal("bluetooth", vm.EmptyCommand);
        var card = Card("不可见", 12, hidden: true);
        vm.Display([card], Now, false);
        Assert.True(vm.Empty);
        Assert.Equal("all", vm.EmptyCommand);
        Assert.DoesNotContain(card.Title, vm.EmptyHint);
        vm.SetPaused(true);
        Assert.Equal("pause-all", vm.EmptyCommand);
        vm.SetPaused(false);
        Assert.Equal("all", vm.EmptyCommand);
        vm.Navigate(manage: true);
        vm.Open(card.Id);
        vm.Alias = "编辑中";
        vm.Message("操作提示");
        vm.DismissNotice.Execute(null);
        Assert.False(vm.HasNotice);
        Assert.True(vm.Details);
        Assert.Equal("编辑中", vm.Alias);
    }
}
