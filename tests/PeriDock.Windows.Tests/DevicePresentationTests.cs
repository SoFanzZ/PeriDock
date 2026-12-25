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
        vm.Requested += (action, id) => last = (action, id);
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
        Assert.Equal(("driver", b.Id), last);
        vm.OpenDriver.Execute(a.Id);
        Assert.Equal(("driver", a.Id), last);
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

    [Fact]
    public async Task WebDriverHandsOffOnlyItsBusAndRollsBackOnlyItsOwnFailure()
    {
        var actions = new List<string>();
        var card = Card();
        bool fail = false;
        var launcher = new DriverLauncher(bus => { actions.Add("release:" + bus); return Task.FromResult(true); },
            bus => actions.Add("restore:" + bus), url =>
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
    public async Task PendingHandoffRejectsDoubleClicksAndDoesNotOpenOnTimeout()
    {
        var wait = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int restored = 0;
        var launcher = new DriverLauncher(_ => wait.Task, _ => restored++, _ => Assert.Fail("Unexpected browser"));
        var first = launcher.OpenAsync(Card(), Address, () => true);
        Assert.Contains("正在打开", await launcher.OpenAsync(Card(), Address, () => true));
        wait.SetResult(false);
        Assert.Contains("尚未释放", await first);
        Assert.Equal(1, restored);
    }
}
