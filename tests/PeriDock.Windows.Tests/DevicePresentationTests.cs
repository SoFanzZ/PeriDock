using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class DevicePresentationTests
{
    private const string Address = "https://example.org/hub?device=keyboard&mode=web#/settings";
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Theory]
    [InlineData("Low", "96", "95")]
    [InlineData("Low", "", "95")]
    [InlineData("Critical", "20", "低于")]
    [InlineData("Order", "-1", "9999")]
    [InlineData("Alias", "a\nb", "别名")]
    [InlineData("DriverUrl", "file:///C:/", "https://")]
    public void InvalidDraftExplainsTheProblemAndKeepsSettings(string field, string value, string hint)
    {
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        Assert.True(vm.CanLeaveDetails());
        typeof(PanelViewModel).GetProperty(field)!.SetValue(vm, value);
        Assert.True(vm.HasDraft);
        Assert.False(vm.CanLeaveDetails());
        Assert.Contains("放弃未保存项", vm.Notice);
        Assert.False(vm.TryEdit(out var result));
        Assert.Equal(card.Options, result);
        Assert.Equal(field, vm.RejectedField);
        Assert.Contains(hint, vm.Notice);
        var errors = (System.ComponentModel.INotifyDataErrorInfo)vm;
        Assert.True(errors.HasErrors);
        Assert.Equal(vm.Notice, Assert.Single(errors.GetErrors(field)));
        Assert.Empty(errors.GetErrors(nameof(vm.Muted)));
        vm.DismissNotice.Execute(null);
        Assert.False(errors.HasErrors);
        Assert.Empty(errors.GetErrors(field));
    }

    [Fact]
    public void ChangedLowLimitClearsObsoleteCriticalRangeWithoutDiscardingValues()
    {
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.Critical = "23";
        Assert.False(vm.TryEdit(out _));
        vm.Order = "3";
        Assert.True(vm.HasErrors);
        vm.Low = "25";
        Assert.False(vm.HasErrors);
        Assert.False(vm.HasNotice);
        Assert.True(vm.TryEdit(out var edited));
        Assert.Equal(23, edited.Critical);
        Assert.Equal(3, edited.Order);
        vm.Low = "99";
        Assert.False(vm.TryEdit(out _));
        vm.Navigate();
        Assert.False(vm.HasErrors);
        Assert.Null(vm.RejectedField);
    }

    [Fact]
    public void SavingPendingEditsPreservesTheLatestTaskbarAndPauseSwitches()
    {
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.Muted = true;
        vm.ChargeTargetIndex = 1;
        Assert.True(vm.HasDraft);
        var latest = card.Options with { Paused = true, ShowOnTaskbar = true, TaskbarColor = 0xAACCBB };
        Assert.True(vm.TryEdit(latest, out var saved));
        Assert.Equal(latest with { Muted = true, ChargeTarget = 80 }, saved);
        vm.Muted = false;
        vm.ChargeTargetIndex = 0;
        Assert.True(vm.CanLeaveDetails());
    }

    [Fact]
    public void DiscardPreservesAppliedSwitchesWhileResettingUncommittedThresholds()
    {
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.Low = "45";
        vm.Muted = true;
        var applied = card with { Options = card.Options with
            { ShowOnTaskbar = true, TaskbarColor = 0x654321, SnoozeUntil = Now.AddHours(1) } };
        vm.Display([applied], Now, false);
        Assert.True(vm.HasDraft);
        Assert.Equal("45", vm.Low);
        Assert.False(vm.CanLeaveDetails());
        Assert.Contains("已生效的操作会保留", vm.Notice);
        vm.Navigate();
        vm.Open(card.Id);
        Assert.False(vm.HasDraft);
        Assert.False(vm.Muted);
        Assert.Equal("20", vm.Low);
        Assert.True(vm.Selected!.ShowOnTaskbar);
        Assert.True(vm.Selected.Snoozed);
        Assert.Equal(0x654321, vm.Selected.TaskbarColor);
    }

    [Fact]
    public void UsbReceiversDoNotOfferAnUnrelatedBluetoothShortcut()
    {
        Assert.False(new DeviceRow(Card(), Now).ShowOtherTool);
        Assert.True(new DeviceRow(Card(LinkKind.Bluetooth), Now).ShowOtherTool);
    }

    [Fact]
    public void TextRemainsLegibleAcrossTheSixThemes()
    {
        static double Linear(byte channel)
        {
            var c = channel / 255d;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        foreach (var palette in ThemePalette.All)
        {
            var resources = palette.CreateResources();
            double Luminance(string key)
            {
                var c = ((System.Windows.Media.SolidColorBrush)resources[key]).Color;
                return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
            }

            void Check(string foreground, string background)
            {
                double a = Luminance(foreground), b = Luminance(background);
                var ratio = (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
                Assert.True(ratio >= 4.5, $"{palette.Name} {foreground}/{background} {ratio:F2}");
            }

            foreach (var text in new[] { "Ink", "Secondary", "Accent", "Warning", "Critical", "NeutralInk" })
            {
                Check(text, "Surface");
                Check(text, "CanvasBrush");
            }
            Check("OnAccent", "Accent");
            Check("Accent", "AccentSoft");
            Check("Critical", "CriticalSoft");
            Check("Warning", "WarningSoft");
            Check("NeutralInk", "NeutralSoft");
        }
    }

    private static DeviceCard Card(LinkKind link = LinkKind.Receiver, Vendor vendor = Vendor.Other)
    {
        var device = new Endpoint(new("A", link), "示例", DeviceKind.Headset, LinkState.Online, vendor);
        var cells = new RecordedCell[] {
            new(new("left", 8, null, Origin.Gatt, Now, Now, ChargeState.Charging), Now),
            new(new("right", 72, null, Origin.Gatt, Now, Now), Now)
        };
        var view = new ChannelView(device, LinkState.Online, Failure.None, cells, cells, false);
        return new(device.Id, device.Name, new(), view, [view], true);
    }

    [Fact]
    public void ReleasedBusReplacesDriverButtonWithRestoreAction()
    {
        var model = new PanelViewModel();
        var original = Card();
        var view = original.Active with { BusReleased = true, Paused = true };
        model.Display([original with { Active = view, Channels = [view] }], Now, false);
        var row = Assert.Single(model.Rows);
        Assert.Equal("恢复", row.CardAction);
        string? requested = null;
        model.DriverRequested += intent => requested = intent.Action.ToString();
        model.OpenDriver.Execute(row.Id);
        Assert.Equal(nameof(DriverAction.Restore), requested);
        model.Display([original], Now, false);
        Assert.Equal("驱动", row.CardAction);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(80, 1)]
    [InlineData(90, 2)]
    [InlineData(100, 3)]
    public void ChargeChoicesRoundTrip(int target, int index)
    {
        var model = new PanelViewModel();
        var original = Card() with { Options = new(ChargeTarget: target) };
        model.Display([original], Now, false);
        model.Open(original.Id);
        Assert.Equal(index, model.ChargeTargetIndex);
        Assert.True(model.TryEdit(out var saved));
        Assert.Equal(target, saved.ChargeTarget);
    }

    [Fact]
    public void QuickRenameSurvivesReorderingAndWritesOnlyTheCurrentGroupAlias()
    {
        var vm = new PanelViewModel();
        var card = Card() with { Id = "group" };
        var other = Card(LinkKind.Bluetooth);
        vm.Display([card, other], Now, false);
        vm.BeginRename.Execute(card.Id);
        var draft = Assert.IsType<DeviceRename>(vm.Rows[0].Rename);
        Assert.Equal(card.Title, draft.Text);
        draft.Text = "  我的耳机  ";
        var current = card with { Options = new(Order: 7, Muted: true, Low: 25, DriverUrl: "https://example.org/") };
        vm.Display([other, current], Now.AddSeconds(30), false);
        Assert.Same(draft, vm.Rows[0].Rename);
        var settings = new Preferences();
        settings.Groups[card.Device.Id] = card.Id;
        vm.Requested += (action, id) =>
        {
            Assert.Equal("rename", action);
            Assert.NotNull(id);
            Assert.Equal(card.Id, id);
            Assert.True(vm.CommitRename(id, current, settings.Devices.TryAdd));
        };
        draft.Save.Execute(null);
        Assert.Equal(card.Id, vm.Rows[1].Id);
        Assert.Null(vm.Rows[1].Rename);
        Assert.Equal(current.Options with { Alias = "我的耳机" }, settings.For(card.Id));
        var saved = Assert.Single(DeviceLayout.Cards(card.Channels, settings));
        Assert.Equal("我的耳机", saved.Title);
        Assert.Equal(card.Device.Name, saved.Device.Name);
        vm.Display([saved], Now, false);
        vm.Open(card.Id);
        Assert.Equal(saved.Title, vm.Alias);
        vm.Navigate();
        vm.BeginRename.Execute(saved.Id);
        vm.Rows[0].Rename!.Text = "   ";
        Assert.True(vm.CommitRename(saved.Id, saved, (key, value) => { settings.Devices[key] = value; return true; }));
        Assert.Equal(current.Options, settings.For(card.Id));
        Assert.Equal(card.Title, Assert.Single(DeviceLayout.Cards(card.Channels, settings)).Title);
    }

    [Fact]
    public void RenameCannotWriteUntouchedInvalidCancelledOrRemovedDevices()
    {
        static bool NeverSave(string id, DeviceSettings options) => throw new InvalidOperationException("Unexpected write");
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        var row = vm.Rows[0];
        vm.BeginRename.Execute(card.Id);
        Assert.False(vm.CommitRename(card.Id, card, NeverSave));
        Assert.Null(row.Rename);
        vm.BeginRename.Execute(card.Id);
        var draft = Assert.IsType<DeviceRename>(row.Rename);
        foreach (var invalid in new[] { "名称\t中", new string('长', 61) })
        {
            draft.Text = invalid;
            Assert.False(vm.CommitRename(card.Id, card, NeverSave));
            Assert.Same(draft, row.Rename);
        }
        draft.Text = "新名称";
        Assert.False(vm.CommitRename(card.Id, card with { Options = new(Alias: "其他更新") }, NeverSave));
        Assert.Same(draft, row.Rename);
        Assert.False(vm.CommitRename(card.Id, card, (_, _) => false));
        Assert.Same(draft, row.Rename);
        Assert.Contains("已变化", vm.Notice);
        draft.Cancel.Execute(null);
        Assert.Null(row.Rename);
        Assert.False(vm.HasNotice);
        vm.BeginRename.Execute(card.Id);
        draft.Cancel.Execute(null);
        row.Rename!.Text = "未提交";
        Assert.False(vm.CommitRename(card.Id, null, NeverSave));
        Assert.Null(row.Rename);
        vm.BeginRename.Execute(card.Id);
        vm.Display([], Now, false);
        Assert.Null(row.Rename);
        Assert.False(vm.CommitRename(card.Id, card, NeverSave));
    }

    [Theory]
    [InlineData(LinkKind.Bluetooth, "蓝牙")]
    [InlineData(LinkKind.BluetoothLE, "蓝牙")]
    [InlineData(LinkKind.Receiver, "2.4G")]
    [InlineData(LinkKind.Cable, "有线")]
    [InlineData(LinkKind.NearLink, "星闪")]
    [InlineData(LinkKind.Usb, "USB")]
    public void CardsUseShortLinkNamesAndShowAgeOnlyForLiveSamples(LinkKind link, string name)
    {
        var card = Card(link);
        var row = new DeviceRow(card, Now.AddMinutes(3));
        Assert.Equal(name, row.Link);
        Assert.Equal($"{name} · 3 分钟前", row.Detail);
        Assert.Contains(name, row.AccessibleName);
        Assert.StartsWith(name + "  ·  ", row.ChannelDetails);
        var stale = card.Active with { Current = [] };
        row.Update(card with { Active = stale, Channels = [stale] }, Now.AddHours(1));
        Assert.Equal(name, row.Detail);
        Assert.Empty(row.Source);
    }

    [Fact]
    public void DisconnectHidesAllReadingsAndHistoryButReconnectRestoresThem()
    {
        var vm = new PanelViewModel();
        var card = Card();
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        var row = vm.Selected!;
        vm.SetHistory(new BatteryHistory(null, Now), true, 7);
        Assert.Equal("8%", row.Value);
        Assert.True(vm.ShowHistory && row.HasReading && row.ManyParts && vm.HasLowest);
        // Deliberately keep both parts in Current to exercise the view's defensive check.
        var lost = card.Active with { State = LinkState.Offline, Error = Failure.Disconnected };
        var offline = card with { Active = lost, Channels = [lost] };
        vm.Display([offline], Now.AddSeconds(1), false);
        Assert.Same(row, vm.Selected);
        Assert.Null(offline.Percent);
        Assert.Empty(row.Value + row.Charge + row.Power + row.LastSuccess + row.Source + row.CellDetails);
        Assert.Equal(row.Link, row.Detail);
        Assert.Equal("未连接", row.Status);
        Assert.False(row.ShowCharge || row.ShowProgress || row.HasReading || row.ManyParts || row.IsLow);
        Assert.False(vm.ShowHistory || vm.HasLowest);
        Assert.DoesNotContain("%", row.ChannelDetails + row.AccessibleName + row.Explanation);
        Assert.DoesNotContain("充电", row.AccessibleName);
        Assert.DoesNotContain("刚刚", row.ChannelDetails);
        vm.Display([card], Now.AddSeconds(2), false);
        Assert.Same(row, vm.Selected);
        Assert.Equal("8%", row.Value);
        Assert.True(vm.ShowHistory && row.HasReading && row.ManyParts && vm.HasLowest);
    }

    [Fact]
    public void DeviceShortcutUsesItsOwnIdPreservesDraftAndSupportsClearing()
    {
        var vm = new PanelViewModel();
        var a = Card();
        var b = Card(LinkKind.BluetoothLE, Vendor.NuPhy);
        vm.Display([a, b], Now, false);
        (string, string?) last = default;
        vm.DriverRequested += intent => last = (intent.Action.ToString(), intent.Shown.Id);
        vm.OpenDriver.Execute(a.Id);
        Assert.Same(vm.Rows[0], vm.Selected);
        Assert.True(vm.FocusDriver);
        Assert.False(vm.CanOpenDriver);
        vm.DriverUrl = "file:///C:/browser.exe";
        Assert.False(vm.TryEdit(out _));
        Assert.Contains("https://", vm.Notice);
        vm.DriverUrl = " " + Address + " ";
        vm.Display([b, a], Now.AddSeconds(20), false);
        Assert.True(vm.TryEdit(out var saved));
        Assert.Equal(Address, saved.DriverUrl);
        vm.Navigate();
        vm.Display([b, a with { Options = saved }], Now, false);
        Assert.Equal(WindowsIntegration.OfficialUrl(Vendor.NuPhy), vm.Rows[0].DriverUrl);
        Assert.Equal(Address, vm.Rows[1].DriverUrl);
        vm.OpenDriver.Execute(b.Id);
        Assert.Equal((nameof(DriverAction.Open), b.Id), last);
        vm.OpenDriver.Execute(a.Id);
        Assert.Equal((nameof(DriverAction.Open), a.Id), last);
        Assert.True(vm.Home);
        vm.Open(a.Id);
        Assert.Equal(Address, vm.DriverUrl);
        vm.DriverUrl = "";
        Assert.True(vm.TryEdit(out var cleared));
        Assert.Null(cleared.DriverUrl);
        vm.Navigate();
        vm.Display([b], Now, false);
        last = default;
        vm.OpenDriver.Execute(a.Id);
        Assert.Null(last.Item1);
        Assert.Null(WindowsIntegration.DefaultDriverUrl(Vendor.Huawei));
        Assert.Null(WindowsIntegration.DefaultDriverUrl(Vendor.Other));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData("ms-settings:bluetooth")]
    [InlineData("https://user:password@example.org/")]
    [InlineData("https://@example.org/")]
    [InlineData("https://example.org/%")]
    [InlineData("https://example.org/%2g")]
    [InlineData("https://example.org/\r\nanything")]
    [InlineData("https://example.org/path with spaces")]
    [InlineData(@"https:\\example.org\hub")]
    [InlineData(@"\\server\share")]
    [InlineData("example.com")]
    [InlineData("https://")]
    public void InvalidAddressesNeverReachWindows(string address)
    {
        Assert.False(new DeviceSettings(DriverUrl: address).IsValid);
        Assert.Throws<ArgumentException>(() => WindowsIntegration.DriverStartInfo(address));
    }

    [Theory]
    [InlineData(Address)]
    [InlineData("http://127.0.0.1:8123/driver")]
    [InlineData("https://example.org/键盘?url=a%20b")]
    [InlineData("https://例子.中国/键盘?x=测试")]
    public void WindowsGetsOneWebUriWithoutShellArguments(string address)
    {
        var info = WindowsIntegration.DriverStartInfo(address);
        Assert.True(info.UseShellExecute);
        Assert.Equal(new Uri(address).AbsoluteUri, info.FileName);
        Assert.Empty(info.Arguments);
        Assert.Empty(info.ArgumentList);
        Assert.False(DriverAddress.TryParse(Address + new string('x', DriverAddress.MaxLength), out _));
    }

    private sealed class TestLease(Action restore, Func<bool>? check = null) : IDriverLease
    {
        public bool StillHeld => check?.Invoke() ?? true;
        public void Restore() => restore();
    }

    private static Func<DeviceCard, ChannelView, Task<IDriverLease?>> Release(List<string> actions, Func<bool>? check = null) =>
        (_, target) =>
        {
            var bus = target.Device.BusId;
            actions.Add("release:" + bus);
            return Task.FromResult<IDriverLease?>(new TestLease(() => actions.Add("restore:" + bus), check));
        };

    [Fact]
    public async Task WebDriverHandsOffOnlyItsBusAndRollsBackOnlyItsOwnFailure()
    {
        var actions = new List<string>();
        var card = Card();
        bool fail = false;
        var launcher = new DriverLauncher(Release(actions), url =>
            {
                actions.Add(url);
                if (fail) throw new System.ComponentModel.Win32Exception();
            });
        Assert.Contains("https://", await launcher.OpenAsync(card, "cmd.exe", () => true));
        Assert.Empty(actions);
        Assert.Contains("已让出", await launcher.OpenAsync(card, Address, () => true));
        Assert.Equal(["release:A", Address], actions);
        actions.Clear();
        Assert.Empty(await launcher.OpenAsync(Card(LinkKind.Bluetooth), Address, () => true));
        Assert.Equal(Address, Assert.Single(actions));
        actions.Clear();
        fail = true;
        Assert.Contains("默认浏览器", await launcher.OpenAsync(card, Address, () => true));
        Assert.Equal(["release:A", Address, "restore:A"], actions);
        actions.Clear();
        var previous = card with { Active = card.Active with { BusReleased = true } };
        await launcher.OpenAsync(previous, Address, () => true);
        Assert.Equal(Address, Assert.Single(actions));
    }

    [Fact]
    public async Task WebDriverFindsTheLiveListenerEvenWhenBluetoothIsSupplyingBattery()
    {
        var actions = new List<string>();
        var bt = Card(LinkKind.BluetoothLE, Vendor.NuPhy);
        var radio = new ChannelView(KeyboardModes.Radio with { PreviewProtocol = true, ListenOnly = true },
            LinkState.Unknown, Failure.Pending, [], [], false, true);
        var card = bt with { Channels = [bt.Active, radio] };
        bool held = true;
        var launcher = new DriverLauncher(Release(actions, () => held), actions.Add);
        Assert.Contains("已让出", await launcher.OpenAsync(card, Address, () => true));
        Assert.Equal(["release:radio", Address], actions);
        actions.Clear();
        held = false;
        Assert.Contains("连接已变化", await launcher.OpenAsync(card, Address, () => true));
        Assert.Equal(["release:radio", "restore:radio"], actions);
        foreach (var skip in new[] { radio with { Discovered = false }, radio with { PreviewEnabled = false },
            radio with { BusReleased = true }, radio with { Paused = true },
            radio with { Device = radio.Device with { Vendor = Vendor.Atk } },
            radio with { Device = radio.Device with { DiscoveryError = Failure.Timeout } } })
        {
            actions.Clear();
            var without = card with { Channels = [bt.Active, skip] };
            Assert.Empty(await launcher.OpenAsync(without, Address, () => true));
            Assert.Equal(Address, Assert.Single(actions));
        }
    }

    [Fact]
    public async Task AmbiguousHandoffRequiresOneCurrentBusAndOnlyRestoresThatBusOnFailure()
    {
        var actions = new List<string>();
        var bt = Card(LinkKind.BluetoothLE, Vendor.NuPhy);
        var radio = new ChannelView(KeyboardModes.Radio, LinkState.Unknown, Failure.Pending, [], [], false, true);
        var second = radio with { Device = radio.Device with { Key = new("radio", LinkKind.Receiver, 2) } };
        var wired = radio with { Device = KeyboardModes.Cable with { UsbMatch = UsbMatch.VerifiedPath }, PreviewEnabled = false };
        var card = bt with { Channels = [bt.Active, radio, second, wired] };
        var launcher = new DriverLauncher(Release(actions), _ => throw new System.IO.IOException());
        Assert.Equal(2, DriverHandoff.Targets(card).Length);
        Assert.Contains("选择", await launcher.OpenAsync(card, Address, () => true));
        Assert.Contains("连接已变化", await launcher.OpenAsync(card, Address, () => true, bt.Device.Id));
        Assert.Empty(actions);
        Assert.Contains("默认浏览器", await launcher.OpenAsync(card, Address, () => true, radio.Device.Id));
        Assert.Equal(["release:radio", "restore:radio"], actions);
        actions.Clear();
        var changed = card with { Channels = [bt.Active, wired] };
        Assert.Contains("连接已变化", await launcher.OpenAsync(changed, Address, () => true, radio.Device.Id));
        Assert.Empty(actions);
    }

    [Fact]
    public void ReleaseCanDropASlotDisplayLabelButCannotChangeTheAddressOrUsbHardware()
    {
        var shown = Card();
        var device = shown.Device with { ReceiverSlots = 2, FixedReceiverRoles = true,
            Label = "模拟键盘 K", Kind = DeviceKind.Keyboard, ContainerHint = "same" };
        var held = shown.Active with { BusReleased = true, Paused = true,
            Device = device with { Label = "共享接收器 · 键盘" } };
        Assert.True(DriverHandoff.StillHeld(held, device));
        Assert.False(DriverHandoff.StillHeld(held with { Discovered = false }, device));
        Assert.False(DriverHandoff.StillHeld(held, device with { Key = new("other", LinkKind.Receiver) }));
        Assert.False(DriverHandoff.StillHeld(held, device with { ContainerHint = "other" }));
        Assert.False(DriverHandoff.StillHeld(held, device with { BatteryProtocol = "other" }));
        Assert.False(DriverHandoff.StillHeld(held with { BusReleased = false }, device));
        Assert.False(DriverHandoff.StillHeld(held with { Device = shown.Device }, shown.Device with { Label = "other" }));
    }

    [Fact]
    public void AQueuedDriverActionFollowsBatteryReordersButRejectsReplacementsAndEditedUrls()
    {
        var card = Card(LinkKind.BluetoothLE);
        var rx = new ChannelView(KeyboardModes.Radio, LinkState.Unknown, Failure.Pending, [], [], false, true);
        var shown = card with { Channels = [card.Active, rx] };
        var vm = new PanelViewModel();
        vm.Display([shown], Now, false);
        Assert.True(vm.DriverCommandCurrent(shown with { Channels = [rx, card.Active] }));
        Assert.False(vm.DriverCommandCurrent(shown with { Options = new(DriverUrl: Address) }));
        Assert.False(vm.DriverCommandCurrent(shown with { Channels = [card.Active, rx with { BusReleased = true }] }));
        Assert.False(vm.DriverCommandCurrent(shown with { Channels = [card.Active, rx with
            { Device = rx.Device with { ContainerHint = "other" } }] }));
        Assert.False(vm.DriverCommandCurrent(shown with { Id = "changed" }));
    }

    [Fact]
    public async Task PendingHandoffRejectsDoubleClicksAndDoesNotOpenOnTimeout()
    {
        var wait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int restored = 0;
        var launcher = new DriverLauncher(async (_, _) => await wait.Task ? new TestLease(() => restored++) : null, _ => Assert.Fail("Unexpected browser"));
        var first = launcher.OpenAsync(Card(), Address, () => true);
        Assert.Contains("正在打开", await launcher.OpenAsync(Card(), Address, () => true));
        wait.SetResult(false);
        Assert.Contains("尚未释放", await first);
        // No lease was acquired. Rolling back an unowned bus could steal a newer release.
        Assert.Equal(0, restored);
    }
}
