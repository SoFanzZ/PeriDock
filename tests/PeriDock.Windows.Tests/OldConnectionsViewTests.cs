using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private sealed class NoDevices : IDiscovery
    {
        public event Action? Changed { add { } remove { } }
        public event Action<DeviceRemoval>? Removed { add { } remove { } }
        public Task<ScanResult> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new ScanResult([]));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task<IReadOnlyList<OldConnection>> SampleOldConnectionsAsync()
    {
        var prefs = new Preferences();
        var key = new ChannelKey("not-displayed", LinkKind.BluetoothLE);
        prefs.Devices[key.Id] = new("原来的键盘", DriverUrl: "https://example.org/private");
        prefs.Last[key.Id] = [new(new(Cell.Main, 33, null, Origin.Gatt, Now, Now), Now)];
        prefs.Devices[new ChannelKey("same1", LinkKind.Receiver).Id] = new("测试鼠标");
        prefs.Devices[new ChannelKey("same2", LinkKind.Receiver).Id] = new("测试鼠标");
        prefs.Devices[new ChannelKey("long", LinkKind.Cable).Id] =
            new("曾经用过的很长很长的外设名称，用于确认选择时可以完整地显示，末尾是具体型号与序号 07");
        await using var monitor = new DeviceMonitor(new NoDevices(), [], prefs, TimeProvider.System);
        await monitor.RefreshAsync();
        return monitor.OldConnections();
    }

    [Fact]
    public async Task RemovalRequiresANewConfirmationForEachChoiceAndRejectsAmbiguousLabels()
    {
        var items = await SampleOldConnectionsAsync();
        var vm = new PanelViewModel();
        vm.Navigate(settings: true);
        vm.ShowOld(items);
        Assert.True(vm.ShowOldConnections);
        Assert.Null(vm.OldChoice);
        vm.RemovalChecked = true;
        Assert.False(vm.CanRemoveOld);
        var selected = vm.OldChoices[0];
        Assert.DoesNotContain("not-displayed", selected.ToString());
        Assert.DoesNotContain("example.org", selected.ToString());
        Assert.DoesNotContain("33%", selected.ToString());
        vm.OldChoice = selected;
        vm.RemovalChecked = true;
        Assert.True(vm.CanRemoveOld);
        vm.OldChoice = vm.OldChoices.First(r => r.Ambiguous);
        Assert.False(vm.RemovalChecked);
        vm.RemovalChecked = true;
        Assert.False(vm.CanRemoveOld);
        Assert.Contains("无法区分", vm.RemovalHint);
        vm.OldChoice = selected;
        Assert.False(vm.CanRemoveOld);
        vm.RemovalChecked = true;
        vm.Navigate();
        Assert.Null(vm.OldChoice);
        Assert.False(vm.CanRemoveOld);
        Assert.Empty(vm.OldChoices);
        vm.OldChoice = selected;
        Assert.Null(vm.OldChoice);
    }

    private static void CheckOldPanel(IReadOnlyList<OldConnection> choices, PanelViewModel vm,
        SettingsView view, Action<string, double, int> layout)
    {
        vm.ShowOld(choices);
        layout("old-open", 1, 345);
        Assert.Equal(-1, view.OldPicker.SelectedIndex);
        Assert.False(view.RemoveOld.IsEnabled);
        view.OldPicker.SetCurrentValue(ComboBox.SelectedIndexProperty, 0);
        layout("old-choice", 1, 345);
        Assert.True(view.Approval.IsEnabled);
        Assert.False(view.RemoveOld.IsEnabled);
        view.Approval.SetCurrentValue(CheckBox.IsCheckedProperty, true);
        layout("old-checked", 1, 345);
        Assert.True(view.RemoveOld.IsEnabled);
        Assert.InRange(view.OldPanel.TranslatePoint(default, view.SettingsScroll).Y,
            -1, view.SettingsScroll.ViewportHeight - view.OldPanel.ActualHeight + 1);
        view.OldPicker.SetCurrentValue(ComboBox.SelectedItemProperty, vm.OldChoices.First(r => r.Ambiguous));
        layout("old-ambiguous", 1, 345);
        Assert.False(view.Approval.IsEnabled);
        Assert.False(view.Approval.IsChecked);
        Assert.False(view.RemoveOld.IsEnabled);
        view.OldPicker.SetCurrentValue(ComboBox.SelectedItemProperty, vm.OldChoices.Single(r => r.Title.EndsWith("07", StringComparison.Ordinal)));
        layout("old-long", 1, 345);
        Assert.Contains("具体型号与序号 07", vm.RemovalHint);
        Assert.False(view.RemoveOld.IsEnabled);
        vm.CloseOld();
        view.SettingsScroll.ScrollToTop();
        layout("old-closed", 1, 430);
        Assert.Equal(Visibility.Collapsed, view.OldPanel.Visibility);
    }
}
