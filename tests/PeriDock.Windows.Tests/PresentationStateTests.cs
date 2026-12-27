using System.Globalization;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed class PresentationStateTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);

    private static DeviceCard Card(Endpoint device, Failure error, params RecordedCell[] readings)
    {
        var active = new ChannelView(device, device.Connection, error, readings, readings, false);
        return new(device.Id, device.Name, new(ShowOnTaskbar: true), active, [active], false);
    }

    private static RecordedCell Ear(BatteryPosition position, int percent, int age)
    {
        var at = Now.AddMinutes(-age);
        return new(new(position.ToString(), percent, null, Origin.Gatt, at, at, Position: position), at);
    }

    [Fact]
    public void AListeningReceiverIsNotWaitingForAConnectionOrOverridingAHiddenPreference()
    {
        var receiver = new Endpoint(new("rx", LinkKind.Receiver), "无线接收器", DeviceKind.Keyboard,
            LinkState.Unknown, PreviewProtocol: true) { ListenOnly = true };
        var card = Card(receiver, Failure.Pending);
        var listening = card.Active with { PreviewEnabled = true };
        card = card with { Active = listening, Channels = [listening] };
        Assert.Contains("等待上报", TrayTooltip.Resolve([card], false));
        Assert.DoesNotContain("%", TrayTooltip.Resolve([card], false));
        Assert.Contains("等待设备连接", TrayTooltip.Resolve([card with { Options = new(Hidden: true) }], false));
        var missing = listening with { State = LinkState.Offline, Error = Failure.Disconnected,
            Discovered = false, PreviewEnabled = false };
        var row = new DeviceRow(card with { Active = missing, Channels = [missing] }, Now);
        Assert.False(row.SinglePreview || row.MultiSlot || row.CanRetry);
        row.Update(card, Now);
        Assert.True(row.SinglePreview && row.CanStartOrStopPreview);
    }

    [Fact]
    public void ChargeHintDoesNotCombineATimestampOnOneEarAndChargeOnAnother()
    {
        var device = new Endpoint(new("ears", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        var left = Ear(BatteryPosition.Left, 77, 1);
        var right = Ear(BatteryPosition.Right, 86, 0);
        right = right with { Value = right.Value with { Source = Origin.Windows, SampledAt = null, Charge = ChargeState.Charging } };
        var card = Card(device, Failure.None, left, right);
        var vm = new PanelViewModel();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.ChargeTargetIndex = 1;
        Assert.Contains("同一部件", vm.ChargeHint);
        left = left with { Value = left.Value with { Charge = ChargeState.Charging } };
        vm.Display([Card(device, Failure.None, left, right)], Now, false);
        Assert.Contains("80%", vm.ChargeHint);
    }

    [Fact]
    public void ANewSingleEarSampleUpdatesTheDiagnosticTimeEvenIfTheOtherEarHasANewerArchive()
    {
        var device = new Endpoint(new("ears", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        DeviceCard EarOnly(int age)
        {
            var card = Card(device, Failure.None, Ear(BatteryPosition.Left, 42, age));
            var channel = card.Active with { Last = [card.Active.Current[0], Ear(BatteryPosition.Right, 89, 0)] };
            return card with { Active = channel, Channels = [channel] };
        }
        var row = new DeviceRow(EarOnly(8), Now);
        var updated = false;
        row.PropertyChanged += (_, e) => updated |= string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(row.LastSuccess);
        row.Update(EarOnly(4), Now);
        Assert.True(updated);
        Assert.Equal(Now.AddMinutes(-4).ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture), row.LastSuccess);
    }

    [Fact]
    public void SharedInterfaceFeedbackFollowsTheActualRestoredChannels()
    {
        var receiver = new Endpoint(new("rx", LinkKind.Receiver), "接收器", DeviceKind.Mouse, LinkState.Unknown);
        var card = Card(receiver, Failure.Busy);
        string Restored(params ChannelView[] channels) =>
            RefreshFeedback.AfterRestore([card with { Channels = channels }], receiver.BusId);
        var paused = card.Active with { Paused = true };
        var ready = card.Active with { Error = Failure.None, State = LinkState.Online };
        Assert.Contains("未连接", Restored(ready with { Discovered = false }));
        Assert.Contains("保持暂停", Restored(paused));
        Assert.Contains("再次让出", Restored(paused with { BusReleased = true }));
        Assert.Contains("被占用", Restored(ready, card.Active, paused));
        Assert.Contains("监控已恢复", Restored(ready, paused));
        Assert.Contains("可试读电量", Restored(paused, card.Active with { Error = Failure.PreviewDisabled }));
        Assert.Contains("2 条连接", Restored(ready, ready with { Device = receiver with { Key = new("rx", LinkKind.Receiver, 2) } }));
    }

    [Fact]
    public void RefreshDoesNotCallOldEvidenceNewOrReportAReadOnAReleasedInterface()
    {
        var keyboard = new Endpoint(new("keys", LinkKind.Receiver), "键盘", DeviceKind.Keyboard, LinkState.Online);
        var old = Card(keyboard, Failure.None, Ear(BatteryPosition.Main, 72, 2));
        var current = Card(keyboard, Failure.None, Ear(BatteryPosition.Main, 72, 0));
        string Describe(DeviceCard card, RefreshResult? result = null) =>
            RefreshFeedback.Describe([old], [card], keyboard.Id, result ?? new(true));
        Assert.Contains("暂无新读数", Describe(old));
        Assert.Contains("电量已更新", Describe(current));
        Assert.Contains("刚检查过", Describe(old, new(true, new HashSet<string> { keyboard.Id })));
        var waiting = new RefreshResult(true, new HashSet<string> { keyboard.Id })
        {
            Protection = new Dictionary<string, PollDelay> { [keyboard.Id] = new(TimeProvider.System, TimeSpan.FromSeconds(8)) }
        };
        Assert.Contains("秒后可重试", Describe(old, waiting));
        Assert.DoesNotContain("秒后", Describe(current, waiting));
        var stopped = old.Active with { Device = keyboard with { PreviewProtocol = true }, Error = Failure.PreviewDisabled,
            Current = [], State = LinkState.Unknown, InterruptedBy = PreviewStop.ScreenLock };
        var row = new DeviceRow(old with { Active = stopped, Channels = [stopped] }, Now);
        Assert.Contains("锁屏", row.Explanation);
        Assert.False(row.CanRetry);
        Assert.Empty(row.Value);
        Assert.Contains("正在读取", Describe(old, new(true, null, new HashSet<string> { keyboard.Id })));
        var released = old.Active with { BusReleased = true, Paused = true };
        Assert.Contains("已让出", Describe(old with { Active = released, Channels = [released] }));
        var passive = old.Active with { Device = keyboard with { ListenOnly = true }, PreviewEnabled = true, Error = Failure.Pending };
        var listener = old with { Active = passive, Channels = [passive] };
        Assert.Contains("等待设备上报", Describe(listener));
        Assert.False(new DeviceRow(listener, Now).CanRetry);
        var other = Card(keyboard with { Key = new("other", LinkKind.Cable) }, Failure.None, Ear(BatteryPosition.Main, 70, 0));
        Assert.Contains("1 台设备的电量已更新。部分设备仍在等待上报",
            RefreshFeedback.Describe([old], [listener, other], null, new(true)));
        Assert.DoesNotContain("电量已更新", RefreshFeedback.Describe([old], [listener, other], keyboard.Id, new(true)));
    }

    [Fact]
    public void ChargeHintTracksDraftAndCurrentModeWithoutInventingAChargeCycle()
    {
        var device = new Endpoint(new("usb", LinkKind.Cable), "键盘", DeviceKind.Keyboard, LinkState.Online);
        var sample = new RecordedCell(new(Cell.Main, 100, null, Origin.Windows, Now, null, ChargeState.Charging), Now);
        var card = Card(device, Failure.None, sample);
        var vm = new PanelViewModel();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        Assert.Empty(vm.ChargeHint);
        vm.ChargeTargetIndex = 1;
        Assert.Contains("缺少采样时间", vm.ChargeHint);
        vm.Muted = true;
        Assert.Contains("静音", vm.ChargeHint);
        vm.Muted = false;
        var sampled = sample with { Value = sample.Value with { Source = Origin.Gatt, SampledAt = Now } };
        var next = Card(device with { Key = new("bluetooth", LinkKind.BluetoothLE) }, Failure.None, sampled)
            with { Id = card.Id };
        vm.Display([next], Now, false);
        Assert.Contains("80%", vm.ChargeHint);
        vm.ChargeTargetIndex = 3;
        Assert.Contains("100%", vm.ChargeHint);
        Assert.DoesNotContain("本轮首次", vm.ChargeHint);
        var complete = sampled with { Value = sampled.Value with { Charge = ChargeState.Full } };
        var full = next.Active with { ChargeStartedAtTarget = true, Last = [complete], Current = [complete] };
        vm.Display([next with { Active = full, Channels = [full], Options = new(ChargeTarget: 100) }], Now, false);
        Assert.Contains("本轮首次", vm.ChargeHint);
        vm.ChargeTargetIndex = 0;
        Assert.Empty(vm.ChargeHint);
    }

    [Theory]
    [InlineData(70)]
    [InlineData(15)]
    public void MinimumKeepsItsOwnTimeEvenOnTies(int right)
    {
        var headset = new Endpoint(new("audio", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        var card = Card(headset, Failure.None, Ear(BatteryPosition.Left, 15, 8), Ear(BatteryPosition.Right, right, 0),
            Ear(BatteryPosition.Case, 86, 2));
        var row = new DeviceRow(card, Now);
        Assert.Equal("左耳", row.MinimumPart);
        Assert.Contains("8 分钟前", row.Detail);
        Assert.Contains("15%  ·  8 分钟前", row.ChannelDetails);
        Assert.Equal(Now.AddMinutes(-8).ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture), row.LastSuccess);
        var surviving = card.Active with { Current = [card.Active.Current[1]] };
        row.Update(card with { Active = surviving, Channels = [surviving] }, Now);
        Assert.Equal("右耳", row.MinimumPart);
        Assert.Contains("刚刚", row.ChannelDetails);
    }

    [Fact]
    public void ConnectedWithoutValueAndExpiredNeverMasqueradeAsDisconnectedOrOverrideAPin()
    {
        var cable = new Endpoint(new("cable", LinkKind.Cable), "键盘", DeviceKind.Keyboard, LinkState.Online);
        var card = Card(cable, Failure.Unsupported);
        Assert.Contains("已连接 · 电量不可用", TrayTooltip.Resolve([card], false));
        var stale = card.Active with { Error = Failure.None, Last = [Ear(BatteryPosition.Main, 15, 40)] };
        var expired = card with { Active = stale, Channels = [stale] };
        Assert.Contains("读数已过期", TrayTooltip.Resolve([expired], false));
        Assert.DoesNotContain("%", TrayTooltip.Resolve([expired], false));
        Assert.Empty(TaskbarDevices.Select([expired, card], false));
        var offline = Card(cable with { Name = "其他", Connection = LinkState.Offline }, Failure.Disconnected);
        Assert.Contains("等待设备连接", TrayTooltip.Resolve([offline, expired with { Options = new(Hidden: true) }], false));
        Assert.Contains("其他  未连接", TrayTooltip.Resolve([card, offline with { Pinned = true }], false));
    }

    [Theory]
    [InlineData(true, "仅档位", "高")]
    [InlineData(false, "仅电压", "V")]
    public void TaskbarShowsRawReadingsWithoutInventingPercentageOrCharge(bool tier, string reason, string value)
    {
        var pad = new Endpoint(new("pad", LinkKind.GamepadWireless), "手柄", DeviceKind.Gamepad, LinkState.Online);
        var card = Card(pad, Failure.None, new RecordedCell(new(Cell.Main, null, tier ? BatteryTier.High : null,
            Origin.Gatt, Now, Now, Volts: tier ? null : 3.7m), Now));
        var row = new DeviceRow(card, Now);
        Assert.True(row.CanSelectTaskbar);
        Assert.Equal(reason, row.TaskbarValue);
        Assert.Contains("百分比", row.TaskbarHint);
        Assert.Contains(value, TrayTooltip.Resolve([card], false));
        var tile = Assert.Single(TaskbarDevices.Select([card], false));
        Assert.Null(tile.Percent);
        Assert.Null(tile.HistoryChannel);
        Assert.False(tile.Full || tile.Charging || tile.Low);
        Assert.Equal(tier ? BatteryTier.High : null, tile.Tier);
        Assert.Equal(tier ? null : 3.7m, tile.Volts);
        Assert.Contains(value, DeviceRow.FormatValue(tile));
        Assert.DoesNotContain("%", DeviceRow.FormatValue(tile));
    }

    [Fact]
    public void LowTiersLookTheSameAcrossViewsWithoutBorrowingAnAlertThreshold()
    {
        var pad = new Endpoint(new("pad", LinkKind.Receiver), "手柄", DeviceKind.Gamepad, LinkState.Online);
        foreach (var tier in new[] { BatteryTier.Low, BatteryTier.Empty })
        {
            bool empty = tier == BatteryTier.Empty;
            var sample = new Cell(Cell.Main, null, tier, Origin.VendorHid, Now, Now, ChargeState.NotCharging)
                { Steps = new(empty ? 0 : 1, 5) };
            var card = Card(pad, Failure.None, new RecordedCell(sample, Now));
            var row = new DeviceRow(card, Now);
            var tile = Assert.Single(TaskbarDevices.Select([card], false));
            var glance = new PeriDock.Desktop.GlanceRow(tile);
            Assert.False(card.IsLow || card.IsCritical);
            Assert.True(row.IsLow && tile.Warning && glance.IsLow);
            Assert.Equal(empty, row.IsCritical);
            Assert.Equal(empty, tile.CriticalWarning);
            Assert.Equal(empty, glance.IsCritical);
            Assert.Contains(row.Status, glance.Detail);
            Assert.DoesNotContain("%", row.Value);
            Assert.Contains(empty ? "耗尽" : "偏低", TrayTooltip.Resolve([card], false));
        }
    }

    [Fact]
    public void ChargingWithoutAPercentClearsAllGaugesAndDoesNotShowAsVoltage()
    {
        var pad = new Endpoint(new("pad", LinkKind.Receiver), "模拟手柄", DeviceKind.Gamepad, LinkState.Online);
        var cell = new Cell(Cell.Main, null, null, Origin.VendorHid, Now, Now, ChargeState.Charging)
            { ChargeOnly = true };
        var card = Card(pad, Failure.None, new RecordedCell(cell, Now));
        var row = new DeviceRow(card, Now);
        Assert.Equal("充电中", row.Value);
        Assert.False(row.ShowProgress || row.IsLow || row.IsCritical);
        Assert.Equal("未报电量", row.Status);
        Assert.Contains("只显示充电标记", row.TaskbarHint);
        Assert.Contains("充电中", TrayTooltip.Resolve([card], false));
        Assert.DoesNotContain("电压", TrayTooltip.Resolve([card], false));
        var tile = Assert.Single(TaskbarDevices.Select([card], false));
        Assert.True(tile.ChargeOnly && tile.Charging);
        Assert.Null(tile.HistoryChannel);
        Assert.False(tile.Warning);
        Assert.Null(tile.Percent);
        Assert.Null(tile.Tier);
        var glance = new PeriDock.Desktop.GlanceRow(tile);
        Assert.True(glance.HasReading && glance.Charging);
        Assert.False(glance.HasBar);
        Assert.Equal("充电中", glance.Value);
        Assert.DoesNotContain("电压", glance.Detail);
    }

    [Theory]
    [InlineData(true, false, "可监听电量")]
    [InlineData(false, false, "可试读电量")]
    [InlineData(false, true, "仅识别接收器")]
    public void ReceiverActionsAreDistinctBeforeAnyReading(bool listen, bool identifyOnly, string label)
    {
        var device = new Endpoint(new("rx", LinkKind.Receiver), "接收器", DeviceKind.Keyboard, LinkState.Unknown,
            PreviewProtocol: !identifyOnly) { ListenOnly = listen, UsbMatch = identifyOnly ? UsbMatch.IdentificationOnly : UsbMatch.Preview };
        var card = Card(device, identifyOnly ? Failure.Unsupported : Failure.PreviewDisabled);
        var row = new DeviceRow(card, Now);
        Assert.Equal(label, row.Status);
        Assert.Contains(label, row.ChannelDetails);
        Assert.Contains(label, new ConnectionChoice(card, false).Caption);
        Assert.Equal(!identifyOnly, row.SinglePreview);
        Assert.False(row.CanRetry);
        Assert.False(row.Online);
        Assert.Empty(TaskbarDevices.Select([card], false));
    }
}
