using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class DesktopTests
{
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
                Assert.Contains(uri.Host, new[] { "hub.atk.pro", "www.lamzu.net", "drive.nuphy.io", "consumer.huawei.com" });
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
        Assert.Contains(vm.Rows, row => !row.Online && row.Value == "--" && row.Detail.Contains("缓存"));
    }

    [Fact]
    public void WpfRendersEachPageAndRespondsToCommandsOnSta()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/PeriDock;component/Theme.xaml")
                });
                var vm = new PanelViewModel();
                vm.Working(false);
                var window = new MainWindow(vm);
                var root = (FrameworkElement)window.Content;
                void Layout(string scenario, double scale = 1)
                {
                    root.Measure(new Size(430, 570));
                    root.Arrange(new Rect(0, 0, 430, 570));
                    root.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    root.UpdateLayout();
                    Assert.True(root.ActualWidth >= 390);
                    var bitmap = new RenderTargetBitmap((int)(430 * scale), (int)(570 * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bitmap.Render(root);
                    if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER") is not { Length: > 0 } dir) return;
                    Directory.CreateDirectory(dir);
                    using var file = File.Create(Path.Combine(dir, "simulated-" + scenario + ".png"));
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    encoder.Save(file);
                }
                Layout("empty");
                var cards = Fixture();
                vm.Display(cards, Now, false);
                Layout("home");
                Layout("home-150", 1.5);
                vm.SelectDevice.Execute(vm.Rows.First());
                Layout("details");
                Assert.True(vm.Details);
                vm.Navigate(settings: true);
                Layout("settings");
                vm.Navigate(manage: true);
                Layout("manage");
                window.AllowClose = true;
                window.Close();
                app.Shutdown();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)));
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
