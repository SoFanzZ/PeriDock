using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static readonly string[] Hosts =
        ["hub.atk.pro", "www.lamzu.net", "drive.nuphy.io", "consumer.huawei.com", "mouse.lunafury.games"];
    private static readonly string[] ModeLabels = ["蓝牙", "有线", "2.4G", "当前使用", "未连接", "电量暂未适配"];

    [Theory]
    [InlineData(96, 430, 570)]
    [InlineData(144, 645, 855)]
    [InlineData(192, 860, 980)]
    [InlineData(0, 430, 570)]
    public void PanelPlacementUsesTargetPixelsEvenLeftOfPrimary(uint dpi, int width, int height)
    {
        var work = new PixelRect(-1920, -50, 1920, 980);
        var box = PanelPlacement.Fit(work, dpi, 430, 570);
        Assert.Equal(width, box.Width);
        Assert.Equal(height, box.Height);
        Assert.InRange(box.X, work.X, work.X + work.Width - box.Width);
        Assert.InRange(box.Y, work.Y, work.Y + work.Height - box.Height);
    }

    [Fact]
    public void HelpLinksUseTheInstalledCopyAndDoNotSendAnyDeviceData()
    {
        const string root = @"C:\我的程序\PeriDock";
        const string runtime = root + @"\runtime\";
        Assert.Equal(root + @"\docs\guide.html", ProductLinks.GuidePath(runtime));
        Assert.Equal(root + @"\docs\compatibility.html", ProductLinks.CompatibilityPath(runtime));
        Assert.True(App.IsInstallerDirectory(runtime, root));
        Assert.True(App.IsInstallerDirectory(root, root));
        Assert.False(App.IsInstallerDirectory(runtime, root + "2"));
        Assert.False(App.IsInstallerDirectory(root + @"\tools", root));
        Assert.Equal(@"C:\我的程序\PeriDock\guide.html", ProductLinks.GuidePath(@"C:\我的程序\PeriDock"));
        Assert.Equal(@"C:\我的程序\PeriDock\compatibility.html", ProductLinks.CompatibilityPath(@"C:\我的程序\PeriDock"));
        Assert.Equal("https://github.com/SoFanzZ/PeriDock/releases", ProductLinks.Releases);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PeriDock"),
            ProductLinks.DataFolder);
    }

    [Fact]
    public void OfficialEntrypointsAreAllowListedAndStartupIsQuoted()
    {
        foreach (var vendor in Enum.GetValues<Vendor>())
        {
            var uri = new Uri(WindowsIntegration.OfficialUrl(vendor));
            if (vendor == Vendor.Other) Assert.Equal("ms-settings", uri.Scheme);
            else
            {
                Assert.Equal("https", uri.Scheme);
                Assert.Contains(uri.Host, Hosts);
            }
        }
        Assert.Equal("\"C:\\A B\\PeriDock.exe\" --background", WindowsIntegration.StartupCommand(@"C:\A B\PeriDock.exe"));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    // All data in this fixture is synthetic and appears only in unit tests and locally requested test renders.
    private static IReadOnlyList<DeviceCard> Fixture()
    {
        ChannelView Row(string label, DeviceKind kind, LinkKind link, LinkState state, int? level, Failure error)
        {
            var ep = new Endpoint(new(label, link), label, kind, state);
            var t = new Telemetry();
            if (level is int n)
            {
                if (state == LinkState.Offline) t.RememberCache(n, Now);
                else t.Apply(Observation.Report(new Cell(Cell.Main, n, null,
                    link == LinkKind.Receiver ? Origin.VendorHid : Origin.Windows, Now, null, ChargeState.NotCharging)), Now);
            }
            if (error != Failure.None) t.Invalidate(state, error);
            return t.View(ep, false, Now);
        }
        return DeviceLayout.Cards([
            Row("测试鼠标 · 8K", DeviceKind.Mouse, LinkKind.Receiver, LinkState.Online, 16, Failure.None),
            Row("测试耳机", DeviceKind.Headset, LinkKind.Bluetooth, LinkState.Online, 70, Failure.None),
            Row("测试键盘", DeviceKind.Keyboard, LinkKind.BluetoothLE, LinkState.Offline, 82, Failure.Disconnected),
            Row("测试接收器", DeviceKind.Receiver, LinkKind.Receiver, LinkState.NoResponse, null, Failure.Busy)
        ], new());
    }

    [Fact]
    public void RowDistinguishesAnUndiscoveredChannelFromAPausedOrHandedOffChannel()
    {
        var original = Fixture()[0];
        var view = original.Active with { Paused = true, Current = [] };
        var card = original with
        {
            UndiscoveredChannels = 1, Active = view, Channels = [view], Options = new(Paused: true)
        };
        var row = new DeviceRow(card, Now);
        Assert.True(row.Combined);
        Assert.Contains("1 条已关联的连接暂未发现", row.ChannelDetails);
        Assert.Contains("已暂停", row.ChannelDetails);
        Assert.DoesNotContain("已让出接口", row.ChannelDetails);
        Assert.Empty(row.ReleasedInterfaces);
        Assert.Equal("恢复监控", row.PauseText);

        var released = view with { BusReleased = true };
        var peer = released with { Device = view.Device with { Key = view.Device.Key with { Slot = 2 } } };
        var cable = released with { Device = view.Device with { Key = new("wire", LinkKind.Cable) } };
        var merged = original with { Active = released, Channels = [released, peer, cable] };
        var vm = new PanelViewModel();
        vm.Display([merged], Now, false);
        vm.Open(merged.Id);
        Assert.Equal("暂停监控", vm.Selected!.PauseText);
        Assert.Equal("已让出接口", vm.Selected!.Status);
        var items = vm.Selected!.ReleasedInterfaces.ToList();
        Assert.Equal(2, items.Count);
        Assert.Equal(cable.Device.Id, items[1].ChannelId);
        Assert.StartsWith("恢复 有线 · ", items[1].Caption);
        var actions = new List<DriverIntent>();
        vm.DriverRequested += actions.Add;
        vm.RestoreInterface.Execute(items[1]);
        vm.Display([original], Now, false);
        vm.RestoreInterface.Execute(items[1]);
        Assert.Equal(new DriverIntent(DriverAction.Restore, merged, cable.Device.Id), Assert.Single(actions));
    }

    [Fact]
    public void FutureReadingsAreNotPresentedAsARecentSuccess()
    {
        var row = new DeviceRow(Fixture()[0], Now.AddHours(-1));
        Assert.Equal("时间异常", row.LastSuccess);
        Assert.Contains("时间异常", row.Detail);
    }

    [Fact]
    public void AReconnectedBluetoothPeerCanBeOnlineWithoutACurrentLevel()
    {
        var card = Fixture().Single(x => x.Device.Kind == DeviceKind.Headset);
        var samples = new Telemetry();
        samples.RememberCache(60, Now);
        var at = Now.AddMinutes(1);
        var report = Observation.Report(new Cell(Cell.Main, 60, null, Origin.Windows, at, null));
        Assert.False(samples.Apply(report, at, systemPercent: 60, offlineLevel: 60));
        var view = samples.View(card.Device, false, at);
        var row = new DeviceRow(card with { Active = view, Channels = [view] }, at);
        Assert.True(row.Online);
        Assert.Equal("--", row.Value);
        Assert.False(row.ShowProgress);
        Assert.Equal("等系统更新", row.Status);
        Assert.Equal(row.Link, row.Detail);
        Assert.DoesNotContain("60%", row.AccessibleName);
        Assert.Equal("暂无记录", row.LastSuccess);
        Assert.Contains("暂不参与", row.Explanation);
    }

    [Fact]
    public void RoutinePollsRefreshCellsWithoutReplacingTheListOrLosingDraftEdits()
    {
        var vm = new PanelViewModel();
        var cards = Fixture().ToArray();
        vm.Display(cards, Now, false);
        var rows = vm.Rows;
        var row = rows[0];
        vm.Open(row.Id);
        vm.Alias = "尚未保存";
        vm.MergeId = cards[1].Id;
        int updates = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Rows)) updates++; };
        for (int i = 1; i <= 120; i++)
        {
            var view = cards[0].Active;
            var at = Now.AddSeconds(i);
            var next = new RecordedCell(new Cell(Cell.Main, i % 50, null, Origin.VendorHid, at, at), at);
            view = view with { Last = [next], Current = [next] };
            cards[0] = cards[0] with { Active = view, Channels = [view] };
            vm.Display(cards, at, false);
        }
        Assert.Equal(0, updates);
        Assert.Same(rows, vm.Rows);
        Assert.Same(row, vm.Selected);
        Assert.Equal(20, vm.Selected!.Percent);
        Assert.Equal("尚未保存", vm.Alias);
        Assert.Equal(cards[1].Id, vm.MergeId);
        vm.Display([cards[0]], Now.AddMinutes(3), false);
        Assert.Null(vm.MergeId);
        Assert.False(vm.CanMerge);
        Assert.Single(vm.Rows);
        Assert.Equal(1, updates);
    }

    [Fact]
    public void PauseStatusRemainsVisibleAfterNavigationAndPolls()
    {
        var vm = new PanelViewModel();
        string? action = null;
        vm.Requested += (name, _) => action = name;
        vm.Display(Fixture(), Now, false);
        vm.Working(false);
        Assert.True(vm.CanRefresh);
        vm.SetPaused(true);
        Assert.False(vm.CanRefresh);
        Assert.Equal("pause-all", vm.EmptyCommand);
        vm.Navigate(settings: true);
        vm.Display(Fixture(), Now.AddMinutes(1), false);
        vm.Navigate();
        Assert.True(vm.MonitoringPaused);
        Assert.Contains("已暂停", vm.Summary);
        Assert.Equal("恢复监控", vm.PauseLabel);
        vm.Do.Execute("pause-all");
        Assert.Equal("pause-all", action);
        vm.SetPaused(false);
        Assert.DoesNotContain("已暂停", vm.Summary);
        Assert.Equal("暂停全部", vm.PauseLabel);
        Assert.Equal("bluetooth", vm.EmptyCommand);
        Assert.True(vm.CanRefresh);
    }

    [Fact]
    public void VisibilityAndOrderChangesKeepEachRowBoundToItsOwnDevice()
    {
        var vm = new PanelViewModel();
        var a = Fixture()[0];
        var b = Fixture()[1];
        vm.Display([a, b], Now, false);
        var first = vm.Rows[0];
        var second = vm.Rows[1];
        vm.Display([b, a], Now, true);
        Assert.Same(first, vm.Rows[1]);
        Assert.Same(second, vm.Rows[0]);
        vm.Display([b, a with { Options = a.Options with { Hidden = true } }], Now, true);
        Assert.Same(second, Assert.Single(vm.Rows));
        vm.Navigate(manage: true);
        Assert.True(vm.Rows[1].Hidden);
        Assert.Same(first, vm.Rows[1]);
    }

    [Fact]
    public void EditingRejectsAmbiguousThresholdsAndPreservesTextDuringPolls()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        vm.Display(cards, Now, false);
        vm.Open(cards[0].Id);
        vm.Alias = "自定名称";
        vm.Critical = "23";
        vm.Display(cards, Now.AddMinutes(1), false);
        Assert.Equal("自定名称", vm.Alias);
        Assert.False(vm.TryEdit(out _));
        vm.Critical = "10";
        Assert.True(vm.TryEdit(out var result));
        Assert.Equal("自定名称", result.Alias);
        Assert.False(vm.Selected!.Hidden);
        Assert.Equal("16%", vm.Selected.Value);
        vm.Navigate();
        Assert.True(vm.Home);
        Assert.Contains(vm.Rows, row => !row.Online && row.Value.Length == 0 && row.Detail == row.Link);
    }

    [Fact]
    public async Task SeparateReadersCannotClaimDifferentSlotsOfTheSamePhysicalBus()
    {
        await using var discovery = new WindowsDiscovery();
        var a = new WindowsHid(discovery);
        var b = new WindowsHid(discovery);
        var instance = Guid.NewGuid().ToString("N");
        var first = new Endpoint(new(instance, LinkKind.Receiver, 1), "test", DeviceKind.Mouse, LinkState.Unknown);
        var other = first with { Key = new(instance, LinkKind.Receiver, 2) };
        using (a.Claim(first))
        {
            var ex = Assert.Throws<DeviceException>(() => b.Claim(other));
            Assert.Equal(Failure.Busy, ex.Reason);
            using var separate = b.Claim(first with { Key = new(instance + "b", LinkKind.Receiver) });
            await Task.Yield();
        }
        using var released = b.Claim(other);
    }

    [Fact]
    public void UnknownCapabilitiesRemainHiddenAndDeviceStringsAreBounded()
    {
        var card = Fixture()[0];
        Assert.False(new DeviceRow(card, Now).HasFeatures);
        var info = new DeviceFeatures("1.20", 1600, 1000, null, "bad\ncontrol");
        var row = new DeviceRow(card with { Active = card.Active with { Features = info } }, Now);
        Assert.Contains("1600 DPI", row.Features);
        Assert.Contains("1000 Hz", row.Features);
        Assert.Contains("固件 1.20", row.Features);
        Assert.DoesNotContain("bad", row.Features);
        Assert.Equal("充电盒", DeviceRow.PartName("case"));
    }

    [Fact]
    public void StandardPositionsGiveDetailsAndChartConsistentLabelsWithoutGuessingACase()
    {
        var headset = Fixture().Single(x => x.Device.Kind == DeviceKind.Headset);
        static RecordedCell Sample(string part, BatteryPosition position, int percent) =>
            new(new Cell(part, percent, null, Origin.Gatt, Now, Now, Position: position), Now);
        RecordedCell[] parts = [Sample("bas-001F", BatteryPosition.Right, 81),
            Sample("bas-003A", BatteryPosition.Left, 39), Sample("bas-004A", BatteryPosition.Main, 50)];
        var active = headset.Active with { Last = parts, Current = parts };
        var row = new DeviceRow(headset with { Active = active, Channels = [active] }, Now);
        Assert.Contains("左耳  39%", row.CellDetails);
        Assert.Contains("右耳  81%", row.CellDetails);
        Assert.Contains("主电池  50%", row.CellDetails);
        Assert.DoesNotContain("充电盒", row.CellDetails);
        Assert.Equal(39, row.Percent);
        var history = new BatteryHistory(null, Now);
        var chart = Trend.Create(history, row, Now);
        Assert.Equal(["左耳", "右耳", "主电池"], chart.Choices.Select(c => c.Label));
        Assert.Equal("左耳", chart.PartLabel);
        Assert.Equal("右耳", Trend.Create(history, row, Now, preferredPart: "bas-001F").PartLabel);
        Assert.Equal("电池 003A", DeviceRow.PartName("bas-003A"));
        Assert.Equal("左侧电池", DeviceRow.PartName("bas-003A", BatteryPosition.Left, DeviceKind.Keyboard));
    }

    [Fact]
    public void PreviewIsClearedOnNavigationAndHistoryScopesTimeRanges()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        vm.Display(cards, Now, false);
        vm.Open(cards[0].Id);
        Assert.False(vm.ShowHistory);
        vm.SetHistory(new BatteryHistory(null, Now), true, 7);
        Assert.True(vm.ShowHistory);
        vm.HistoryRangeIndex = 1;
        Assert.True(vm.Chart!.Week);
        vm.SetHistory(new BatteryHistory(null, Now), true, 1);
        Assert.False(vm.Chart!.Week);
        Assert.False(vm.Chart.HasSamples);
        vm.Navigate(settings: true);
        vm.SetDiagnostic("synthetic-preview");
        Assert.True(vm.PreviewVisible);
        vm.Navigate();
        Assert.False(vm.PreviewVisible);
    }

    // Exercise real WPF bindings in the test process without opening a native window or touching a profile.
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void ExecuteBoundCommand(Button button)
    {
        Assert.True(button.IsEnabled);
        Assert.NotNull(button.Command);
        Assert.True(button.Command.CanExecute(button.CommandParameter));
        button.Command.Execute(button.CommandParameter);
    }

    private static void Render(FrameworkElement root, string scenario, int width, int height, double scale)
    {
        CheckBindings(root, scenario);
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        using var file = File.Create(Path.Combine(dir, "simulated-" + scenario + ".png"));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(file);
    }

    private static void CheckTaskbarStrip()
    {
        CheckNonPercentageTiles();
        CheckWaitingTile();
        CheckGlanceRendering();
        TaskbarDevice[] devices =
        [
            new("a", "鼠标", DeviceKind.Mouse, 65, ChargeState.Unknown, false, false, LinkKind.Receiver),
            new("b", "键盘", DeviceKind.Keyboard, 100, ChargeState.Charging, false, false, LinkKind.BluetoothLE),
            new("c", "Air", DeviceKind.Headset, 15, ChargeState.Discharging, true, false, LinkKind.Bluetooth),
            new("d", "音乐耳机", DeviceKind.Headset, 0, ChargeState.Unknown, true, true, LinkKind.Bluetooth)
        ];
        var strip = new TaskbarStrip();
        Assert.False(strip.IsHitTestVisible);
        var detail = new TaskbarDetail();
        Assert.False(detail.IsHitTestVisible);
        foreach (var device in devices.Append(devices[1] with { Id = "e", Charge = ChargeState.Full }))
        {
            bool top = device.Critical;
            detail.ArrowShift = device.Id switch { "a" => -95, "d" => 83, _ => 0 };
            detail.Display(device, ThemePalette.For(top ? ColorTheme.Graphite : ColorTheme.Ocean), top);
            detail.Measure(new Size(284, 120));
            detail.Arrange(new Rect(0, 0, 284, 120));
            detail.UpdateLayout();
            Assert.Equal(device.Title, detail.DeviceTitle.Text);
            Assert.Equal($"{device.Percent}%", detail.Percentage.Text);
            Assert.Equal(top ? VerticalAlignment.Top : VerticalAlignment.Bottom, detail.Arrow.VerticalAlignment);
            Assert.Equal(detail.ArrowShift, detail.Arrow.RenderTransform.Value.OffsetX);
            Assert.Equal(top ? -1 : 1, detail.Arrow.RenderTransform.Value.M22);
            Assert.True(detail.Percentage.ActualWidth >= 58);
            Assert.Contains(DeviceRow.LinkName(device.Link), detail.Connection.Text, StringComparison.Ordinal);
            Assert.Equal(device.Percent / 100d, ((ScaleTransform)detail.Fill.RenderTransform).ScaleX);
            Render(detail, "hover-" + device.Id, 284, 120, 2);
        }
        var pair = new HeadsetLevels(new(BatteryPosition.Left, 82, ChargeState.Discharging, false, false),
            new(BatteryPosition.Right, 13, ChargeState.Discharging, true, false),
            new(BatteryPosition.Case, 51, ChargeState.Charging, false, false));
        var headset = devices[2] with { Title = "无线耳机", Parts = pair, Percent = 13, Position = BatteryPosition.Right };
        detail.Display(headset, ThemePalette.For(ColorTheme.Iris), false);
        int headsetHeight = TaskbarDetail.HeightFor(headset);
        detail.Measure(new Size(284, headsetHeight));
        detail.Arrange(new Rect(0, 0, 284, headsetHeight));
        detail.UpdateLayout();
        Assert.Equal(3, detail.PartItems.Items.Count);
        Assert.Contains(Descendants<TextBlock>(detail.PartItems), t => t.Text == "充电盒");
        Assert.Contains(Descendants<TextBlock>(detail.PartItems), t => t.Text == "充电中");
        Assert.Contains("右耳电量偏低", detail.Connection.Text);
        Assert.Same(detail.FindResource("Warning"), detail.Percentage.Foreground);
        Render(detail, "hover-headset", 284, headsetHeight, 2);
        detail.Display(devices[2], ThemePalette.For(ColorTheme.Iris), false);
        Assert.Empty(detail.PartItems.Items);
        foreach (var (theme, width) in new[] { (ColorTheme.Chestnut, 264), (ColorTheme.Graphite, 264), (ColorTheme.Jade, 154) })
        {
            var placement = TaskbarLayout.Fit(new(0, 0, width, 40), 96, devices.Length)!.Value;
            int height = placement.Bounds.Height;
            strip.Display(devices, placement, ThemePalette.For(theme));
            strip.Measure(new Size(width, height));
            strip.Arrange(new Rect(0, 0, width, height));
            strip.UpdateLayout();
            Render(strip, "taskbar-" + theme, width, height, 3);
            var text = Descendants<TextBlock>(strip).Where(t => t.Visibility == Visibility.Visible).ToArray();
            Assert.Equal(placement.VisibleCount, strip.Tiles.Items.Count);
            Assert.Contains(text, t => t.Text == "65%");
            Assert.Contains(text, t => t.Text == "100%");
            Assert.Contains(Descendants<System.Windows.Shapes.Path>(strip), b => b.Fill == strip.FindResource("Bolt") &&
                b.Visibility == Visibility.Visible);
            if (placement.Compact)
            {
                Assert.Contains(text, t => t.Text == "! +2" && t.Foreground == strip.FindResource("Critical"));
                detail.DisplayOverflow(devices, placement.VisibleCount, 0, ThemePalette.For(theme), false);
                int popupHeight = TaskbarDetail.OverflowHeight(2);
                detail.Measure(new Size(284, popupHeight));
                detail.Arrange(new Rect(0, 0, 284, popupHeight));
                detail.UpdateLayout();
                var rows = Descendants<TextBlock>(detail.OverflowItems).Select(t => t.Text).ToArray();
                Assert.True(Array.IndexOf(rows, "0%") >= 0 && Array.IndexOf(rows, "0%") < Array.IndexOf(rows, "15%"));
                Render(detail, "hover-overflow", 284, popupHeight, 2);
                strip.Display([devices[0], devices[1], devices[2] with { Charge = ChargeState.Charging },
                    devices[3] with { Percent = 32, Critical = false, Low = false }], placement, ThemePalette.For(theme));
                Assert.Equal("+2", strip.Counter.Text);
                Assert.DoesNotContain(text, t => t.Text == "15%");
                continue;
            }
            Assert.Contains(text, t => t.Text == "0%" && t.Foreground == strip.FindResource("Critical"));
            Assert.Contains(text, t => t.Text == "15%" && t.Foreground == strip.FindResource("Warning"));
            Assert.Contains(text, t => t.Text == "音乐");
            Assert.Contains(text, t => t.Text == "Air");
        }
        foreach (int width in new[] { 184, 206 })
        {
            var placement = TaskbarLayout.Fit(new(0, 0, width, 40), 96, devices.Length)!.Value;
            strip.Display(devices, placement, ThemePalette.For(ColorTheme.Graphite));
            strip.Measure(new Size(width, 24));
            strip.Arrange(new Rect(0, 0, width, 24));
            strip.UpdateLayout();
            Assert.Equal(2, placement.VisibleCount);
            Assert.Equal(width == 206 ? "+2 · 低电 0%" : "+2 · 0%", strip.Counter.Text);
            Assert.Equal(placement.CounterSize, strip.Counter.ActualWidth);
            Render(strip, "taskbar-folded-" + width, width, 24, 3);
        }
        var compact = TaskbarLayout.Fit(new(0, 0, 116, 28), 96, 2)!.Value;
        strip.Display([devices[2] with { Title = "Air 1", Percent = 100, Low = false },
            devices[3] with { Title = "Air 2" }], compact, ThemePalette.For(ColorTheme.Iris));
        strip.Measure(new Size(116, 24));
        strip.Arrange(new Rect(0, 0, 116, 24));
        strip.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        strip.Measure(new Size(116, 24));
        strip.Arrange(new Rect(0, 0, 116, 24));
        strip.UpdateLayout();
        Render(strip, "taskbar-duplicates", 116, 24, 3);
        var ordinal = Assert.Single(Descendants<TextBlock>(strip), t => t.Text == "1");
        var bottom = ordinal.TranslatePoint(new Point(0, ordinal.ActualHeight), strip);
        Assert.InRange(bottom.Y, 20, 24);
        Assert.Contains(Descendants<TextBlock>(strip), t => t.Text == "2" && t.Visibility == Visibility.Visible);
    }

    private static void CheckTransparentTaskbar()
    {
        TaskbarDevice[] devices =
        [
            new("m", "鼠标", DeviceKind.Mouse, 65, ChargeState.Discharging, false, false, LinkKind.Receiver),
            new("k", "键盘", DeviceKind.Keyboard, 100, ChargeState.Full, false, false, LinkKind.BluetoothLE),
            new("h", "耳机", DeviceKind.Headset, 9, ChargeState.NotCharging, true, true, LinkKind.Bluetooth)
        ];
        var palette = ThemePalette.For(ColorTheme.Chestnut);
        var placement = TaskbarLayout.Fit(new(0, 0, 198, 40), 96, devices.Length)!.Value;
        const int light = 0xDBDDE1, dark = 0x222529;
        var strip = new TaskbarStrip { Width = 198, Height = 32 };
        strip.Display(devices, placement, palette);
        var collection = strip.Tiles.ItemsSource;
        foreach (TaskbarInk? ink in new TaskbarInk?[] { null, TaskbarInk.ForBackground(dark), TaskbarInk.ForBackground(light), null })
        {
            strip.ApplyStyle(palette, ink);
            strip.Measure(new Size(198, 32));
            strip.Arrange(new Rect(0, 0, 198, 32));
            strip.UpdateLayout();
            Assert.Same(collection, strip.Tiles.ItemsSource);
            var bitmap = new RenderTargetBitmap(198, 32, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(strip);
            byte[] pixels = new byte[198 * 32 * 4];
            bitmap.CopyPixels(pixels, 198 * 4, 0);
            Assert.Equal(ink.HasValue ? 0 : 255, pixels[(198 * 16 + 2) * 4 + 3]);
            Assert.Contains(Descendants<TextBlock>(strip), t => t.Text == "65%" && t.Foreground == strip.FindResource("Ink"));
            Assert.Contains(Descendants<TextBlock>(strip), t => t.Text == "9%" && t.Foreground == strip.FindResource("Critical"));
            if (ink is not { } adaptive) continue;
            Assert.Equal(adaptive.Text, ((SolidColorBrush)strip.FindResource("Accent")).Color);
            Assert.Same(Brushes.Transparent, strip.FindResource("Rule"));
        }

        // With a live overlay the content can be measured once at the old HWND width.
        // Simulate a device reconnecting, then the taskbar shrinking and growing again.
        var live = new TaskbarStrip();
        int oldWidth = 66;
        foreach (int width in new[] { 66, 132, 198, 154, 66, 132 })
        {
            int count = width == 154 ? 3 : width / 66;
            var target = TaskbarLayout.Fit(new(0, 0, width, 40), 96, count)!.Value;
            live.Display(devices[..count], target, palette, TaskbarInk.ForBackground(dark));
            foreach (int hostWidth in new[] { oldWidth, width })
            {
                live.Measure(new Size(hostWidth, 32));
                live.Arrange(new Rect(0, 0, hostWidth, 32));
                live.UpdateLayout();
            }
            Assert.Equal(width == 154 ? 116 : width, live.Tiles.ActualWidth);
            var percentages = Descendants<TextBlock>(live).Where(t => t.Text.EndsWith('%')).ToArray();
            Assert.Equal(target.VisibleCount, percentages.Length);
            foreach (var label in percentages)
            {
                double x = label.TranslatePoint(new Point(0, 0), live).X;
                Assert.InRange(x, 0, live.Tiles.ActualWidth - label.ActualWidth);
            }
            oldWidth = width;
        }
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER"))) return;
        var board = new StackPanel { Width = 496, Background = Brushes.White };
        var labels = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Height = 36 };
        foreach (var title in new[] { "A    原版底色", "B    透明自适应" })
            labels.Children.Add(new TextBlock { Text = title, FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(39, 47, 57)),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        board.Children.Add(labels);
        foreach (int rgb in new[] { light, dark })
        {
            var row = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Height = 48,
                Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)) };
            foreach (bool transparent in new[] { false, true })
            {
                var variant = new TaskbarStrip { Width = 198, Height = 32, VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center };
                variant.Display(devices, placement, palette, transparent ? TaskbarInk.ForBackground(rgb) : null);
                row.Children.Add(variant);
            }
            board.Children.Add(row);
        }
        board.Measure(new Size(496, 132));
        board.Arrange(new Rect(0, 0, 496, 132));
        board.UpdateLayout();
        Render(board, "taskbar-comparison", 496, 132, 2);
    }

    [Fact]
    public async Task WpfRendersEachPageAndRespondsToCommandsOnSta()
    {
        var oldConnections = await SampleOldConnectionsAsync();
        Exception? failure = null;
        var checkpoint = "starting STA";
        void Enter(string scenario) => Volatile.Write(ref checkpoint, scenario);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                App.ConfigureRendering();
                Assert.Equal(System.Windows.Interop.RenderMode.SoftwareOnly, RenderOptions.ProcessRenderMode);
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/PeriDock;component/Theme.xaml")
                });
                Enter("taskbar and hover details");
                CheckTaskbarStrip();
                CheckHoverCharts();
                CheckTransparentTaskbar();
                CheckColoredMeters();
                CheckTaskbarStyles();
                CheckIconVariants();
                CheckShellSpacing();
                Enter("navigation and commands");
                CheckNavigationKeys();
                CheckPreviewCommandBinding();
                CheckWheelRouting();
                Enter("offline smoke views");
                var offlineView = new PanelViewModel();
                var smokeHost = new MainWindow(offlineView) { AllowClose = true };
                _ = new System.Windows.Interop.WindowInteropHelper(smokeHost).EnsureHandle();
                App.CheckViews(smokeHost, offlineView);
                Assert.True(offlineView.SettingsOpen);
                Assert.False(smokeHost.IsVisible);
                smokeHost.Close();
                // Keep update timestamps reproducible even when renders cross a minute boundary.
                var updateClock = new FakeTimeProvider(Now);
                var vm = new PanelViewModel(updateClock) { UsbSearch = new UsbSearchStub() };
                vm.Working(false);
                var window = new MainWindow(vm);
                var root = (FrameworkElement)window.Content;
                void Layout(string scenario, double scale = 1, int width = 430) =>
                    LayoutAt(scenario, scale, width, 570);
                void LayoutAt(string scenario, double scale, int width, int height)
                {
                    Enter(scenario);
                    var size = new Size(width, height);
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    // An off-screen visual has no presentation source to run the next layout pass.
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    root.UpdateLayout();
                    Assert.InRange(root.ActualWidth, width - 40, width);
                    Render(root, scenario, width, height, scale);
                }
                (string? Action, string? Target) last = default;
                vm.Requested += (action, id) => last = (action, id);
                DriverIntent? driver = null;
                vm.DriverRequested += intent => driver = intent;
                void Request(DependencyObject page, string action, string? id = null)
                {
                    last = default;
                    var button = Descendants<Button>(page).First(b => b.CommandParameter as string == action);
                    ExecuteBoundCommand(button);
                    Assert.Equal(action, last.Action);
                    Assert.Equal(id, last.Target);
                }
                var (newMode, oldMode) = IdentityTests.KeyboardTransition();
                vm.Display([newMode], Now, false, [oldMode]);
                Layout("binding-prompt-compact", 2, 345);
                Assert.Equal(Visibility.Visible, window.AssociationBar.Visibility);
                var offerButtons = Descendants<Button>(window.AssociationBar).ToArray();
                Assert.Equal(3, offerButtons.Length);
                foreach (var button in offerButtons)
                {
                    Assert.True(button.ActualWidth > 0 && button.Command != null);
                    var position = button.TranslatePoint(default, window.AssociationBar);
                    Assert.InRange(position.X + button.ActualWidth, 0, window.AssociationBar.ActualWidth);
                    Assert.InRange(position.Y + button.ActualHeight, 0, window.AssociationBar.ActualHeight);
                }
                ExecuteBoundCommand(window.ReviewAssociation);
                Layout("binding-prompt-review");
                Assert.Equal(Visibility.Collapsed, window.AssociationBar.Visibility);
                Assert.Equal(oldMode.Id, Assert.Single(Descendants<DeviceDetails>(root)).MergeTarget.SelectedValue);
                Assert.True(vm.CanChooseSettings && vm.UseOtherSettings);
                vm.Navigate();
                var sampleHeadset = Fixture().Single(x => x.Device.Kind == DeviceKind.Headset);
                RecordedCell[] partSamples = [
                    new(new("left", 82, null, Origin.Gatt, Now, Now, ChargeState.Discharging, Position: BatteryPosition.Left), Now),
                    new(new("right", 13, null, Origin.Gatt, Now, Now, ChargeState.Discharging, Position: BatteryPosition.Right), Now),
                    new(new("case", 51, null, Origin.Gatt, Now, Now, ChargeState.Charging, Position: BatteryPosition.Case), Now)];
                var sampleChannel = sampleHeadset.Active with { Last = partSamples, Current = partSamples,
                    State = LinkState.Online, Error = Failure.None, Paused = false };
                var earbuds = sampleHeadset with { Title = "无线耳机", Active = sampleChannel, Channels = [sampleChannel],
                    Options = new(ShowOnTaskbar: true) };
                vm.Display([earbuds], Now, false);
                Layout("headset", 2, 345);
                Assert.Equal(3, Descendants<ProgressBar>(root).Count(p => p.DataContext is BatteryTile));
                var selectedParts = Assert.Single(TaskbarDevices.Select([earbuds], false));
                Assert.Equal(13, selectedParts.Percent);
                Assert.True(selectedParts.Parts!.Right!.Value.Low);
                Assert.Equal(ChargeState.Charging, selectedParts.Parts.Case!.Value.Charge);
                var multiHistory = new BatteryHistory(null, Now);
                multiHistory.Observe([earbuds], Now);
                vm.SetHistory(multiHistory, true, 7);
                vm.Open(earbuds.Id);
                Layout("earbuds-trend", 2, 345);
                var earView = Assert.Single(Descendants<DeviceDetails>(root));
                Assert.Equal("right", earView.HistoryPartPicker.SelectedValue);
                Assert.Equal(3, earView.HistoryPartPicker.Items.Count);
                Assert.Equal("13%", vm.Chart!.CurrentLabel);
                Assert.Same(earView.FindResource("Warning"), earView.CurrentLevel.Foreground);
                earView.HistoryPartPicker.SetCurrentValue(ComboBox.SelectedValueProperty, "case");
                Layout("earbuds-case", 2, 430);
                Assert.Equal("case", vm.HistoryPart);
                Assert.Equal("充电盒", vm.Chart.PartLabel);
                Assert.Equal("51%", vm.Chart.CurrentLabel);
                Assert.Same(earView.FindResource("Accent"), earView.CurrentLevel.Foreground);
                Assert.True(earView.Plot.TranslatePoint(new Point(0, earView.Plot.ActualHeight), earView.DetailsScroll).Y + 17
                    <= earView.DetailsScroll.ViewportHeight);
                Assert.Equal(51, Assert.Single(vm.Chart.Points).Percent);
                Assert.True(earView.Plot.Step(Key.Home));
                Assert.Contains("51%", earView.Plot.Inspection);
                vm.Display([earbuds], Now.AddSeconds(30), false);
                Layout("earbuds-tick");
                Assert.Contains("51%", earView.Plot.Inspection);
                earView.HistoryPartPicker.SetCurrentValue(ComboBox.SelectedValueProperty, "left");
                Layout("earbuds-left");
                Assert.Empty(earView.Plot.Inspection);
                Assert.Equal("82%", vm.Chart.CurrentLabel);
                vm.Navigate();
                vm.SetHistory(null, false, 7);
                var solo = earbuds with { Active = sampleChannel with { Current = [partSamples[0]] } };
                Assert.Equal("左耳", Assert.Single(new DeviceRow(solo, Now).Parts).Name);
                Assert.Null(Assert.Single(TaskbarDevices.Select([solo], false)).Parts!.Case);
                var soloRow = new DeviceRow(solo with { Active = solo.Active with { Last = solo.Active.Current } }, Now);
                var soloTrend = Trend.Create(new BatteryHistory(null, Now), soloRow, Now);
                Assert.True(soloTrend.ShowSingleLabel);
                Assert.Equal("左耳", soloTrend.PartLabel);
                Assert.Empty(new DeviceRow(solo with { Active = solo.Active with { State = LinkState.Offline } }, Now).Parts);
                vm.Display([], Now, false);
                Layout("empty");
                Assert.Empty(Descendants<DeviceDetails>(root));
                Assert.Empty(Descendants<SettingsView>(root));
                Assert.True(vm.ShowDiscoveryActions);
                Request(root, "diagnostic-settings");
                Assert.Equal("diagnostic-settings", last.Action);
                window.EmptyUsb.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(vm.Manage && vm.FindingUsb);
                Assert.False(vm.ShowDiscoveryActions);
                vm.Navigate(manage: false);
                Assert.False(vm.FindingUsb);
                Layout("empty-narrow", width: 345);
                Request(root, "bluetooth");
                Assert.False(window.TryHandleShortcut(ModifierKeys.Control, Key.M, isRepeat: true));
                Assert.False(window.TryHandleShortcut(ModifierKeys.Control | ModifierKeys.Shift, Key.M));
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.OemComma));
                Assert.Equal("bluetooth", last.Action);
                Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.OemComma));
                Assert.Equal("settings", last.Action);
                Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.M));
                Assert.Equal("manage", last.Action);
                vm.Working(true);
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.F5));
                vm.Working(false);
                vm.SetPaused(true);
                Layout("paused");
                Layout("paused-narrow", width: 345);
                Assert.True(window.FindButton.TranslatePoint(default, window.BrandName).X >= window.BrandName.ActualWidth + 8);
                Assert.False(Descendants<Button>(root).Single(b => b.CommandParameter as string == "refresh").IsEnabled);
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.F5));
                Assert.Equal("manage", last.Action);
                Request(root, "pause-all");
                vm.SetPaused(false);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.F5));
                Assert.Equal("refresh", last.Action);
                var cards = Fixture().ToArray();
                cards[0] = cards[0] with { Options = new(DriverUrl: "https://example.org/config") };
                CheckHiddenLayout(window, vm, () => Layout("groups-only-hidden", width: 345));
                CheckUsbFinder(window, vm, Layout);
                vm.Display(cards, Now, false);
                Layout("home");
                CheckPanelShadow(root);
                Layout("home-150", 1.5);
                Layout("home-200", 2);
                LayoutAt("short-home", 1.5, 345, 340);
                Assert.True(window.DeviceScroll.ViewportHeight >= 120);
                vm.Message("这台设备的连接信息未能写入磁盘，请检查文件夹权限并关闭占用设置文件的程序。" +
                    "本次更改只在本次运行中有效。可以在设置中打开数据目录，确认写入权限后重试。" +
                    "如果问题仍然存在，请在提交诊断信息之前确认预览的内容。");
                LayoutAt("short-home-notice", 1.5, 345, 340);
                Assert.True(window.DeviceScroll.ViewportHeight >= 92);
                Assert.True(window.NoticeScroll.IsTabStop);
                window.NoticeScroll.ScrollToEnd();
                LayoutAt("short-notice-end", 1.5, 345, 340);
                Assert.True(window.NoticeScroll.VerticalOffset > 0);
                vm.Message("另一条提示。" + vm.Notice);
                LayoutAt("short-notice-next", 1.5, 345, 340);
                Assert.Equal(0, window.NoticeScroll.VerticalOffset);
                vm.Message("已恢复监控。");
                LayoutAt("short-notice-brief", 1.5, 345, 340);
                Assert.False(window.NoticeScroll.IsTabStop);
                vm.Message("");
                Layout("home-back");
                CheckSystemAppearance(window, vm, Layout);
                CheckDeviceSearch(window, vm, cards, Layout);
                CheckDeviceMenus(window, vm);
                vm.Display([cards[0] with { Options = cards[0].Options with { Hidden = true } }, .. cards.Skip(1)], Now, false);
                vm.HiddenNotice(cards[0]);
                Layout("undo-hidden", width: 345);
                Request(root, "undo-hide");
                Assert.True(vm.CanUndoHide);
                vm.DismissNotice.Execute(null);
                Assert.False(vm.CanUndoHide);
                vm.Display(cards, Now, false);
                CheckPanelSections(window, vm, cards, Layout);
                var keyboard = cards.Single(c => c.Device.Kind == DeviceKind.Keyboard);
                var sample = new RecordedCell(new(Cell.Main, 100, null, Origin.Gatt, Now, Now), Now);
                var active = keyboard.Active with
                {
                    Device = keyboard.Device with { Connection = LinkState.Online },
                    State = LinkState.Online, Error = Failure.None, Current = [sample], Last = [sample]
                };
                var connected = keyboard with { Active = active, Channels = [active] };
                CheckPowerCards(window, vm, connected, Layout);
                CheckCardEstimates(window, vm, connected, earbuds, Layout);
                vm.Display([cards[0], connected, cards[1]], Now.AddMinutes(3), false);
                vm.Theme = ThemePalette.For(ColorTheme.Chestnut);
                Layout("compact-connections");
                CheckPanelAutomation(window, vm, [cards[0], connected, cards[1]], Layout);
                var captions = Descendants<TextBlock>(root).Select(t => t.Text).ToArray();
                Assert.Contains("2.4G · 3 分钟前", captions);
                Assert.Contains("蓝牙 · 3 分钟前", captions);
                Assert.DoesNotContain(captions, text => text.Contains("HID", StringComparison.Ordinal)
                    || text.Contains("蓝牙电池服务", StringComparison.Ordinal)
                    || text.Contains("低功耗蓝牙", StringComparison.Ordinal));
                void CheckDriverButtons(bool narrow)
                {
                    var drivers = Descendants<Button>(root).Where(b => b.Name == "DriverAction").ToArray();
                    Assert.Equal(3, drivers.Length);
                    foreach (var driver in drivers)
                    {
                        var caption = Assert.Single(Descendants<TextBlock>(driver), t => t.Name == "DriverCaption");
                        Assert.Equal(narrow ? Visibility.Collapsed : Visibility.Visible, caption.Visibility);
                        Assert.True(driver.ActualWidth >= 30 && driver.ActualHeight >= 30);
                        Assert.False(string.IsNullOrWhiteSpace(System.Windows.Automation.AutomationProperties.GetName(driver)));
                        Assert.NotNull(driver.ToolTip);
                        var row = Assert.IsType<DeviceRow>(driver.DataContext);
                        Assert.Equal(row.HasDriver || row.HasReleasedChannel ? 1 : 0, driver.Opacity);
                        Assert.Equal(row.HasDriver || row.HasReleasedChannel, driver.IsHitTestVisible);
                    }
                }
                CheckDriverButtons(false);
                Button KeyboardButton() => Descendants<Button>(root).Single(b =>
                    b.Name == "CardButton" && b.DataContext is DeviceRow r && r.Id == connected.Id);
                var originalButton = KeyboardButton();
                void SetKeyboardLevel(RecordedCell point)
                {
                    var view = active with { Current = [point], Last = [point] };
                    var changed = connected with { Active = view, Channels = [view] };
                    vm.Display([cards[0], changed, cards[1]], Now.AddMinutes(3), false);
                    Layout("level-" + point.Value.Percent);
                    Assert.Same(originalButton, KeyboardButton());
                    Assert.Contains(Descendants<TextBlock>(originalButton), t => t.Text == $"{point.Value.Percent}%");
                    Assert.Equal(point.Value.Percent!.Value, Assert.Single(Descendants<ProgressBar>(originalButton)).Value);
                }
                SetKeyboardLevel(sample with { Value = sample.Value with { Percent = 9 } });
                Assert.Contains(Descendants<TextBlock>(originalButton), t => t.Text == "电量紧急");
                SetKeyboardLevel(sample);
                Layout("compact-narrow", width: 345);
                CheckDriverButtons(true);
                Button Pencil(string id) => Descendants<Button>(root).Single(button =>
                    button.Command == vm.BeginRename && Equals(button.CommandParameter, id));
                Assert.All(vm.Rows, item =>
                {
                    var pencil = Pencil(item.Id);
                    Assert.True(pencil.ActualWidth >= 22);
                    Assert.Equal(0, pencil.Opacity);
                    Assert.False(pencil.IsHitTestVisible);
                    Assert.Equal("重命名 " + item.Title, System.Windows.Automation.AutomationProperties.GetName(pencil));
                });
                ExecuteBoundCommand(Pencil(connected.Id));
                Layout("rename");
                var name = Assert.Single(Descendants<TextBox>(window.DeviceList));
                Assert.Equal(connected.Title, name.Text);
                Assert.Equal(60, name.MaxLength);
                Assert.True(vm.Home);
                name.SetCurrentValue(TextBox.TextProperty, "办公键盘");
                name.Select(1, 2);
                vm.Display([connected, cards[0], cards[1]], Now.AddMinutes(4), false);
                Layout("rename-narrow", width: 345);
                Assert.Same(name, Assert.Single(Descendants<TextBox>(window.DeviceList)));
                Assert.Equal("公键", name.SelectedText);
                Assert.True(name.ActualWidth > 120);
                Assert.Equal("办公键盘", name.Text);
                var draft = Assert.IsType<DeviceRename>(name.DataContext);
                Assert.Equal("办公键盘", draft.Text);
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.ImeProcessed, source: name));
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.Enter, isRepeat: true, source: name));
                ExecuteBoundCommand(Descendants<Button>(root).Single(b => b.Command == draft.Save));
                Assert.Equal(("rename", connected.Id), last);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Layout("rename-cancelled");
                Assert.True(vm.Home);
                Assert.Empty(Descendants<TextBox>(window.DeviceList));
                Assert.Equal(connected.Title, vm.Rows[0].Title);
                var tile = Descendants<Button>(root).Single(b => b.CommandParameter == vm.Rows[1]);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.F2, source: tile));
                Layout("rename-switch");
                var mouseName = Assert.Single(Descendants<TextBox>(window.DeviceList));
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Enter, source: mouseName));
                Assert.Equal(("rename", cards[0].Id), last);
                ExecuteBoundCommand(Pencil(connected.Id));
                Layout("rename-switched");
                var switched = Assert.IsType<DeviceRename>(Assert.Single(Descendants<TextBox>(window.DeviceList)).DataContext);
                ExecuteBoundCommand(Descendants<Button>(root).Single(b => b.Command == switched.Cancel));
                Assert.All(vm.Rows, item => Assert.Null(item.Rename));
                vm.Theme = ThemePalette.For(ColorTheme.Jade);
                vm.Display(cards, Now, false);
                Layout("connections-restored");
                var links = Descendants<Button>(root).Where(b => b.Command == vm.OpenDriver).ToList();
                Assert.Equal(cards.Length, links.Count);
                ExecuteBoundCommand(links[0]);
                Assert.Equal(new DriverIntent(DriverAction.Open, cards[0]), driver);
                Assert.True(vm.Home);
                var offline = vm.Rows.Single(row => row.Card.Active.State == LinkState.Offline);
                ExecuteBoundCommand(links.Single(b => Equals(b.CommandParameter, offline.Id)));
                Layout("offline");
                Assert.True(vm.FocusDriver && vm.Details);
                Assert.Same(offline, vm.Selected);
                var offlinePage = Assert.Single(Descendants<DeviceDetails>(root));
                Assert.DoesNotContain(Descendants<TextBlock>(offlinePage), t => t.Text.Contains("82%", StringComparison.Ordinal));
                Assert.Equal(Visibility.Collapsed, offlinePage.Shortcuts.Children[0].Visibility);
                var address = (TextBox)offlinePage.FindName("DriverEditor");
                var driverButton = Descendants<Button>(offlinePage).Single(b => b.Command == vm.OpenSelectedDriver);
                Assert.False(driverButton.IsEnabled);
                address.SetCurrentValue(TextBox.TextProperty, "https://example.org/driver");
                Assert.Equal("https://example.org/driver", vm.DriverUrl);
                Assert.True(driverButton.IsEnabled);
                driver = null;
                ExecuteBoundCommand(driverButton);
                Assert.Equal(new DriverIntent(DriverAction.Open, offline.Card), driver);
                vm.Navigate();
                Layout("home-narrow", width: 345);
                Layout("returned");
                Request(root, "refresh");
                Request(root, "settings");
                var mouse = Descendants<Button>(root).Single(b => b.CommandParameter == vm.Rows[0]);
                Assert.Same(vm.SelectDevice, mouse.Command);
                ExecuteBoundCommand(mouse);
                Layout("details");
                Assert.True(vm.Details);
                Assert.Same(vm.Rows[0], vm.Selected);
                var details = Assert.Single(Descendants<DeviceDetails>(root));
                Assert.Contains(Descendants<TextBlock>(details), t => t.Text.Contains("厂商 HID", StringComparison.Ordinal));
                Assert.Empty(Descendants<SettingsView>(root));
                static void Jump(SectionStrip strip, string label)
                {
                    var tab = strip.Children.OfType<RadioButton>().Single(t => (string)t.Content == label);
                    tab.IsChecked = true;
                    tab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                void CheckDetailLink(string label, FrameworkElement target, string scenario)
                {
                    Jump(details.Shortcuts, label);
                    Layout(scenario, width: 345);
                    double top = target.TranslatePoint(default, details.DetailsScroll).Y;
                    Assert.InRange(top, -1, details.DetailsScroll.ViewportHeight - 32);
                    Assert.Equal(label, details.Shortcuts.Children.OfType<RadioButton>().Single(t => t.IsChecked == true).Content);
                }
                Layout("before-jump", width: 345);
                CheckDetailLink("提醒", details.ReminderSection, "reminders");
                Assert.Equal(Visibility.Collapsed, details.NotificationHint.Visibility);
                vm.Selected!.Block = NotificationBlock.User;
                Layout("notifications-off", width: 345);
                Assert.Equal(Visibility.Visible, details.NotificationHint.Visibility);
                Assert.Contains(Descendants<TextBlock>(details.NotificationHint), t =>
                    t.Text == "Windows 通知已关闭" && t.ActualWidth > 0);
                var settingsLink = Assert.Single(Descendants<Button>(details.NotificationHint));
                Assert.Equal(Visibility.Visible, settingsLink.Visibility);
                Request(details, "notification-settings", cards[0].Id);
                vm.Selected.Block = NotificationBlock.Policy;
                Layout("notifications-policy", width: 345);
                Assert.Equal(Visibility.Collapsed, settingsLink.Visibility);
                vm.Selected.Block = NotificationBlock.None;
                Layout("notifications-restored", width: 345);
                Assert.Equal(Visibility.Collapsed, details.NotificationHint.Visibility);
                CheckDetailLink("显示", details.DisplaySection, "display");
                CheckDetailLink("驱动", details.DriverSection, "driver");
                CheckDetailLink("诊断", details.StatusSection, "device-status");
                CheckDetailLink("电量", details.DetailSections, "details-narrow");
                Request(details, "retry", cards[0].Id);
                static void ToggleViaAutomation(CheckBox box)
                {
                    var peer = new System.Windows.Automation.Peers.CheckBoxAutomationPeer(box);
                    ((System.Windows.Automation.Provider.IToggleProvider)peer).Toggle();
                }
                Assert.False(details.ShowOnTaskbar.IsChecked);
                Assert.Same(vm.Selected, Assert.Single(Descendants<TaskbarColorPicker>(details)).DataContext);
                ToggleViaAutomation(details.ShowOnTaskbar);
                Assert.Equal(("taskbar-on", cards[0].Id), last);
                Assert.Equal(Visibility.Collapsed, details.DraftActions.Visibility);
                Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.S));
                Assert.Equal(("taskbar-on", cards[0].Id), last);
                var editor = Descendants<TextBox>(details).Single(box =>
                    System.Windows.Automation.AutomationProperties.GetName(box) == "设备别名");
                string originalAlias = editor.Text;
                editor.SetCurrentValue(TextBox.TextProperty, "测试新别名");
                Assert.Equal("测试新别名", vm.Alias);
                Assert.True(vm.HasDraft);
                Assert.Equal(Visibility.Visible, details.DraftActions.Visibility);
                Request(details, "save", cards[0].Id);
                editor.SetCurrentValue(TextBox.TextProperty, originalAlias);
                Assert.Equal(Visibility.Collapsed, details.DraftActions.Visibility);
                editor.SetCurrentValue(TextBox.TextProperty, "测试新别名");
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.True(vm.Details);
                Layout("draft", width: 345);
                Assert.Contains(Descendants<Button>(details), button => button.Content as string == "放弃未保存项" &&
                    button.ActualWidth >= 90 && button.ToolTip.ToString()!.Contains("即时设置会保留", StringComparison.Ordinal));
                last = default;
                Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.S));
                Assert.Equal(("save", cards[0].Id), last);
                details.CriticalEditor.SetCurrentValue(TextBox.TextProperty, "99");
                Assert.False(vm.TryEdit(out _));
                LayoutAt("short-draft-error", 1.5, 345, 340);
                Assert.InRange(details.CriticalEditor.TranslatePoint(default, details.DetailsScroll).Y, 0,
                    details.DetailsScroll.ViewportHeight - details.CriticalEditor.ActualHeight);
                Layout("draft-error", width: 345);
                Assert.Equal("99", details.CriticalEditor.SelectedText);
                Assert.True(Validation.GetHasError(details.CriticalEditor));
                Assert.False(Validation.GetHasError(details.LowEditor));
                Assert.Equal(vm.Notice, System.Windows.Automation.AutomationProperties.GetHelpText(details.CriticalEditor));
                var errorBox = (Border)details.CriticalEditor.Template.FindName("box", details.CriticalEditor);
                Assert.Same(details.CriticalEditor.FindResource("Critical"), errorBox.BorderBrush);
                Assert.InRange(details.CriticalEditor.TranslatePoint(default, details.DetailsScroll).Y, 0, details.DetailsScroll.ViewportHeight);
                details.CriticalEditor.SetCurrentValue(TextBox.TextProperty, "10");
                Assert.False(vm.HasNotice);
                Layout("draft-corrected", width: 345);
                Assert.False(Validation.GetHasError(details.CriticalEditor));
                Assert.NotSame(details.CriticalEditor.FindResource("Critical"), errorBox.BorderBrush);
                details.DetailsScroll.ScrollToTop();
                Assert.False(window.TryHandleShortcut(ModifierKeys.Control, Key.M));
                Assert.False(window.TryHandleShortcut(ModifierKeys.Control, Key.OemComma));
                Assert.False(window.TryHandleShortcut(ModifierKeys.None, Key.Escape, isRepeat: true));
                Assert.True(vm.Details);
                vm.Display(cards, Now.AddSeconds(30), false);
                Assert.Equal("测试新别名", editor.Text);
                var handoff = cards[0].Active with { Current = [], Paused = true, BusReleased = true };
                var linked = cards[0] with { Active = handoff, Channels = [handoff], UndiscoveredChannels = 1 };
                vm.Display([linked, .. cards.Skip(1)], Now.AddSeconds(31), false);
                Layout("handoff");
                var restore = Assert.Single(Descendants<Button>(details), b => b.CommandParameter is ReleasedInterface);
                Assert.Same(vm.RestoreInterface, restore.Command);
                ExecuteBoundCommand(restore);
                Assert.Equal(new DriverIntent(DriverAction.Restore, linked, linked.Device.Id), driver);
                var split = Descendants<Button>(details).Single(b => b.CommandParameter as string == "split");
                Assert.Equal(Visibility.Visible, split.Visibility);
                Request(details, "split", linked.Id);
                vm.Display(cards, Now.AddSeconds(32), false);
                Assert.Equal("测试新别名", editor.Text);
                var history = new BatteryHistory(null, Now);
                for (int i = 0; i < 24; i++)
                {
                    var time = Now.AddMinutes((i - 23) * 30);
                    if (i is 11 or 12) { history.Observe([], time); continue; }
                    var t = new Telemetry();
                    bool charging = i is >= 6 and <= 9;
                    int level = i switch { < 6 => 72 - i * 4, <= 9 => 52 + (i - 5) * 10, _ => 92 - (i - 9) * 3 };
                    t.Apply(Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid,
                        time, time, charging ? ChargeState.Charging : ChargeState.Discharging)), time);
                    var view = t.View(cards[0].Device, false, time);
                    var observed = cards[0] with { Active = view, Channels = [view] };
                    history.Observe([observed], time);
                    if (i == 23) vm.Display([observed, .. cards.Skip(1)], time, false);
                }
                vm.SetHistory(history, true, 7);
                Layout("history");
                CheckHistoryChart(details.HistorySection);
                Layout("history-inspect");
                details.Plot.InspectAt(0);
                Assert.True(vm.Chart!.HasSamples);
                Assert.Equal("50%", vm.Chart.CurrentLabel);
                Assert.Contains("每小时下降 6", vm.Chart.Statistics);
                Assert.Contains("连续放电记录 5 小时", vm.Chart.Statistics);
                Request(details, "history-csv", cards[0].Id);
                Request(details, "history-clear", cards[0].Id);
                history.SetPaused(true, Now);
                vm.SetHistory(history, true, 7);
                Assert.Equal("恢复记录", vm.HistoryPauseAction);
                Assert.Contains("已暂停", vm.Chart.Caption);
                history.SetPaused(false, Now);
                vm.SetHistory(history, true, 7);
                Assert.False(vm.AllowMonth);
                vm.SetHistory(history, true, 30);
                details.HistoryRange.SelectedIndex = 2;
                Layout("history-month", width: 345);
                Assert.Equal(30, vm.Chart!.Days);
                Assert.Equal(22, vm.Chart.Points.Count);
                details.HistoryRange.SelectedIndex = 1;
                Assert.Equal(7, vm.Chart!.Days);
                vm.SetHistory(history, true, 7);
                CheckHistoryConnections(vm, details, Layout);
                vm.SetHistory(history, true, 7);
                Request(details, "back", cards[0].Id);
                vm.Navigate();
                vm.Theme = ThemePalette.For(ColorTheme.Chestnut);
                vm.Updates.Kind = PeriDock.Application.Updates.PackageKind.Portable;
                Layout("before-update");
                var badge = Descendants<Button>(root).Single(b => b.CommandParameter as string == "update-settings");
                Assert.Equal(Visibility.Collapsed, badge.Visibility);
                Assert.True(vm.Updates.CheckAsync(new TestReleases(new PeriDock.Application.Updates.ReleaseInfo(
                    "v99.100.101", false, false)), false).IsCompletedSuccessfully);
                Assert.Equal("12-21 12:00", vm.Updates.LastCheck);
                Layout("update-badge");
                Layout("update-badge-narrow", width: 345);
                Assert.Equal(Visibility.Visible, badge.Visibility);
                Assert.True(badge.ActualWidth > 70);
                Request(root, "update-settings");
                vm.Navigate(settings: true, focusUpdates: true);
                Layout("update-available");
                var updatePage = Assert.Single(Descendants<SettingsView>(root));
                Assert.Same(updatePage.UpdateSection, updatePage.SettingsSections.Children[^1]);
                Assert.True(updatePage.SettingsScroll.ScrollableHeight > 0);
                Assert.Equal(updatePage.SettingsScroll.ScrollableHeight, updatePage.SettingsScroll.VerticalOffset, 1);
                Assert.Equal(Visibility.Collapsed, updatePage.UpdateShortcut.Visibility);
                updatePage.SettingsScroll.ScrollToHome();
                Layout("settings-badge-narrow", width: 345);
                Assert.Equal(Visibility.Visible, updatePage.UpdateShortcut.Visibility);
                var shortcut = Assert.Single(Descendants<Button>(updatePage.UpdateShortcut));
                Assert.Equal(Visibility.Visible, shortcut.Visibility);
                shortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout("settings-jump-narrow", width: 345);
                Assert.Equal(updatePage.SettingsScroll.ScrollableHeight, updatePage.SettingsScroll.VerticalOffset, 1);
                Assert.Equal(Visibility.Collapsed, updatePage.UpdateShortcut.Visibility);
                var tag = Descendants<TextBlock>(updatePage.UpdateSection).Single(text => text.Text == "99.100.101");
                Assert.InRange(tag.ActualHeight, 10, 21);
                var download = Descendants<Button>(root).Single(b => b.CommandParameter as string == "download-update");
                Assert.Equal(Visibility.Visible, download.Visibility);
                Assert.Equal("下载便携版", download.Content);
                Request(root, "download-update");
                updateClock.Advance(TimeSpan.FromMinutes(1));
                Assert.True(vm.Updates.CheckAsync(new TestReleases(new PeriDock.Application.Updates.ReleaseInfo(
                    "v" + AppVersion.Current, false, false)), true).IsCompletedSuccessfully);
                Assert.Equal("12-21 12:01", vm.Updates.LastCheck);
                Layout("update-current");
                Assert.Equal(Visibility.Collapsed, download.Visibility);
                Assert.Equal(Visibility.Collapsed, badge.Visibility);
                Assert.Contains(Descendants<TextBlock>(root), text => text.Text == "已是最新版本");
                vm.Navigate();
                Layout("returned-from-updates");
                Assert.True(vm.OpenTaskbarSettings());
                Layout("tray-taskbar", width: 345);
                var direct = Assert.Single(Descendants<SettingsView>(root));
                Assert.False(vm.FocusTaskbar);
                Assert.Equal(Visibility.Visible, direct.TaskbarOptions.Visibility);
                Assert.InRange(direct.TaskbarRow.TranslatePoint(default, direct.SettingsScroll).Y, 4, 8);
                vm.TaskbarEditor.Begin.Execute(null);
                vm.TaskbarEditor.Position = 311;
                direct.SettingsScroll.ScrollToEnd();
                Layout("tray-before-return");
                Assert.True(vm.OpenTaskbarSettings());
                Layout("tray-return-taskbar", width: 345);
                Assert.True(vm.TaskbarEditor.Editing);
                Assert.Equal(311, vm.TaskbarEditor.Position);
                Assert.InRange(direct.TaskbarRow.TranslatePoint(default, direct.SettingsScroll).Y, 4, 8);
                Assert.True(vm.OpenDiagnosticSettings());
                Layout("tray-diagnostics", width: 345);
                Assert.True(vm.TaskbarEditor.Editing);
                Assert.Equal(311, vm.TaskbarEditor.Position);
                Assert.False(vm.PreviewVisible);
                Assert.InRange(direct.DiagnosticSection.TranslatePoint(default, direct.SettingsScroll).Y, 0, 100);
                vm.Navigate();
                Layout("tray-returned");
                vm.Navigate(settings: true);
                LayoutAt("short-settings", 1.5, 345, 340);
                Layout("settings");
                var preferences = Assert.Single(Descendants<SettingsView>(root));
                // Exercise the real automation peer, with a test state reader instead of modifying Windows startup.
                GlanceShortcut? keyChoice = null;
                vm.GlanceRequested += key => keyChoice = key;
                preferences.GlancePicker.SetCurrentValue(ComboBox.SelectedValueProperty, GlanceShortcut.CtrlShiftF9);
                Assert.Equal(GlanceShortcut.CtrlShiftF9, keyChoice);
                vm.ReportShortcut(GlanceShortcut.Disabled, false);
                Layout("glance-conflict", width: 345);
                Assert.Equal(GlanceShortcut.Disabled, preferences.GlancePicker.SelectedValue);
                Request(preferences, "glance-preview");
                vm.ReportShortcut(GlanceShortcut.CtrlShiftF9, true);
                Layout("glance-enabled", width: 345);
                Assert.Equal(GlanceShortcut.CtrlShiftF9, preferences.GlancePicker.SelectedValue);
                Assert.Contains(Descendants<TextBlock>(preferences.GlancePicker), t => t.Text == "Ctrl + Shift + F9");
                keyChoice = null;
                preferences.GlanceCustom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.None, Key.B, false, true));
                Assert.False(preferences.GlanceConfirm.IsEnabled);
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.Alt, Key.F4, false, true));
                Assert.False(preferences.GlanceConfirm.IsEnabled);
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.Control | ModifierKeys.Shift, Key.K, false, true));
                Assert.True(preferences.GlanceConfirm.IsEnabled);
                Assert.Null(keyChoice);
                Layout("glance-record", width: 345);
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.None, Key.Escape, false, true));
                Assert.Null(keyChoice);
                Assert.Equal(Visibility.Collapsed, preferences.GlanceRecording.Visibility);
                preferences.GlanceCustom.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift,
                    Key.NumPad9, false, true));
                Assert.True(preferences.RecordGlanceKey(ModifierKeys.None, Key.Enter, false, true));
                var custom = new GlanceShortcut(7, 0x69);
                Assert.Equal(custom, keyChoice);
                keyChoice = null;
                vm.ReportShortcut(custom, true);
                Layout("glance-custom", width: 345);
                Assert.Contains(Descendants<TextBlock>(preferences.GlancePicker), t => t.Text == "自定义");
                Assert.Contains(custom.Label, preferences.GlanceKeyHint.Text);
                Assert.True(preferences.GlanceKeyHint.FontSize >= 12);
                vm.ReportShortcut(GlanceShortcut.CtrlAltB, true, custom);
                Layout("glance-conflict-retained", width: 345);
                Assert.Equal("重新录入", preferences.GlanceCustom.Content);
                Assert.Contains(custom.Label, vm.GlanceHint);
                Assert.Contains(GlanceShortcut.CtrlAltB.Label, vm.GlanceHint);
                vm.ReportShortcut(custom, true);
                Layout("glance-custom", width: 345);
                Assert.Equal(custom, preferences.GlancePicker.SelectedValue);
                Assert.Null(keyChoice);
                int changed = 0;
                vm.GlanceSecondsChanged += _ => changed++;
                Assert.Equal("4", preferences.GlanceTime.Text);
                preferences.GlanceTime.SetCurrentValue(TextBox.TextProperty, "61");
                preferences.CommitGlanceTime();
                Assert.Equal("4", preferences.GlanceTime.Text);
                Assert.Equal(0, changed);
                vm.Message("");
                preferences.GlanceTime.SetCurrentValue(TextBox.TextProperty, "60");
                preferences.CommitGlanceTime();
                Assert.False(preferences.GlanceLonger.IsEnabled);
                Assert.Equal(60, vm.GlanceSeconds);
                preferences.GlanceShorter.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("59", preferences.GlanceTime.Text);
                vm.SetGlanceSeconds(1);
                Assert.False(preferences.GlanceShorter.IsEnabled);
                preferences.GlanceLonger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(4, changed);
                Assert.Equal("2", preferences.GlanceTime.Text);
                Request(preferences, "glance-preview");
                vm.SetGlanceSeconds(8);
                vm.ReportShortcut(new(GlanceShortcut.Ctrl | GlanceShortcut.Shift, 'K'), true);
                Layout("glance-personal");
                Assert.Equal("8", preferences.GlanceTime.Text);
                vm.ReportShortcut(GlanceShortcut.Disabled, true);
                Assert.Equal(GlanceShortcut.Disabled, preferences.GlancePicker.SelectedValue);
                Assert.DoesNotContain("按快捷键", vm.GlanceHint);
                vm.SetGlanceSeconds(GlanceDuration.Default);
                Assert.False(preferences.StartupSwitch.IsChecked);
                ToggleViaAutomation(preferences.StartupSwitch);
                Assert.Equal("startup-on", last.Action);
                vm.ReadStartup(() => true);
                Layout("startup-on");
                Assert.True(preferences.StartupSwitch.IsChecked);
                ToggleViaAutomation(preferences.StartupSwitch);
                Assert.Equal("startup-off", last.Action);
                vm.ReadStartup(() => throw new UnauthorizedAccessException());
                Assert.False(preferences.StartupSwitch.IsEnabled);
                vm.ReadStartup(() => false);
                vm.Message("");
                Assert.Equal(Visibility.Collapsed, preferences.TaskbarOptions.Visibility);
                preferences.TaskbarPicker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var picked = cards.Select((c, i) => c with { Options = c.Options with
                    { ShowOnTaskbar = i < 2, TaskbarColor = i == 0 ? 0x0EA5E9 : i == 1 ? 0xF36D47 : null } }).ToArray();
                vm.Display(picked, Now, false);
                Layout("settings-taskbar", width: 345);
                CheckTaskbarAppearance(preferences, vm);
                Assert.InRange(preferences.TaskbarRow.TranslatePoint(default, preferences.SettingsScroll).Y, 4, 8);
                var enabledRows = vm.TaskbarChoices.Where(r => r.ShowOnTaskbar).ToList();
                Assert.False(enabledRows[0].CanMoveEarlier);
                Assert.True(enabledRows[0].CanMoveLater);
                Assert.True(enabledRows[1].CanMoveEarlier);
                Assert.False(enabledRows[1].CanMoveLater);
                Assert.All(vm.TaskbarChoices.Skip(2), r => Assert.False(r.CanMoveEarlier || r.CanMoveLater));
                preferences.SettingsScroll.ScrollToVerticalOffset(preferences.ReminderDefaults.TranslatePoint(default,
                    preferences.SettingsSections).Y);
                preferences.DefaultLow.SetCurrentValue(TextBox.TextProperty, "8");
                Assert.False(vm.CanApplyTemplate);
                preferences.DefaultCritical.SetCurrentValue(TextBox.TextProperty, "5");
                Assert.Equal(new ReminderTemplate(8, 5), vm.ReadTemplate());
                Assert.True(vm.CanApplyTemplate);
                Request(preferences, "apply-reminders");
                Request(preferences, "test-reminder");
                vm.SetReminderDefaults(ReminderTemplate.Standard);
                vm.SetTestResult(false, PeriDock.Windows.Shell.NotificationBlock.User);
                Layout("new-device-reminders", width: 345);
                Assert.Contains("仅本地预览", vm.TestResult);
                Assert.False(vm.CanApplyTemplate);
                vm.SetTestResult(null);
                Layout("reminder-defaults", width: 345);
                Jump(preferences.Shortcuts, "备份维护");
                Layout("jump-backup", width: 345);
                Assert.InRange(preferences.BackupSection.TranslatePoint(default, preferences.SettingsScroll).Y, -1, 1);
                Jump(preferences.Shortcuts, "版本更新");
                Layout("jump-updates", width: 345);
                Assert.Equal(preferences.SettingsScroll.ScrollableHeight, preferences.SettingsScroll.VerticalOffset, 1);
                Jump(preferences.Shortcuts, "常用");
                Layout("jump-start", width: 345);
                Assert.Equal(0, preferences.SettingsScroll.VerticalOffset);
                vm.TaskbarEditor.Begin.Execute(null);
                vm.TaskbarEditor.Position = 460;
                vm.TaskbarEditor.Density = 2;
                Layout("taskbar-edit", width: 345);
                var placement = preferences.PlacementEditor;
                Assert.InRange(preferences.TaskbarRow.TranslatePoint(default, preferences.SettingsScroll).Y, 0, 8);
                Assert.InRange(placement.TranslatePoint(default, preferences.SettingsScroll).Y, 0,
                    preferences.SettingsScroll.ViewportHeight - placement.ActualHeight);
                Assert.Contains(Descendants<TextBlock>(preferences.TaskbarOptions), t => t.Text == "跟随主屏");
                Assert.Equal(460, vm.TaskbarEditor.Position);
                Assert.Equal(2, vm.TaskbarEditor.Density);
                vm.TaskbarEditor.Cancel.Execute(null);
                LayoutAt("short-locked", 1.5, 345, 340);
                vm.TaskbarEditor.Begin.Execute(null);
                LayoutAt("short-position", 1.5, 345, 340);
                Assert.InRange(placement.TranslatePoint(default, preferences.SettingsScroll).Y, 0,
                    preferences.SettingsScroll.ViewportHeight - placement.ActualHeight);
                vm.TaskbarEditor.Cancel.Execute(null);
                LayoutAt("tiny-locked", 1.5, 345, 285);
                vm.TaskbarEditor.Begin.Execute(null);
                LayoutAt("tiny-position", 1.5, 345, 285);
                var actions = preferences.PlacementActions;
                Assert.InRange(actions.TranslatePoint(default, preferences.SettingsScroll).Y, 0,
                    preferences.SettingsScroll.ViewportHeight - actions.ActualHeight);
                vm.TaskbarEditor.Cancel.Execute(null);
                Assert.Equal(1000, vm.TaskbarEditor.Position);
                preferences.SettingsScroll.ScrollToTop();
                Layout("taskbar-locked", width: 345);
                preferences.SampleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout("taskbar-sample", width: 345);
                Assert.Equal(2, preferences.SampleStrip.Tiles.Items.Count);
                vm.TaskbarEditor.KeepPosition = false;
                Assert.Single(preferences.SampleStrip.Tiles.Items.Cast<object>());
                vm.TaskbarEditor.KeepPosition = true;
                preferences.EnlargeSample.IsChecked = true;
                preferences.EnlargeSample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                LayoutAt("taskbar-sample-zoom", 2, 345, 570);
                Assert.InRange(preferences.SampleStrip.ActualWidth, 40, 160);
                preferences.NarrowSample.IsChecked = true;
                preferences.NarrowSample.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                LayoutAt("taskbar-sample-small", 1.25, 345, 570);
                Assert.InRange(preferences.SampleStrip.ActualWidth, 40, 86);
                preferences.SampleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                CheckTaskbarPalette(preferences, vm, picked);
                var choices = Descendants<CheckBox>(preferences.TaskbarOptions).Where(b => b.DataContext is DeviceRow).ToArray();
                var modes = new List<bool>();
                vm.TaskbarStyleChanged += modes.Add;
                Assert.True(preferences.TransparentTaskbar.IsChecked);
                ToggleViaAutomation(preferences.TransparentTaskbar);
                Assert.False(vm.TransparentTaskbar);
                ToggleViaAutomation(preferences.TransparentTaskbar);
                Assert.True(vm.TransparentTaskbar);
                Assert.Equal([false, true], modes);
                Assert.Equal(2, choices.Count(box => box.IsChecked == true));
                Assert.Equal("已选 2 台", vm.TaskbarLabel);
                foreach (var choice in choices)
                {
                    var option = Assert.IsType<DeviceRow>(choice.DataContext);
                    last = default;
                    ToggleViaAutomation(choice);
                    Assert.Equal((option.ShowOnTaskbar ? "taskbar-off" : "taskbar-on", option.Id), last);
                }
                preferences.TaskbarPicker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                vm.Display(cards, Now, false);
                Layout("settings-reset");
                Assert.Equal("选择设备", vm.TaskbarLabel);
                Assert.Equal(0, Assert.Single(Descendants<SettingsView>(root)).SettingsScroll.VerticalOffset);
                Request(root, "check-updates");
                var check = Descendants<Button>(root).Single(b => b.CommandParameter as string == "check-updates");
                Assert.Equal(Visibility.Visible, check.Visibility);
                var automatic = Descendants<CheckBox>(root).Single(b => b.CommandParameter as string == "auto-updates");
                Assert.Equal("启动时自动检查更新", automatic.Content);
                Assert.True(automatic.IsChecked);
                automatic.SetCurrentValue(CheckBox.IsCheckedProperty, false);
                Assert.False(vm.Updates.CheckOnStartup);
                automatic.SetCurrentValue(CheckBox.IsCheckedProperty, true);
                Assert.Empty(Descendants<DeviceDetails>(root));
                var picker = Assert.Single(Descendants<ListBox>(root));
                Assert.Equal(6, picker.Items.Count);
                Assert.Same(vm.Theme, picker.SelectedItem);
                Assert.Equal(Enum.GetValues<ColorTheme>(), PanelViewModel.Themes.Select(p => p.Id));
                foreach (var choice in PanelViewModel.Themes)
                {
                    picker.SetCurrentValue(ListBox.SelectedItemProperty, choice);
                    Layout("settings-" + choice.Id);
                    Assert.Same(choice, vm.Theme);
                    Assert.Same(window.FindResource("CanvasBrush"), window.PanelSurface.Background);
                    Assert.Same(window.FindResource("Ink"), window.Foreground);
                    var choiceItem = (ListBoxItem)picker.ItemContainerGenerator.ContainerFromItem(choice);
                    Assert.True(choiceItem.IsSelected && choiceItem.ActualWidth > 70);
                    Assert.Equal(Visibility.Visible, ((FrameworkElement)choiceItem.Template.FindName("Tick", choiceItem)).Visibility);
                }
                vm.Theme = ThemePalette.For(ColorTheme.Graphite);
                Assert.True(vm.Updates.CheckAsync(new TestReleases(new PeriDock.Application.Updates.ReleaseInfo(
                    "v0.4.0", false, false)), true).IsCompletedSuccessfully);
                Layout("settings-narrow", width: 345);
                Assert.Single(Descendants<SettingsView>(root)).SettingsScroll.ScrollToEnd();
                Layout("settings-updates-narrow", width: 345);
                Assert.Single(Descendants<SettingsView>(root)).SettingsScroll.ScrollToHome();
                Assert.Same(vm.Theme, picker.SelectedItem);
                Layout("settings-dark");
                var settings = Assert.Single(Descendants<SettingsView>(root));
                Assert.True(settings.AutomaticReadingSwitch.IsChecked);
                last = default;
                ToggleViaAutomation(settings.AutomaticReadingSwitch);
                Assert.Equal("auto-reading-off", last.Action);
                vm.SetAutomaticReading(false, writable: true);
                settings.SettingsScroll.ScrollToVerticalOffset(settings.DevicesSection.TranslatePoint(
                    new Point(), settings.SettingsSections).Y);
                Layout("automatic-reading-off", width: 345);
                Assert.InRange(settings.AutomaticReadingSwitch.TranslatePoint(new Point(), settings.SettingsScroll).Y,
                    0, settings.SettingsScroll.ActualHeight - settings.AutomaticReadingSwitch.ActualHeight);
                Assert.False(settings.AutomaticReadingSwitch.IsChecked);
                Assert.True(settings.AutomaticReadingSwitch.ActualWidth <= settings.DevicesSection.ActualWidth);
                ToggleViaAutomation(settings.AutomaticReadingSwitch);
                Assert.Equal("auto-reading-on", last.Action);
                vm.SetAutomaticReading(true, writable: true);
                Assert.False(settings.GamepadsSwitch.IsChecked);
                last = default;
                ToggleViaAutomation(settings.GamepadsSwitch);
                Assert.Equal("gamepads", last.Action);
                vm.SetGamepads(true);
                settings.SettingsScroll.ScrollToVerticalOffset(settings.DevicesSection.TranslatePoint(
                    new Point(), settings.SettingsSections).Y);
                Layout("gamepads-on", width: 345);
                Assert.True(settings.GamepadsSwitch.IsChecked);
                Assert.True(settings.GamepadsSwitch.ActualWidth <= settings.DevicesSection.ActualWidth);
                ToggleViaAutomation(settings.GamepadsSwitch);
                vm.SetGamepads(false);
                vm.SetHistory(null, false, 7);
                vm.HistoryFilePending = true;
                Layout("history-cleanup", width: 345);
                var cleanup = Descendants<Button>(settings).Single(b => b.CommandParameter as string == "history-cleanup");
                Assert.True(cleanup.IsEnabled);
                Request(settings, "history-cleanup");
                vm.HistoryBusy = true;
                Assert.False(cleanup.IsEnabled);
                vm.HistoryFilePending = false;
                vm.HistoryBusy = false;
                vm.SetHistory(history, true, 7);
                settings.SettingsScroll.ScrollToHome();
                var historyToggle = Descendants<CheckBox>(settings).Single(b => b.CommandParameter as string == "history");
                Assert.True(historyToggle.IsChecked);
                last = default;
                ToggleViaAutomation(historyToggle);
                Assert.Equal("history", last.Action);
                Assert.False(vm.ConfirmHistoryChange(false, 7, _ => false));
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Assert.True(historyToggle.IsChecked);
                Assert.True(vm.HistoryEnabled && vm.AllowWeek);
                Request(settings, "retain-month");
                vm.SetHistory(history, true, 30);
                Layout("history-retention");
                var monthChoice = Descendants<Button>(settings).Single(b => b.CommandParameter as string == "retain-month");
                Assert.Equal(FontWeights.SemiBold, monthChoice.FontWeight);
                Request(settings, "retain-week");
                Assert.False(vm.ConfirmHistoryChange(true, 7, _ => false));
                Assert.Equal(30, vm.RetentionDays);
                vm.SetHistory(history, true, 7);
                Assert.NotEqual(FontWeights.SemiBold, monthChoice.FontWeight);
                Request(settings, "retain-day");
                Request(settings, "history-pause");
                Request(settings, "backup-export");
                Request(settings, "backup-read");
                var example = new Preferences
                {
                    Theme = ColorTheme.Iris, Reminders = new(35, 15), Devices = { ["matched"] = new(Hidden: true) }
                };
                var serialized = PeriDock.Application.Storage.SettingsBackup.Export(example);
                vm.RestorePreview = PeriDock.Application.Storage.SettingsBackup.Parse(
                    System.Text.Encoding.UTF8.GetBytes(serialized)).Preview(new(), ["matched"]);
                Layout("backup-open", 2, 345);
                Layout("backup", 2, 345);
                var summary = Descendants<TextBlock>(settings.RestorePanel).Single(b => b.Text == vm.RestoreSummary);
                Assert.Contains("默认低电 35%，紧急 15%", summary.Text);
                Assert.True(summary.ActualHeight >= summary.LineHeight * vm.RestoreSummary.Split('\n').Length - 1,
                    $"Backup summary clipped to {summary.ActualHeight} at width {summary.ActualWidth}.");
                var confirmRestore = Descendants<Button>(settings.RestorePanel).Single(b => b.CommandParameter as string == "backup-apply");
                var summaryBottom = summary.TranslatePoint(new Point(0, summary.ActualHeight), settings.RestorePanel).Y;
                Assert.True(summaryBottom <= confirmRestore.TranslatePoint(default, settings.RestorePanel).Y,
                    "The restore action must follow the last line of the preview.");
                static void CheckPreview(ScrollViewer viewer, FrameworkElement panel, SectionStrip strip, string tab)
                {
                    var y = panel.TranslatePoint(default, viewer).Y;
                    Assert.InRange(y, -1, viewer.ViewportHeight - panel.ActualHeight + 1);
                    Assert.Equal(tab, strip.Children.OfType<RadioButton>().Single(b => b.IsChecked == true).Content);
                }
                CheckPreview(settings.SettingsScroll, settings.RestorePanel, settings.Shortcuts, "备份维护");
                var backupTop = settings.BackupSection.TranslatePoint(default, settings.SettingsSections).Y;
                settings.SettingsScroll.ScrollToVerticalOffset(backupTop - 24);
                Layout("backup-offset", width: 345);
                Assert.Equal("备份维护", settings.Shortcuts.Children.OfType<RadioButton>().Single(b => b.IsChecked == true).Content);
                settings.SettingsScroll.ScrollToTop();
                Layout("backup-scroll", width: 345);
                Assert.Equal(0, settings.SettingsScroll.VerticalOffset);
                Assert.Contains(Descendants<TextBlock>(settings.BackupSection), b => b.Text.Contains("匹配 1 台", StringComparison.Ordinal));
                Request(settings, "backup-apply");
                Request(settings, "backup-cancel");
                vm.RestorePreview = null;
                Layout("backup-close");
                var savedGroup = new Preferences
                {
                    Groups = { ["test.1.-.-"] = "group", ["test.2.-.-"] = "group", ["test.3.-.-"] = "group" },
                    Devices = { ["group"] = new("三模键盘", DriverUrl: "https://example.org") }
                };
                var point = PeriDock.Application.Storage.LocalRestore.Capture(savedGroup, Now);
                vm.ReviewPoint(PeriDock.Application.Storage.LocalRestore.Preview(point, new()));
                Layout("restore-point-open", width: 345);
                Layout("restore-point", width: 345);
                Assert.Contains("三模键盘  ·  蓝牙 / 2.4G / 有线", vm.LocalSummary);
                var confirmLocal = Descendants<Button>(settings.LocalPanel).Single(b => b.CommandParameter as string == "point-confirm");
                var localText = Descendants<TextBlock>(settings.LocalPanel).Single(b => b.Text == vm.LocalSummary);
                double textY = localText.TranslatePoint(default, settings.LocalPanel).Y;
                double buttonY = confirmLocal.TranslatePoint(default, settings.LocalPanel).Y;
                Assert.True(textY + localText.ActualHeight <= buttonY &&
                    localText.ActualHeight >= vm.LocalSummary!.Split('\n').Length * 20 - 1 &&
                    buttonY + confirmLocal.ActualHeight <= settings.LocalPanel.ActualHeight,
                    $"text at {textY} with {localText.ActualHeight}, desired {localText.DesiredSize}, " +
                    $"button at {buttonY}, panel {settings.LocalPanel.ActualHeight}.");
                CheckPreview(settings.SettingsScroll, settings.LocalPanel, settings.Shortcuts, "备份维护");
                Request(settings, "point-confirm");
                vm.ReviewPoint();
                Layout("restore-create", width: 345);
                Assert.Equal("确认创建", confirmLocal.Content);
                Assert.Contains("替换上一次创建的恢复点", settings.LocalText.Text);
                vm.DismissPoint();
                Request(settings, "old-list");
                CheckOldPanel(oldConnections, vm, settings, Layout);
                Request(settings, "guide");
                Request(settings, "data-folder");
                Request(settings, "releases");
                Request(settings, "diagnostic");
                vm.SetDiagnostic(DiagnosticReport.Create(cards, new(10, 0, 19045),
                    Failure.None, Failure.None, Now));
                Assert.Contains(Descendants<TextBlock>(settings), block =>
                    block.Text.Contains(AppVersion.Current, StringComparison.Ordinal));
                var scroll = (ScrollViewer)settings.FindName("SettingsScroll");
                var preview = Assert.Single(Descendants<TextBox>(settings.DiagnosticPanel));
                Layout("diagnostic-open");
                Layout("diagnostic");
                CheckPreview(scroll, settings.DiagnosticPanel, settings.Shortcuts, "备份维护");
                Assert.True(preview.IsReadOnly);
                Request(settings, "clear-preview");
                Request(settings, "all");
                vm.Navigate(manage: true);
                Layout("manage");
                ExecuteBoundCommand(Pencil(offline.Id));
                Layout("rename-offline");
                Assert.Equal(offline.Title, Assert.Single(Descendants<TextBox>(window.DeviceList)).Text);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.True(vm.Manage && vm.Home);
                Assert.Empty(Descendants<SettingsView>(root));
                Assert.False(vm.PreviewVisible);
                Request(root, "manage");
                vm.Navigate(manage: false);
                foreach (var choice in PanelViewModel.Themes)
                {
                    vm.Theme = choice;
                    Layout("home-" + choice.Id);
                    var viewport = window.DeviceScroll;
                    var lastHeader = Descendants<System.Windows.Controls.Primitives.ToggleButton>(window.DeviceList)
                        .Last(t => t.DataContext is DeviceSection);
                    var end = lastHeader.TranslatePoint(new Point(0, lastHeader.ActualHeight), window.DeviceList).Y;
                    Assert.True(end <= window.DeviceList.ActualHeight + 1 && end <= viewport.ExtentHeight + 1,
                        $"Last group ends at {end}, list height {window.DeviceList.ActualHeight}, scroll range {viewport.ExtentHeight}");
                    // A different Windows font or display scale may need actual scrolling.
                    if (end <= viewport.ViewportHeight) Assert.Equal(0, viewport.ScrollableHeight);
                    var label = Assert.Single(Descendants<TextBlock>(window.LowestButton));
                    Assert.Equal("最低 16%", label.Text);
                    Assert.True(window.LowestButton.ActualWidth >= label.ActualWidth + 12 && label.ActualWidth > 0,
                        $"button {window.LowestButton.ActualWidth}, text {label.ActualWidth}, desired {label.DesiredSize}");
                    var rowButton = Descendants<Button>(root).Single(b => b.CommandParameter == vm.Rows[0]);
                    Assert.Same(window.FindResource("Surface"), rowButton.Background);
                }
                vm.Theme = ThemePalette.For(ColorTheme.Graphite);
                vm.Open(cards[0].Id);
                Layout("detail-dark");
                Layout("detail-dark-stable");
                Assert.Equal(0, Assert.Single(Descendants<DeviceDetails>(root)).DetailsScroll.VerticalOffset);
                vm.InspectDevice = true;
                vm.ProblemIndex = 2;
                vm.SetDiagnostic("{ \"problem\": \"Accuracy\" }");
                Assert.True(vm.PreviewVisible);
                Layout("single-diagnostic-open");
                Layout("single-diagnostic");
                var inspect = Assert.Single(Descendants<DeviceDetails>(root));
                CheckPreview(inspect.DetailsScroll, inspect.DiagnosticPanel, inspect.Shortcuts, "诊断");
                vm.IncludeHardware = true;
                Assert.False(vm.PreviewVisible);
                vm.InspectDevice = false;
                var chargeChoice = Assert.Single(Descendants<ComboBox>(root), box => box.Name == "ChargeTarget");
                chargeChoice.SetCurrentValue(ComboBox.SelectedIndexProperty, 2);
                Assert.True(vm.TryEdit(out var chargeEdit));
                Assert.Equal(90, chargeEdit.ChargeTarget);
                var dropDown = Assert.Single(Descendants<ComboBox>(root), box => box.Name == "MergeTarget");
                dropDown.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
                Assert.Equal(vm.Others[0].Id, vm.MergeId);
                ((ScrollViewer)Assert.Single(Descendants<DeviceDetails>(root)).FindName("DetailsScroll")).ScrollToEnd();
                Layout("detail-dark-end");

                // The two modes can appear in separate sessions. An archived choice must survive
                // the receiver reappearing while the user is still in the connection picker.
                var cableView = cards[0].Active with
                {
                    Device = cards[0].Device with { Key = new("cable", LinkKind.Cable), Name = "有线测试鼠标" }
                };
                var cable = new DeviceCard(cableView.Device.Id, cableView.Device.Name, new(), cableView, [cableView], false);
                var receiver = cards[0] with { Title = "测试鼠标 · 无线接收器" };
                CheckUsbDiagnosis(vm, root, Layout);
                CheckIconPicker(vm, root, Layout);
                vm.Navigate();
                vm.Display([cable], Now, false, [receiver]);
                vm.Open(cable.Id);
                Layout("binding-initial", width: 345);
                var bindings = Assert.Single(Descendants<DeviceDetails>(root));
                var bindButton = Assert.Single(Descendants<Button>(bindings), b => b.CommandParameter as string == "merge");
                Assert.False(bindButton.IsEnabled);
                Assert.Equal(-1, bindings.MergeTarget.SelectedIndex);
                bindings.MergeTarget.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
                bindings.DetailsScroll.ScrollToEnd();
                Layout("binding-selected", width: 345);
                Assert.True(bindButton.IsEnabled && vm.UseOtherSettings);
                Assert.True(bindings.KeepOther.IsChecked);
                bindings.KeepCurrent.SetCurrentValue(RadioButton.IsCheckedProperty, true);
                Assert.True(vm.UseCurrentSettings);
                Assert.False(bindings.KeepOther.IsChecked);
                Assert.Equal(cable.Id, vm.PrepareBinding(cable)?.Primary);
                bindings.KeepOther.SetCurrentValue(RadioButton.IsCheckedProperty, true);
                Assert.False(bindings.KeepCurrent.IsChecked);
                Assert.Equal(receiver.Id, vm.PrepareBinding(cable)?.Primary);
                Assert.Equal(receiver.Id, vm.MergeId);
                Assert.Contains(Descendants<TextBlock>(bindings.MergeTarget), t => t.Text == "2.4G" && t.ActualWidth > 0);
                Assert.Contains(Descendants<TextBlock>(bindings.MergeTarget), t => t.Text.Contains("未连接 · 历史记录", StringComparison.Ordinal));
                Request(bindings, "merge", cable.Id);
                vm.Display([cable, receiver], Now, false);
                Layout("binding-reconnected", width: 345);
                Assert.Equal(receiver.Id, bindings.MergeTarget.SelectedValue);
                Assert.Equal(receiver.Id, vm.MergeId);
                Assert.Contains(Descendants<TextBlock>(bindings.MergeTarget), t => t.Text == "已连接");
                CheckBindingGuard(vm, root, bindings, bindButton, cable, receiver, Layout);
                vm.OfferUndo(cable.Id);
                LayoutAt("binding-undo", 1, 345, 560);
                Assert.Equal(Visibility.Visible, window.UndoBindingBar.Visibility);
                Assert.True(window.UndoBindingBar.ActualHeight >= 32);
                var undo = Assert.Single(Descendants<Button>(root), b => b.CommandParameter as string == "undo-binding");
                Assert.True(undo.ActualWidth > 30);
                Assert.Equal("撤销绑定", undo.Content);
                vm.OfferUndo(null);
                vm.Working(false);
                vm.Display([cable, receiver], Now, false);
                vm.Open(cable.Id);
                vm.ToggleConnectionCheck();
                vm.Display([cable, receiver], Now, false, usbMatches: new HashSet<string> { receiver.Id });
                Assert.Null(vm.MergeId);
                vm.MergeId = receiver.Id;
                Layout("binding-lookup", width: 345);
                var identified = Assert.Single(Descendants<DeviceDetails>(root));
                identified.DetailsScroll.ScrollToVerticalOffset(identified.MergeTarget.TranslatePoint(default,
                    identified.DetailSections).Y - 126);
                Layout("binding-identified", width: 345);
                Assert.Contains(Descendants<TextBlock>(identified.MergeTarget), t =>
                    t.Text.Contains("刚插入", StringComparison.Ordinal) && t.ActualHeight > 10);

                // Add a third connection from saved records, then detach an unplugged mode
                // without affecting the other two. The unsupported receiver has no live level.
                vm.Navigate();
                var pair = KeyboardModes.Card(Now, includeRadio: false, radioPresent: false);
                var third = KeyboardModes.RememberedRadio();
                vm.Display([pair], Now, false, [third]);
                vm.Open(pair.Id);
                Layout("modes-pair", width: 345);
                var boundDetails = Assert.Single(Descendants<DeviceDetails>(root));
                boundDetails.MergeTarget.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
                boundDetails.DetailsScroll.ScrollToEnd();
                Layout("modes-add-third", width: 345);
                Assert.Equal("继续添加", Assert.Single(Descendants<Button>(boundDetails),
                    b => b.CommandParameter as string == "merge").Content);
                Request(boundDetails, "merge", pair.Id);
                Assert.Equal(third.Id, vm.PrepareBinding(pair)?.Secondary);
                var triple = KeyboardModes.Card(Now, includeRadio: true, radioPresent: true);
                vm.Display([triple, cards[0]], Now, false);
                Layout("modes-loaded", width: 345);
                Jump(boundDetails.Shortcuts, "显示");
                Layout("modes-display", width: 345);
                Assert.InRange(boundDetails.IconPicker.TranslatePoint(default, boundDetails.DetailsScroll).Y,
                    0, boundDetails.DetailsScroll.ViewportHeight - 30);
                Assert.InRange(boundDetails.AliasEditor.TranslatePoint(default, boundDetails.DetailsScroll).Y,
                    0, boundDetails.DetailsScroll.ViewportHeight - 30);
                boundDetails.DetailsScroll.ScrollToEnd();
                Layout("modes-connected", width: 345);
                Assert.InRange(boundDetails.BoundModeList.TranslatePoint(default, boundDetails.DetailsScroll).Y,
                    0, boundDetails.DetailsScroll.ViewportHeight - boundDetails.BoundModeList.ActualHeight);
                Assert.Null(vm.MergeId);
                Assert.Equal(3, boundDetails.BoundModeList.Items.Count);
                var modeLabels = Descendants<TextBlock>(boundDetails.BoundModeList).ToArray();
                foreach (string text in ModeLabels)
                    Assert.Contains(modeLabels, t => t.Text == text && t.ActualWidth > 0 && t.ActualHeight > 0);
                var removeCable = Assert.Single(Descendants<Button>(boundDetails.BoundModeList),
                    b => b.CommandParameter is BoundModeRow { Name: "有线" });
                Assert.True(removeCable.Visibility == Visibility.Visible && removeCable.ActualWidth > 0);
                ExecuteBoundCommand(removeCable);
                Assert.Equal(("detach", KeyboardModes.Cable.Id), last);
                Request(boundDetails, "split", pair.Id);
                vm.Theme = ThemePalette.For(ColorTheme.Chestnut);
                vm.Display([KeyboardModes.Card(Now, includeRadio: true, radioPresent: true, reading: false)], Now, false);
                boundDetails.DetailsScroll.ScrollToEnd();
                Layout("modes-no-reading", 1.5);
                Assert.DoesNotContain(Descendants<TextBlock>(boundDetails.BoundModeList),
                    t => t.Text == "当前使用" || t.Text.Contains('%'));
                Assert.False(vm.CanMerge);
                Assert.Empty(boundDetails.MergeTarget.Items);
                vm.Display([KeyboardModes.WiredOnly()], Now, false);
                boundDetails.DetailsScroll.ScrollToEnd();
                Layout("modes-wired-details", 1.5, 345);
                Assert.Contains(Descendants<TextBlock>(boundDetails.BoundModeList),
                    t => t.Text == "已连接 · 电量不可用");
                vm.Navigate();
                Layout("modes-wired-home", 1.5, 345);
                var wiredCaption = Assert.Single(Descendants<TextBlock>(window.DeviceList),
                    t => t.Name == "ReadingTime" && t.Text == "有线 · 已连接 · 电量不可用");
                AssertUnclippedCaption(wiredCaption);
                CheckNode75Guide(vm, root, Layout);
                vm.Theme = ThemePalette.For(ColorTheme.Graphite);
                vm.Navigate(manage: true);
                vm.Display(cards, Now, false);
                Layout("return-after-diagnostic");
                vm.Navigate(settings: true);
                Layout("after-diagnostic-settings");
                Layout("after-diagnostic-stable");
                Assert.Equal(0, Assert.Single(Descendants<SettingsView>(root)).SettingsScroll.VerticalOffset);
                Assert.False(window.TryHandleShortcut(ModifierKeys.Control, Key.M));
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.True(vm.Home && vm.Manage);
                vm.Open(cards[0].Id);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.True(vm.Home && vm.Manage);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.True(vm.Home && !vm.Manage);
                Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
                Assert.False(window.IsVisible);
                var idleModel = new PanelViewModel();
                var idleClock = new FakeTimeProvider(Now);
                var idleWindow = new MainWindow(idleModel, idleClock);
                idleModel.Display(cards, Now, false);
                idleWindow.Dismiss();
                Assert.False(idleWindow.CanReopen);
                idleClock.Advance(TimeSpan.FromSeconds(89));
                Assert.False(idleWindow.RetireIfIdle());
                idleModel.Open(cards[0].Id);
                idleModel.Alias = "临时别名";
                idleClock.Advance(TimeSpan.FromSeconds(1));
                Assert.False(idleWindow.RetireIfIdle());
                Assert.Equal("临时别名", idleModel.Alias);
                idleModel.Navigate();
                Assert.True(idleWindow.RetireIfIdle());
                RenderShowcase(vm, root, earbuds, Layout);
                RenderEarbudPreview(vm, root, Layout);
                Enter("closing panel");
                window.AllowClose = true;
                window.Close();
                if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_WINDOW") == "1")
                {
                    CheckOpenPickerWheel();
                    CheckNativePopup();
                }
                Enter("application shutdown");
                app.Shutdown();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        // Software rendering hundreds of views under x64 emulation may exceed one
        // interval. A stalled stage must still fail, even on an emulated runner.
        var previous = "starting STA";
        for (var interval = 1; !thread.Join(TimeSpan.FromSeconds(25)); interval++)
        {
            var current = Volatile.Read(ref checkpoint);
            Assert.True(current != previous && interval < 4,
                $"WPF checks still running after {interval * 25}s. Last stages: {previous} → {current}.");
            previous = current;
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
