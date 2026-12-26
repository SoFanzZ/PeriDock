using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

// Synthetic view snapshots only. No Windows services or devices are opened.
public sealed class PanelPolishTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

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
    [InlineData(BatteryPosition.Unspecified)]
    [InlineData(BatteryPosition.Left)]
    public void SingleBatteryChangesNotifyEveryChangedScalarWithoutResettingTheCard(BatteryPosition position)
    {
        var options = new Preferences();
        var original = Card("耳机", 75);
        options.Devices[original.Id] = new(SnoozeUntil: Now.AddMinutes(3));
        DeviceCard Frame(int level, int minute, ChargeState charge = ChargeState.Discharging)
        {
            var time = Now.AddMinutes(minute);
            var sample = new RecordedCell(new("battery", level, null, Origin.Gatt, time, time, charge, Position: position), time);
            var active = original.Active with { Current = [sample], Last = [sample] };
            return Assert.Single(DeviceLayout.Cards([active], options));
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
