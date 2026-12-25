using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    // Optional documentation renders. There is no demo mode or sample source in the app.
    private static void RenderShowcase(PanelViewModel vm, FrameworkElement root, DeviceCard headset,
        Action<string, double, int> layout)
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER"))) return;
        var fixtures = Fixture();
        var mouse = fixtures.Single(c => c.Device.Kind == DeviceKind.Mouse) with
        {
            Title = "办公鼠标", Pinned = true,
            Options = new(Alias: "办公鼠标", DriverUrl: "https://example.org/mouse", ShowOnTaskbar: true,
                TaskbarColor: 0x0EA5E9, ChargeTarget: 90)
        };
        var keyboard = fixtures.Single(c => c.Device.Kind == DeviceKind.Keyboard) with { Title = "机械键盘" };
        var earbuds = headset with { Options = new(ShowOnTaskbar: true, TaskbarColor: 0xA060DB) };
        var book = new BatteryHistory(null, Now);
        for (int i = 0; i <= 48; i++)
        {
            var time = Now.AddMinutes((i - 48) * 30);
            if (i is 29 or 30 or 31) { book.Observe([], time); continue; }
            var telemetry = new Telemetry();
            bool charging = i is >= 13 and <= 20;
            int level = i switch { <= 12 => 80 - i * 3, <= 20 => 44 + (i - 12) * 6, <= 28 => 92 - (i - 20), _ => 82 - (i - 32) * 2 };
            telemetry.Apply(Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid,
                time, time, charging ? ChargeState.Charging : ChargeState.Discharging)), time);
            var channel = telemetry.View(mouse.Device, false, time);
            mouse = mouse with { Active = channel, Channels = [channel] };
            book.Observe([mouse], time);
        }
        vm.Navigate(manage: false);
        vm.Working(false);
        vm.SetHistory(book, true, 30);
        vm.HistoryRangeIndex = 0;
        vm.Display([earbuds, mouse, keyboard], Now, false);
        foreach (var section in vm.Sections) section.Expanded = section.Group != PanelGroup.Hidden;
        void Capture(string name, ColorTheme theme)
        {
            vm.Theme = ThemePalette.For(theme);
            layout("showcase-" + name, 2, 430);
        }
        Capture("home", ColorTheme.Chestnut);
        vm.Navigate(manage: true);
        Capture("manage", ColorTheme.Ocean);
        vm.Open(mouse.Id);
        Capture("history", ColorTheme.Jade);
        var details = Assert.Single(Descendants<DeviceDetails>(root));
        Assert.Equal(0, details.DetailsScroll.VerticalOffset);
        Assert.False(vm.HasDraft);
        Assert.Equal("50%", vm.Chart!.CurrentLabel);
        details.Plot.InspectAt(details.Plot.ActualWidth * 0.82);
        layout("showcase-sample", 2, 430);
        Assert.Equal(0, details.DetailsScroll.VerticalOffset);
        details.DetailsScroll.ScrollToVerticalOffset(details.ReminderSection.TranslatePoint(default, details.DetailSections).Y);
        Capture("reminders", ColorTheme.Rose);
        vm.Navigate(settings: true);
        vm.ReadStartup(() => false);
        Capture("settings", ColorTheme.Graphite);
        var settings = Assert.Single(Descendants<SettingsView>(root));
        Assert.Equal(0, settings.SettingsScroll.VerticalOffset);
        vm.SetTaskbarStatus("正在任务栏显示 2 台，仅显示有效电量。");
        settings.TaskbarPicker.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        vm.Theme = ThemePalette.For(ColorTheme.Iris);
        // A detached visual has no presentation source to remeasure its ancestors on expansion.
        layout("taskbar-expanding", 1, 345);
        Capture("taskbar", ColorTheme.Iris);
        var rows = Descendants<TaskbarColorPicker>(settings.TaskbarOptions).ToList();
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.InRange(row.TranslatePoint(default, settings.SettingsScroll).Y,
            0, settings.SettingsScroll.ViewportHeight - row.ActualHeight));
        Assert.True(settings.ThemePicker.TranslatePoint(default, settings.DevicesSection).Y < -60);
    }
}
