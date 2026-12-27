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
        static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void Draw(string name, double scale = 2)
        {
            // The detached popup has no presentation source to run the next layout pass.
            panel.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            panel.Measure(new Size(256, 400));
            panel.Arrange(new Rect(panel.DesiredSize));
            panel.UpdateLayout();
            Assert.InRange(panel.ActualHeight, 95, 370);
            Render(panel, name, 256, (int)Math.Ceiling(panel.ActualHeight), scale);
        }
        Assert.Null(picker.Editor);
        Draw("palette");
        double folded = panel.ActualHeight;

        List<(string Id, int? Color)> requests = [];
        void Capture(string id, int? color) => requests.Add((id, color));
        vm.TaskbarColorChanged += Capture;
        try
        {
            Click(buttons[0]);
            Click(picker.CustomColor);
            var editor = Assert.IsType<TaskbarColorEditor>(picker.Editor);
            Assert.Equal("#0EA5E9", editor.Hex.Text);
            Assert.Equal(("14", "165", "233"), (editor.Red.Text, editor.Green.Text, editor.Blue.Text));
            Assert.Equal(Visibility.Visible, picker.EditActions.Visibility);
            Draw("picker-open");
            Assert.True(panel.ActualHeight > folded + 150);
            Assert.True(editor.TranslatePoint(new Point(0, editor.ActualHeight), panel).Y <=
                picker.Presets.TranslatePoint(new Point(), panel).Y);
            editor.Pick(editor.HueBand, new Point(editor.HueBand.ActualWidth / 3, 0));
            editor.Pick(editor.Spectrum, new Point(editor.Spectrum.ActualWidth + 20, -2));
            Assert.Equal(0x00FF00, editor.Draft);
            editor.Pick(editor.Spectrum, new Point(0, editor.Spectrum.ActualHeight + 8));
            Assert.Equal(0, editor.Draft);
            editor.Pick(editor.Spectrum, new Point(-2, 0));
            Assert.Equal(0xFFFFFF, editor.Draft);
            editor.Pick(editor.Spectrum, new Point(editor.Spectrum.ActualWidth, 0));
            Assert.Equal(0x00FF00, editor.Draft);
            editor.Hex.Text = "invalid";
            Assert.Null(editor.Draft);
            Assert.False(picker.ApplyColor.IsEnabled);
            Click(picker.ApplyColor);
            Assert.Same(editor, picker.Editor);
            editor.Hex.Text = "2a66ab";
            Assert.True(picker.ApplyColor.IsEnabled);
            Assert.Equal(("42", "102", "171"), (editor.Red.Text, editor.Green.Text, editor.Blue.Text));
            editor.Red.Text = "256";
            editor.Green.Text = "-1";
            Assert.False(picker.ApplyColor.IsEnabled);
            editor.Red.Text = "0";
            Assert.False(picker.ApplyColor.IsEnabled);
            editor.Green.Text = "255";
            Assert.Equal("#00FFAB", editor.Hex.Text);
            Assert.True(picker.ApplyColor.IsEnabled);
            Click(buttons[3]);
            Assert.Equal(buttons[3].Tag, editor.Draft);
            Assert.Equal("#0EA5E9", picker.CurrentLabel.Text);
            Click(picker.CancelColor);
            Assert.Null(picker.Editor);
            Draw("picker-cancelled");
            Assert.Equal(folded, panel.ActualHeight);
            Assert.Same(buttons[0].Background, buttons[0].BorderBrush);
            row.TaskbarColor = -1;
            row.TaskbarColor = 0x1000000;
            Assert.Empty(requests);
            Click(buttons[2]);
            Assert.Equal((row.Id, (int?)buttons[2].Tag), Assert.Single(requests));
            Click(picker.CustomColor);
            editor = Assert.IsType<TaskbarColorEditor>(picker.Editor);
            Assert.Equal(0x0EA5E9, editor.Draft);
            editor.Hex.Text = "#A12FEA";
            Assert.Equal(TaskbarInk.FromRgb(0xA12FEA), ((SolidColorBrush)picker.DraftDot.Fill).Color);
            Assert.Single(requests);
            panel.Resources.MergedDictionaries.Add(ThemePalette.For(ColorTheme.Chestnut).CreateResources());
            Draw("picker-chestnut", 1.5);
            panel.Resources.MergedDictionaries[0] = ThemePalette.For(ColorTheme.Graphite).CreateResources();
            Draw("picker-graphite", 1.5);
            panel.Resources.MergedDictionaries.Clear();
            Click(picker.ApplyColor);
            Assert.Null(picker.Editor);
            Click(picker.ApplyColor);
            Assert.Equal(2, requests.Count);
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
            Click(detached.CustomColor);
            Assert.IsType<TaskbarColorEditor>(detached.Editor).Hex.Text = "#AABBCC";
            detached.DataContext = pickers.First(p => p != picker).DataContext;
            Assert.Null(detached.Editor);
            Click(detached.ApplyColor);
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
            var opaque = strip.Resources;
            strip.Display(devices, layout, palette);
            Assert.Same(opaque, strip.Resources);
            var tiles = strip.Tiles.ItemsSource;
            foreach (int background in new[] { 0xEFF1F4, 0x232531, 0x694595 })
            {
                board.Background = new SolidColorBrush(TaskbarInk.FromRgb(background));
                var previous = strip.Resources;
                strip.ApplyStyle(palette, TaskbarInk.ForBackground(background));
                Assert.NotSame(previous, strip.Resources);
                var transparent = strip.Resources;
                strip.ApplyStyle(palette, TaskbarInk.ForBackground(background));
                Assert.Same(transparent, strip.Resources);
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
                    Assert.Same(strip.FindResource(!device.Warning ? "Ink" : device.Critical ? "Critical" : "Warning"),
                        label.Foreground);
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
        Assert.Same(detail.FindResource("Bolt"), detail.Percentage.Foreground);
        Assert.DoesNotContain("电量偏低", detail.Connection.Text);
        Assert.Contains("充电中", detail.Connection.Text);
        Render(detail, "device-hover-color", 284, 120, 2);
        var resources = detail.Resources;
        var mouse = detail.DeviceIcon.Data;
        Assert.True(mouse.IsFrozen);
        detail.Display(devices[2], palette, false);
        Assert.Same(resources, detail.Resources);
        Assert.NotSame(mouse, detail.DeviceIcon.Data);
        detail.DisplayOverflow(devices, 1, 0, palette, false);
        Assert.Same(resources, detail.Resources);
        detail.Display(devices[0], ThemePalette.For(ColorTheme.Chestnut), true);
        Assert.NotSame(resources, detail.Resources);
        Assert.Same(mouse, detail.DeviceIcon.Data);
        Assert.Equal("80%", detail.Percentage.Text);
        Assert.Same(detail.FindResource("Accent"), detail.Percentage.Foreground);
        CheckChargingAndUrgentParts(palette);
    }

    private static void CheckChargingAndUrgentParts(ThemePalette palette)
    {
        var parts = new HeadsetLevels(new(BatteryPosition.Left, 6, ChargeState.Charging, true, true),
            new(BatteryPosition.Right, 9, ChargeState.Discharging, true, true), null);
        var tile = new TaskbarDevice("split", "测试耳机", DeviceKind.Headset, 6, ChargeState.Charging,
            true, true, LinkKind.BluetoothLE, Parts: parts) { Position = BatteryPosition.Left };
        Assert.False(tile.Warning);
        Assert.Equal(9, tile.OtherWarning?.Percent);
        var glance = new GlanceRow(tile);
        Assert.True(glance.OtherWarning && glance.IsCritical && glance.Charging);
        Assert.Equal("6%", glance.Value);
        var detail = new TaskbarDetail();
        detail.Display(tile, palette, false);
        int height = TaskbarDetail.HeightFor(tile);
        detail.Measure(new Size(284, height));
        detail.Arrange(new Rect(0, 0, 284, height));
        detail.UpdateLayout();
        Assert.Equal("左耳充电中 · 右耳 9% 紧急", detail.Connection.Text);
        Assert.Equal("6%", detail.Percentage.Text);
        Assert.Same(detail.FindResource("Bolt"), detail.Percentage.Foreground);
        Render(detail, "headset-distinct-warnings", 284, height, 2);
        var mouse = new TaskbarDevice("narrow", "无线鼠标", DeviceKind.Mouse, 74,
            ChargeState.Discharging, false, false, LinkKind.Receiver);
        var narrow = TaskbarLayout.Fit(new(0, 0, 80, 40), 96, 2)!.Value;
        Assert.True(narrow.InlineOverflow);
        var only = new TaskbarStrip();
        only.Display([mouse, tile], narrow, palette);
        only.Measure(new Size(narrow.Bounds.Width, narrow.Bounds.Height));
        only.Arrange(new Rect(0, 0, narrow.Bounds.Width, narrow.Bounds.Height));
        only.UpdateLayout();
        Assert.Equal(Visibility.Collapsed, only.Counter.Visibility);
        Assert.Equal(Visibility.Collapsed, Assert.Single(Descendants<System.Windows.Shapes.Ellipse>(only),
            p => p.Name == "PartWarning").Visibility);
        Assert.Equal(Visibility.Visible, Assert.Single(Descendants<System.Windows.Shapes.Path>(only),
            p => p.Name == "OverflowWarning").Visibility);
        Assert.Contains(Descendants<Grid>(only), grid =>
            System.Windows.Automation.AutomationProperties.GetName(grid)?.Contains("右耳 9% 紧急", StringComparison.Ordinal) == true);
        Render(only, "narrow-strip-warning", narrow.Bounds.Width, narrow.Bounds.Height, 4);
        detail.Display(mouse, palette, false, remainder: narrow.Remainder([mouse, tile]));
        int extraHeight = TaskbarDetail.HeightFor(mouse, inlineOverflow: true);
        detail.Measure(new Size(284, extraHeight));
        detail.Arrange(new Rect(0, 0, 284, extraHeight));
        detail.UpdateLayout();
        Assert.Contains(tile.Title, detail.OtherTitle.Text);
        Assert.Equal("右耳 9% 紧急", detail.OtherValue.Text);
        Assert.True(detail.OtherValue.ActualWidth >= detail.OtherValue.DesiredSize.Width - detail.OtherValue.Margin.Left);
        Assert.Equal("74%", detail.Percentage.Text);
        Render(detail, "narrow-detail-warning", 284, extraHeight, 2);
        detail.Display(mouse, palette, false);
        Assert.Equal(Visibility.Collapsed, detail.Remainder.Visibility);
        Assert.Empty(detail.OtherValue.Text);
        foreach (var style in Enum.GetValues<TaskbarStyle>())
        {
            var layout = TaskbarLayout.Fit(new(0, 0, 200, 40), 96, 1, new(Style: style))!.Value;
            var strip = new TaskbarStrip();
            var size = new Size(layout.Bounds.Width, layout.Bounds.Height);
            void Update(TaskbarDevice item)
            {
                strip.Display([item], layout, palette);
                strip.Measure(size);
                strip.Arrange(new Rect(size));
                strip.UpdateLayout();
            }
            Update(tile);
            var dot = Assert.Single(Descendants<System.Windows.Shapes.Ellipse>(strip), p => p.Name == "PartWarning");
            Assert.Equal(Visibility.Visible, dot.Visibility);
            Render(strip, "headset-warning-" + style, layout.Bounds.Width, layout.Bounds.Height, 4);
            Update(tile with { Parts = parts with { Right = null } });
            Assert.Equal(Visibility.Collapsed, Assert.Single(Descendants<System.Windows.Shapes.Ellipse>(strip),
                p => p.Name == "PartWarning").Visibility);
        }
    }
}
