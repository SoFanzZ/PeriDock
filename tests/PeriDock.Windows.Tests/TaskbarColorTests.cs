using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

// These checks share the WPF application's STA and theme resources with the panel tests.
public sealed partial class DesktopTests
{
    private static void CheckTaskbarPalette(SettingsView settings, PanelViewModel vm, DeviceCard[] cards)
    {
        var pickers = Descendants<TaskbarColorPicker>(settings.TaskbarOptions).ToArray();
        Assert.Equal(vm.TaskbarChoices.Count, pickers.Length);
        var picker = Assert.Single(pickers, p => ((DeviceRow)p.DataContext).Id == cards[0].Id);
        var row = (DeviceRow)picker.DataContext;
        Assert.Equal(0x0EA5E9, row.TaskbarColor);
        Assert.True(row.ShowOnTaskbar);
        Assert.Equal("#0EA5E9", picker.CurrentLabel.Text);
        picker.PreparePalette();
        picker.PreparePalette();
        var buttons = picker.Presets.Children.OfType<Button>().ToArray();
        Assert.Equal(8, buttons.Length);
        Assert.Equal(8, buttons.Select(b => b.Tag).Distinct().Count());
        Assert.Same(buttons[0].Background, buttons[0].BorderBrush);
        var panel = picker.PalettePanel;
        panel.Measure(new Size(256, 200));
        panel.Arrange(new Rect(panel.DesiredSize));
        panel.UpdateLayout();
        Render(panel, "palette", 256, (int)Math.Ceiling(panel.ActualHeight), 2);

        List<(string Id, int? Color)> requests = [];
        void Capture(string id, int? color) => requests.Add((id, color));
        vm.TaskbarColorChanged += Capture;
        try
        {
            buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            picker.ChooseCustom(_ => null);
            row.TaskbarColor = -1;
            row.TaskbarColor = 0x1000000;
            Assert.Empty(requests);
            buttons[2].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal((row.Id, (int?)buttons[2].Tag), Assert.Single(requests));
            picker.ChooseCustom(previous =>
            {
                Assert.Equal(TaskbarInk.FromRgb(0x0EA5E9), previous);
                return 0xA12FEA;
            });
            Assert.Equal((row.Id, (int?)0xA12FEA), requests[1]);
            var edited = cards[0] with { Options = cards[0].Options with { TaskbarColor = 0xA12FEA } };
            vm.Display([edited, .. cards.Skip(1)], Now, false);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal("#A12FEA", picker.CurrentLabel.Text);
            Assert.Equal(0xF36D47, vm.TaskbarChoices.Single(r => r.Id == cards[1].Id).TaskbarColor);
            picker.ResetColor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal((row.Id, (int?)null), requests[2]);
            vm.Display([edited with { Options = edited.Options with { TaskbarColor = null } }, .. cards.Skip(1)], Now, false);
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal("自动", picker.CurrentLabel.Text);
            Assert.True(row.ShowOnTaskbar);
            var detached = new TaskbarColorPicker { DataContext = row };
            detached.ChooseCustom(_ => { detached.DataContext = null; return 0xAABBCC; });
            Assert.Equal(3, requests.Count);
        }
        finally
        {
            vm.TaskbarColorChanged -= Capture;
            vm.Display(cards, Now, false);
        }
    }

    private static void CheckColoredMeters()
    {
        TaskbarDevice[] devices =
        [
            new("1", "A9", DeviceKind.Mouse, 80, ChargeState.Discharging, false, false, LinkKind.Receiver, 0xF89141),
            new("2", "G70", DeviceKind.Mouse, 13, ChargeState.Charging, true, false, LinkKind.Receiver, 0x08BCFF),
            new("3", "键盘", DeviceKind.Keyboard, 52, ChargeState.Unknown, false, false, LinkKind.BluetoothLE, 0x44C986),
            new("4", "Air", DeviceKind.Headset, 100, ChargeState.Full, false, false, LinkKind.Bluetooth, 0xC38FFF),
            new("5", "Pro", DeviceKind.Headset, 0, ChargeState.Discharging, true, true, LinkKind.Bluetooth, 0xFF709F)
        ];
        var palette = ThemePalette.For(ColorTheme.Graphite);
        var strip = new TaskbarStrip();
        var board = new Border { Child = strip, Padding = new Thickness(8, 6, 8, 6) };
        foreach (bool compact in new[] { false, true })
        {
            int width = devices.Length * (compact ? TaskbarLayout.CompactWidth : TaskbarLayout.TileWidth);
            var layout = TaskbarLayout.Fit(new(0, 0, width, compact ? 28 : 40), 96, devices.Length)!.Value;
            strip.Display(devices, layout, palette);
            var tiles = strip.Tiles.ItemsSource;
            foreach (int background in new[] { 0xEFF1F4, 0x232531, 0x694595 })
            {
                board.Background = new SolidColorBrush(TaskbarInk.FromRgb(background));
                strip.ApplyStyle(palette, TaskbarInk.ForBackground(background));
                var size = new Size(width + 16, layout.Bounds.Height + 12);
                board.Measure(size);
                board.Arrange(new Rect(size));
                board.UpdateLayout();
                Assert.Same(tiles, strip.Tiles.ItemsSource);
                var fills = Descendants<Border>(strip).Where(b => b.Name == "MeterFill").ToArray();
                var glyphs = Descendants<System.Windows.Shapes.Path>(strip).Where(p => p.Parent is Canvas).ToArray();
                Assert.Equal(devices.Length, fills.Length);
                Assert.Equal(devices.Length, glyphs.Length);
                for (int i = 0; i < devices.Length; ++i)
                {
                    var fill = fills[i];
                    var device = devices[i];
                    Assert.Same(glyphs[i].Stroke, fill.Background);
                    Assert.Equal(device.Percent / 100d, ((ScaleTransform)fill.RenderTransform).ScaleX);
                    Assert.True(fill.ActualHeight >= 2 && fill.ActualWidth >= 24);
                    var label = Descendants<TextBlock>(strip).Single(t => t.Text == $"{device.Percent}%");
                    Assert.True(fill.TranslatePoint(new Point(), strip).Y >=
                        label.TranslatePoint(new Point(0, label.ActualHeight), strip).Y);
                    if (device.Low) Assert.Same(strip.FindResource(device.Critical ? "Critical" : "Warning"), label.Foreground);
                }
                Assert.Equal(devices.Length, fills.Select(f => ((SolidColorBrush)f.Background).Color).Distinct().Count());
                if (!compact) Render(board, $"device-colors-{background:X6}", (int)size.Width, (int)size.Height, 3);
            }
        }
        var detail = new TaskbarDetail();
        detail.Display(devices[1], palette, false);
        detail.Measure(new Size(284, 120));
        detail.Arrange(new Rect(0, 0, 284, 120));
        detail.UpdateLayout();
        Assert.Same(detail.DeviceIcon.Stroke, detail.Fill.Background);
        Assert.Same(detail.FindResource("Critical"), detail.Percentage.Foreground);
        Assert.Contains("充电中", detail.Connection.Text);
        Render(detail, "device-hover-color", 284, 120, 2);
    }
}
