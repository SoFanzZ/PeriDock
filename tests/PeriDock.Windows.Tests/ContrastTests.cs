using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static ContrastColors ContrastBlack => new(Colors.Black, Colors.White, Colors.Yellow, Colors.Cyan);
    private static ContrastColors ContrastWhite => new(Colors.White, Colors.Black, Colors.DarkBlue, Colors.DarkRed);

    [Fact]
    public void ApplyingSystemColorsDoesNotWriteAUserPreferenceOrLoseASelection()
    {
        var vm = new PanelViewModel { Theme = ThemePalette.For(ColorTheme.Graphite) };
        var chosen = new List<ColorTheme>();
        int redisplays = 0;
        vm.ThemeChanged += palette => chosen.Add(palette.Id);
        vm.DisplayThemeChanged += _ => redisplays++;
        Assert.True(vm.ApplyContrast(ContrastBlack));
        Assert.False(vm.ApplyContrast(ContrastBlack));
        Assert.NotSame(vm.Theme, vm.DisplayTheme);
        Assert.True(vm.DisplayTheme.HighContrast);
        vm.Theme = ThemePalette.For(ColorTheme.Rose);
        Assert.Same(vm.Theme.Swatch, vm.DisplayTheme.Swatch);
        Assert.Equal(ColorTheme.Rose, vm.DisplayTheme.Id);
        Assert.True(vm.ApplyContrast(ContrastWhite));
        Assert.True(vm.ApplyContrast(null));
        Assert.False(vm.HighContrast);
        Assert.Same(vm.Theme, vm.DisplayTheme);
        Assert.Equal(ColorTheme.Rose, Assert.Single(chosen));
        Assert.Equal(4, redisplays);
    }

    [Fact]
    public void SystemContrastHasAllThemeKeysAndProtectsVisibleTextEvenForWeakAccentColors()
    {
        var saved = ThemePalette.For(ColorTheme.Chestnut);
        var original = saved.CreateResources();
        foreach (var scheme in new[] { ContrastWhite, ContrastBlack,
            new(Colors.Gray, Colors.Gray, Colors.LightGray, Colors.LightCoral),
            new(Colors.Navy, Colors.White, Colors.Blue, Colors.DarkSlateBlue) })
        {
            var colors = new ThemePalette(saved, scheme).CreateResources();
            Assert.Equal(original.Count, colors.Count);
            foreach (object key in original.Keys)
                Assert.True(Assert.IsType<SolidColorBrush>(colors[key]).IsFrozen);
            Color Read(string name) => ((SolidColorBrush)colors[name]).Color;
            Assert.Equal(scheme.Window, Read("CanvasBrush"));
            Assert.Equal(scheme.Window, Read("Surface"));
            foreach (string key in new[] { "Ink", "Secondary", "Accent", "Warning", "Critical", "NeutralInk", "Charging", "Bolt", "LowPower" })
                foreach (string surface in new[] { "Surface", "CanvasBrush", "AccentSoft", "WarningSoft", "CriticalSoft", "NeutralSoft" })
                    Assert.True(ColorContrast.Contrast(ColorContrast.Luminance(Read(key)),
                        ColorContrast.Luminance(Read(surface))) >= 4.5, $"{key}/{surface}");
            Assert.True(ColorContrast.Contrast(ColorContrast.Luminance(Read("OnAccent")),
                ColorContrast.Luminance(Read("Accent"))) >= 4.5);
        }
    }

    private static void CheckSystemAppearance(MainWindow window, PanelViewModel vm,
        Action<string, double, int> layout)
    {
        var saved = vm.Theme;
        foreach (var colors in new[] { ContrastBlack, ContrastWhite })
        {
            vm.ApplyContrast(colors);
            layout(colors == ContrastBlack ? "contrast-dark" : "contrast-light", 1, 345);
            Assert.Equal(colors.Window, Assert.IsType<SolidColorBrush>(window.PanelSurface.Background).Color);
            Assert.Equal(colors.Text, Assert.IsType<SolidColorBrush>(window.Foreground).Color);
            var card = new TaskbarDetail();
            var device = new TaskbarDevice("hover", "测试耳机", DeviceKind.Headset, 10,
                ChargeState.NotCharging, true, true, LinkKind.Bluetooth, 0x777777);
            card.Display(device, vm.DisplayTheme, false);
            Assert.Equal(colors.Link, Assert.IsType<SolidColorBrush>(card.DeviceIcon.Stroke).Color);
            Assert.Equal(colors.Highlight, Assert.IsType<SolidColorBrush>(card.Percentage.Foreground).Color);
            Assert.Equal(0x777777, device.TaskbarColor);
            var glance = new GlanceView();
            var board = new GlanceBoard([device], 1);
            glance.Display(board, vm.DisplayTheme);
            Assert.Equal(colors.Highlight, board.Rows[0].BadgeInk!.Color);
            Assert.Same(glance.Resources["CriticalSoft"], board.Rows[0].BadgeFill);
            Assert.True(ColorContrast.Contrast(ColorContrast.Luminance(board.Rows[0].BadgeInk!.Color),
                ColorContrast.Luminance(board.Rows[0].BadgeFill!.Color)) >= 4.5);
        }
        vm.Navigate(settings: true);
        layout("contrast-settings", 1, 345);
        var notice = Assert.Single(Descendants<TextBlock>((FrameworkElement)window.Content),
            item => item.Text.Contains("系统高对比度已启用", StringComparison.Ordinal));
        Assert.Equal(Visibility.Visible, notice.Visibility);
        vm.ApplyContrast(null);
        layout("contrast-settings-restored", 1, 345);
        Assert.Equal(Visibility.Collapsed, notice.Visibility);
        Assert.Same(saved, vm.DisplayTheme);
        vm.Navigate();
        layout("contrast-restored", 1, 430);
        Assert.Same(saved.CreateResources()["CanvasBrush"], window.PanelSurface.Background);
    }
}
