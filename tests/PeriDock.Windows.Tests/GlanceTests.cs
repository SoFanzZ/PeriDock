using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class GlanceTests
{
    private sealed class Lease : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    [Fact]
    public void OnlyTheRegisteredShortcutWorksAndAConflictLeavesTheOldOneAvailable()
    {
        var calls = new List<(Action Show, Lease Lease)>();
        int shown = 0;
        var service = new GlanceRegistration(() => shown++, (key, show) =>
        {
            if (key == GlanceShortcut.CtrlAltP) return null;
            if (key == GlanceShortcut.CtrlAltF10) throw new System.ComponentModel.Win32Exception();
            var lease = new Lease();
            calls.Add((show, lease));
            return lease;
        });
        Assert.True(service.TrySelect(GlanceShortcut.Disabled));
        Assert.Empty(calls);
        Assert.True(service.TrySelect(GlanceShortcut.CtrlAltB));
        Assert.True(service.TrySelect(GlanceShortcut.CtrlAltB));
        Assert.False(service.TrySelect(GlanceShortcut.CtrlAltP));
        Assert.False(service.TrySelect(GlanceShortcut.CtrlAltF10));
        Assert.Equal(GlanceShortcut.CtrlAltB, service.Active);
        Assert.Single(calls).Show();
        Assert.True(service.TrySelect(GlanceShortcut.CtrlShiftF8));
        calls[0].Show();
        Assert.Equal(1, shown);
        calls[1].Show();
        Assert.Equal(2, shown);
        Assert.True(service.TrySelect(GlanceShortcut.Disabled));
        calls[1].Show();
        Assert.Equal(2, shown);
        Assert.True(service.TrySelect(GlanceShortcut.CtrlShiftF9));
        service.Dispose();
        service.Dispose();
        calls[2].Show();
        Assert.Equal(2, shown);
        Assert.False(service.TrySelect(GlanceShortcut.CtrlAltB));
        Assert.All(calls, x => Assert.Equal(1, x.Lease.Disposals));
    }

    [Fact]
    public void OneRowGlanceExplainsHiddenUrgencyWithoutRelabelingTheChargingMinimum()
    {
        var charging = new TaskbarDevice("1", "键盘", DeviceKind.Keyboard, 2, ChargeState.Charging, true, true, LinkKind.Cable);
        var urgent = charging with { Id = "2", Title = "鼠标", Percent = 7, Charge = ChargeState.Discharging };
        var single = new GlanceBoard([charging, urgent], 1);
        Assert.True(Assert.Single(single.Rows).Charging);
        Assert.Equal("另有 1 台电量紧急", single.Summary);
        Assert.True(single.HasHiddenCritical);
        Assert.Equal("最低 2%", new GlanceBoard([charging, urgent], 2).Summary);
        Assert.DoesNotContain("紧急", new GlanceBoard([charging, urgent with { Charge = ChargeState.Full }], 1).Summary);
    }

    [Fact]
    public void CompactBoardReservesSpaceForACriticalEarEvenWhenTheLowerCaseIsCharging()
    {
        var first = new TaskbarDevice("1", "键盘", DeviceKind.Keyboard, 3, ChargeState.Discharging, true, true, LinkKind.Receiver);
        var other = first with { Id = "2", Title = "鼠标", Percent = 7, Critical = false };
        var headset = new TaskbarDevice("3", "耳机", DeviceKind.Headset, 8, ChargeState.Charging, true, true, LinkKind.BluetoothLE)
        {
            Position = BatteryPosition.Case,
            Parts = new(null, new(BatteryPosition.Right, 9, ChargeState.Discharging, true, true),
                new(BatteryPosition.Case, 8, ChargeState.Charging, true, true))
        };
        var board = new GlanceBoard([first, other, headset], 2);
        Assert.Equal(["键盘", "耳机"], board.Rows.Select(x => x.Title));
        Assert.Equal("8%", board.Rows[1].Value);
        Assert.True(board.Rows[1].Charging);
        Assert.Contains("右耳 9% 放电中", board.Rows[1].Description);
        Assert.DoesNotContain("紧急", board.Summary);
        Assert.Equal("另有 2 台 · 1 台紧急", new GlanceBoard([first, other, headset], 1).Summary);
    }

    [Fact]
    public void ShortcutChoicesOnlyAcceptTheirOwnMessageAndAllCombinationsAreDistinct()
    {
        var keys = new PanelViewModel().GlanceKeys;
        Assert.Equal([GlanceShortcut.Disabled, GlanceShortcut.CtrlAltB, GlanceShortcut.CtrlAltP,
            GlanceShortcut.CtrlShiftF8, GlanceShortcut.CtrlShiftF9, GlanceShortcut.CtrlAltF10],
            keys.Select(x => x.Key));
        var groups = keys.Select(x => GlanceKeys.Combination(x.Key)).ToArray();
        Assert.Equal(groups.Length, groups.Distinct().Count());
        Assert.Equal(default, groups[0]);
        foreach (var choice in keys.Skip(1))
        {
            var (flags, key) = GlanceKeys.Combination(choice.Key);
            nint data = (nint)(key << 16 | flags);
            Assert.True(GlanceKeys.Matches(0x312, 0x5044, data, choice.Key));
            Assert.False(GlanceKeys.Matches(0x312, 0x5044, data ^ 2, choice.Key));
            Assert.False(GlanceKeys.Matches(0x100, 0x5044, data, choice.Key));
            Assert.False(GlanceKeys.Matches(0x312, 0x5045, data, choice.Key));
        }
    }

    [Fact]
    public void ACustomShortcutIsValidatedAndTheLastWorkingBindingSurvivesConflicts()
    {
        var selected = new GlanceShortcut(GlanceShortcut.Ctrl | GlanceShortcut.Shift, 'K');
        int acquisitions = 0;
        using var service = new GlanceRegistration(() => { }, (key, _) =>
        {
            acquisitions++;
            return key == selected ? new Lease() : null;
        });
        Assert.True(service.TrySelect(selected));
        Assert.True(GlanceKeys.Matches(0x312, 0x5044, 'K' << 16 | 6, selected));
        Assert.False(GlanceKeys.Matches(0x312, 0x5044, 'K' << 16 | 2, selected));
        Assert.False(service.TrySelect(new(0, 'A')));
        Assert.False(service.TrySelect(new(GlanceShortcut.Alt, 0x73)));
        Assert.False(service.TrySelect(new(GlanceShortcut.Ctrl, 'B')));
        Assert.Equal(2, acquisitions);
        Assert.Equal(selected, service.Active);
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void NegativeMonitorAndShortAreasRemainWithinBounds(int dpi)
    {
        var area = new PixelRect(-1920, -320, 1920, 758);
        var layout = GlanceOverlay.Layout(area, (uint)dpi, 15);
        Assert.NotNull(layout);
        var (rect, count) = layout.Value;
        Assert.InRange(count, 1, 6);
        Assert.True(rect.X > area.X && rect.Y > area.Y);
        Assert.True(rect.X + rect.Width < 0 && rect.Y + rect.Height < area.Y + area.Height);
        Assert.Null(GlanceOverlay.Layout(new(0, 0, 150, 90), (uint)dpi, 2));
    }
}

public sealed partial class DesktopTests
{
    private static void CheckGlanceRendering()
    {
        TaskbarDevice[] items =
        [
            new("1", "测试无线鼠标", DeviceKind.Mouse, 9, ChargeState.Discharging, true, true, LinkKind.Receiver),
            new("2", "测试蓝牙耳机", DeviceKind.Headset, 31, ChargeState.Unknown, false, false, LinkKind.BluetoothLE)
                { Position = BatteryPosition.Left },
            new("3", "测试机械键盘 · 长名称及缩放显示", DeviceKind.Keyboard, 88, ChargeState.Charging, false, false, LinkKind.Cable),
            new("4", "测试手柄", DeviceKind.Gamepad, null, ChargeState.Unknown, false, false, LinkKind.GamepadWireless)
                { Tier = BatteryTier.Low }
        ];
        foreach (var (style, width) in new[] { (ColorTheme.Chestnut, 336), (ColorTheme.Graphite, 260) })
        {
            var board = new GlanceBoard(items, 6);
            var view = new GlanceView();
            view.Display(board, ThemePalette.For(style));
            var size = new Size(width, board.Height);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            Render(view, "glance-" + style, width, board.Height, 1);
            Assert.False(view.IsHitTestVisible);
            Assert.Equal(3, Descendants<ProgressBar>(view).Count(p => p.Visibility == Visibility.Visible));
            Assert.Equal("最低 9%", board.Summary);
            var currentTheme = ThemePalette.For(style);
            var resources = view.Resources;
            view.Display(items, 6, currentTheme);
            for (int repeat = 0; repeat < 60; repeat++)
                view.Display(items.Select(d => d with { }).ToArray(), 6, currentTheme);
            Assert.Same(board, view.DataContext);
            Assert.Same(resources, view.Resources);
            var changed = items.ToArray();
            changed[0] = changed[0] with { Charge = ChargeState.Charging };
            view.Display(changed, 6, currentTheme);
            Assert.True(Assert.IsType<GlanceBoard>(view.DataContext).Rows[0].Charging);
            changed[0] = changed[0] with { Percent = 21, Title = "更新的设备" };
            view.Display(changed, 6, currentTheme);
            Assert.Equal("21%", Assert.IsType<GlanceBoard>(view.DataContext).Rows[0].Value);
            Assert.Same(resources, view.Resources);
            view.Display(changed, 1, currentTheme);
            Assert.Single(Assert.IsType<GlanceBoard>(view.DataContext).Rows);
            var limited = new GlanceBoard([items[2] with { Percent = 2 }, items[0]], 1);
            view.Display(limited, currentTheme);
            view.Measure(new Size(width, limited.Height));
            view.Arrange(new Rect(0, 0, width, limited.Height));
            view.UpdateLayout();
            var badge = Assert.Single(Descendants<TextBlock>(view), t => t.Text == "另有 1 台电量紧急");
            Assert.Same(view.FindResource("Critical"), badge.Foreground);
            Assert.True(badge.ActualWidth > 0);
            Render(view, "glance-urgent-" + style, width, limited.Height, 2);
            view.Display([], 6, currentTheme);
            Assert.Empty(Assert.IsType<GlanceBoard>(view.DataContext).Rows);
            view.Display(items, 6, ThemePalette.For(style == ColorTheme.Jade ? ColorTheme.Iris : ColorTheme.Jade));
            Assert.NotSame(resources, view.Resources);
            Assert.Contains("左耳", board.Rows[1].Detail);
            Assert.Contains("充电中", board.Rows[2].Detail);
            Assert.DoesNotContain("%", board.Rows[^1].Value);
            var compact = new GlanceBoard(items, 2);
            Assert.Contains("另有 2 台", compact.Summary);
            Assert.Equal("9%", compact.Rows[0].Value);
            Assert.True(compact.Rows[1].IsLow);
            Assert.Equal("低", compact.Rows[1].Value);
            var parts = new HeadsetLevels(new(BatteryPosition.Left, 82, ChargeState.Discharging, false, false),
                new(BatteryPosition.Right, 13, ChargeState.Discharging, true, false),
                new(BatteryPosition.Case, 51, ChargeState.Charging, false, false));
            var headset = items[1] with { Percent = 13, Position = BatteryPosition.Right, Parts = parts, Low = true };
            var charging = items[3] with { Id = "5", Tier = null, Charge = ChargeState.Charging, TaskbarColor = 0x18AB99 };
            var mixed = new GlanceBoard([items[0], headset, items[2], items[3] with { TaskbarColor = 0x995CE2 }, charging], 6);
            view.Display(mixed, ThemePalette.For(style));
            size = new Size(width, mixed.Height);
            view.Measure(size);
            view.Arrange(new Rect(size));
            view.UpdateLayout();
            Render(view, "glance-parts-" + style, width, mixed.Height, 1);
            Assert.Contains("未报电量", mixed.Rows[^1].Detail);
            Assert.Contains("暂未上报电量", mixed.Rows[^1].Description);
            foreach (var row in mixed.Rows.TakeLast(2))
            {
                Assert.True(row.BadgeInk!.IsFrozen && row.BadgeFill!.IsFrozen);
                Assert.True(ColorContrast.Contrast(ColorContrast.Luminance(row.BadgeInk.Color),
                    ColorContrast.Luminance(row.BadgeFill!.Color)) >= 3);
            }
            if (!SystemParameters.HighContrast) Assert.NotEqual(mixed.Rows[3].BadgeInk!.Color, mixed.Rows[4].BadgeInk!.Color);
            var audio = mixed.Rows[1];
            Assert.True(audio.Multi && !audio.ShowGauge && !audio.ShowDetail);
            Assert.Contains("充电盒 51% 充电中", audio.Description);
            Assert.Equal(["左", "右", "盒"], audio.Parts.Select(p => p.ShortName));
            Assert.Equal(2, Descendants<ProgressBar>(view).Count(p => p.Visibility == Visibility.Visible));
            Assert.Equal("暂无可用读数", new GlanceBoard([], 1).Summary);
        }
    }
}
