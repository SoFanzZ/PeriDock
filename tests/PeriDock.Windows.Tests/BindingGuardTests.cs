using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckBindingGuard(PanelViewModel vm, FrameworkElement root, DeviceDetails details, Button bind,
        DeviceCard cable, DeviceCard receiver, Action<string, double, int> layout)
    {
        var keyboard = KeyboardModes.RememberedRadio();
        // A selection must follow the same ID even when the selected row moves to the end.
        var hidden = receiver with { Options = receiver.Options with { Hidden = true } };
        vm.Display([cable, keyboard, hidden], Now, false);
        layout("binding-reordered", 1, 345);
        Assert.Equal(1, details.MergeTarget.SelectedIndex);
        Assert.Equal(receiver.Id, vm.MergeId);
        details.DetailsScroll.ScrollToEnd();
        details.UpdateLayout();
        double before = details.DetailsScroll.VerticalOffset;
        Wheel(details.MergeTarget, 120);
        details.UpdateLayout();
        Assert.True(details.DetailsScroll.VerticalOffset < before);
        Assert.Equal(receiver.Id, vm.MergeId);
        details.MergeTarget.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
        details.DetailsScroll.ScrollToEnd();
        layout("binding-conflict", 1, 345);
        Assert.Equal(Visibility.Visible, details.ConflictPanel.Visibility);
        Assert.Contains("键盘", vm.KindWarning);
        Assert.Contains("鼠标", vm.KindWarning);
        Assert.False(bind.IsEnabled);
        Assert.Null(vm.PrepareBinding(cable));
        details.ConfirmKind.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        Assert.True(bind.IsEnabled);
        Assert.NotNull(vm.PrepareBinding(cable)?.Confirmation);
        details.MergeTarget.SetCurrentValue(ComboBox.SelectedIndexProperty, 1);
        Assert.False(vm.KindConfirmed);
        Assert.True(bind.IsEnabled);

        // Mixed legacy groups can contain two receivers, one unplugged since startup.
        var saved = new Preferences();
        foreach (var id in new[] { receiver.Id, cable.Id, keyboard.Id }) saved.Groups[id] = receiver.Id;
        saved.KnownConnections[keyboard.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, null)
            { ReceiverModel = "NuPhy Node 75 LP" };
        var mixed = Assert.Single(DeviceLayout.Cards([receiver.Active, cable.Active], saved));
        vm.Navigate();
        vm.Display([mixed], Now, false);
        vm.Open(mixed.Id);
        layout("binding-mixed-start", 1, 345);
        var page = Assert.Single(Descendants<DeviceDetails>(root));
        page.DetailsScroll.ScrollToEnd();
        layout("binding-mixed", 1.5, 345);
        Assert.True(vm.MixedKinds);
        var missing = Assert.Single(vm.BoundModes, m => m.Id == keyboard.Id);
        Assert.Equal("NuPhy Node 75 LP", missing.Model);
        Assert.Equal("未连接", missing.Status);
        Assert.True(missing.CanDetach);
        Assert.Contains("NuPhy Node 75 LP", missing.DetachLabel);
        Assert.DoesNotContain(keyboard.Id, missing.DetachLabel);
        Assert.Contains(Descendants<TextBlock>(page.BoundModeList), t => t.Text == missing.Model && t.ActualWidth > 0);
        var removals = new List<string?>();
        void TrackRemoval(string action, string? id) { if (action == "detach") removals.Add(id); }
        vm.Requested += TrackRemoval;
        foreach (var id in new[] { keyboard.Id, receiver.Id })
        {
            var button = Assert.Single(Descendants<Button>(page.BoundModeList),
                b => b.CommandParameter is BoundModeRow mode && mode.Id == id);
            Assert.Equal(Visibility.Visible, button.Visibility);
            var mode = Assert.IsType<BoundModeRow>(button.CommandParameter);
            Assert.Contains(mode.Model, Assert.IsType<string>(button.ToolTip));
            ExecuteBoundCommand(button);
        }
        vm.Requested -= TrackRemoval;
        Assert.Equal([keyboard.Id, receiver.Id], removals);

        // A normal two-mode card also identifies its members. The full name must survive
        // trimming even at the minimum panel width, without changing the status or action.
        var prior = vm.Theme;
        vm.Theme = ThemePalette.For(ColorTheme.Chestnut);
        saved.Groups.Remove(keyboard.Id);
        saved.Devices[receiver.Id] = new("测试鼠标");
        var radio = receiver.Active with { Device = receiver.Device with { Label = "无线鼠标 · ATK 接收器 M" } };
        var wire = cable.Active with { Device = cable.Device with { Label = "ATK ARC 01 ULTIMATE+" } };
        vm.Display(DeviceLayout.Cards([radio, wire], saved), Now, false);
        page.DetailsScroll.ScrollToEnd();
        layout("binding-names", 1.5, 430);
        Assert.Equal(2, vm.BoundModes.Count);
        foreach (var mode in vm.BoundModes)
            Assert.Contains(Descendants<TextBlock>(page.BoundModeList), t => t.Text == mode.Model && t.ActualWidth > 0);
        const string longName = "测试鼠标 8K 高回报率无线接收器 · 同名设备的完整备注和型号信息";
        radio = radio with { Device = radio.Device with { Label = longName } };
        vm.Display(DeviceLayout.Cards([radio, wire], saved), Now, false);
        page.DetailsScroll.ScrollToEnd();
        layout("binding-long-name", 1, 345);
        var label = Assert.Single(Descendants<TextBlock>(page.BoundModeList), t => t.Text == longName);
        Assert.Equal(longName, label.ToolTip);
        Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
        Assert.Equal(TextWrapping.NoWrap, label.TextWrapping);
        var full = new TextBlock { Text = longName, FontSize = label.FontSize, FontFamily = label.FontFamily };
        full.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.InRange(label.ActualWidth, 60, full.DesiredSize.Width - 1);
        vm.Theme = prior;
    }
}
