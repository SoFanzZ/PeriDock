using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private sealed class UsbSearchStub : IUsbSearch
    {
        public bool Available = true;
        public bool Active;
        public bool BeginUsbSearch() => Active = Available;
        public void EndUsbSearch() => Active = false;
    }

    [Fact]
    public void BindingLookupOnlyHighlightsASingleNewUsbCardAndNeverSelects()
    {
        var search = new UsbSearchStub();
        var vm = new PanelViewModel { UsbSearch = search };
        vm.Working(false);
        var wired = KeyboardModes.WiredOnly();
        var radio = KeyboardModes.RememberedRadio();
        var channel = radio.Active with { Device = radio.Device with { Key = new("other", radio.Device.Link) } };
        var other = radio with { Id = channel.Device.Id, Active = channel, Channels = [channel] };
        vm.Display([wired, radio, other], Now, false);
        vm.Open(wired.Id);
        vm.MergeId = radio.Id;
        vm.ToggleConnectionCheck();
        Assert.True(vm.CheckingConnection && search.Active);
        Assert.False(vm.FindingUsb);
        Assert.Null(vm.Target);
        vm.Display([other, wired, radio], Now, false, usbMatches: new HashSet<string> { radio.Id });
        Assert.Contains("刚插入", vm.ConnectionCheckText);
        Assert.Equal(radio.Id, Assert.Single(vm.Others, c => c.Reconnected).Id);
        Assert.All(vm.Others, c => Assert.Contains("同名", c.Hint));
        Assert.NotEqual(vm.Others[0].Caption, vm.Others[1].Caption);
        Assert.Null(vm.Target);
        vm.Display([radio, wired, other], Now, false, usbMatches: new HashSet<string> { radio.Id, other.Id });
        Assert.DoesNotContain(vm.Others, c => c.Reconnected);
        Assert.Contains("多项", vm.ConnectionCheckText);
        vm.Display([wired, other], Now, false);
        Assert.False(vm.CheckingConnection || search.Active);
        vm.ToggleConnectionCheck();
        vm.Navigate();
        Assert.False(vm.CheckingConnection || search.Active);
        Assert.True(vm.Home);
    }

    [Fact]
    public void UsbLookupCancelsOnAnInvalidScanPauseOrAnotherMode()
    {
        var search = new UsbSearchStub { Available = false };
        var vm = new PanelViewModel { UsbSearch = search };
        vm.Working(false);
        vm.Display(Fixture(), Now, false);
        Assert.False(vm.CanFindUsb);
        vm.Navigate(manage: true);
        vm.ToggleUsbSearch();
        Assert.False(vm.FindingUsb);
        Assert.Contains("无法查找", vm.Notice);
        search.Available = true;
        vm.ToggleUsbSearch();
        vm.Display(Fixture(), Now, false);
        Assert.False(vm.FindingUsb || search.Active);
        Assert.Contains("结束查找", vm.Notice);
        vm.ToggleUsbSearch();
        Assert.True(vm.FindingUsb && vm.BeginSearch());
        Assert.False(vm.FindingUsb || search.Active);
        Assert.False(vm.CanFindUsb);
        vm.EndSearch();
        vm.ToggleUsbSearch();
        Assert.True(search.Active);
        vm.SetPaused(true);
        Assert.False(vm.CanFindUsb || vm.FindingUsb || search.Active);
        vm.SetPaused(false);
        vm.ToggleUsbSearch();
        vm.Navigate(settings: true);
        Assert.False(vm.FindingUsb || search.Active);
        Assert.Equal(Fixture().Count, vm.Rows.Count);
    }

    private static void CheckUsbFinder(MainWindow window, PanelViewModel vm, Action<string, double, int> layout)
    {
        var search = Assert.IsType<UsbSearchStub>(vm.UsbSearch);
        var cards = Fixture().ToArray();
        cards[0] = cards[0] with { Options = new(Hidden: true) };
        vm.Display(cards, Now, true);
        vm.Navigate(manage: true);
        layout("usb-lookup-start", 1, 345);
        Assert.True(window.UsbFinder.IsEnabled);
        void Toggle() => window.UsbFinder.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Toggle();
        layout("usb-lookup-wait", 1, 345);
        Assert.True(vm.FindingUsb && vm.ShowPlaceholder && search.Active);
        Assert.Empty(vm.Rows);
        Assert.Equal("refresh", vm.EmptyCommand);
        vm.Working(true);
        Assert.True(window.UsbFinder.IsEnabled);
        vm.Working(false);
        vm.Display(cards, Now, true, usbMatches: new HashSet<string> { cards[0].Id });
        layout("usb-lookup-found", 1.5, 345);
        Assert.Equal(cards[0].Id, Assert.Single(vm.Rows).Id);
        Assert.Equal("结束查找", window.UsbFinder.Content);
        Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
        Assert.False(vm.FindingUsb || search.Active);
        Assert.True(vm.Manage);
        Assert.Equal(cards.Length, vm.Rows.Count);
        Toggle();
        vm.Display(cards, Now, false, usbMatches: new HashSet<string> { cards[0].Id, cards[3].Id });
        Assert.Equal(2, vm.Rows.Count);
        vm.Open(cards[0].Id);
        Assert.False(vm.FindingUsb || search.Active);
        Assert.True(vm.Details);
        vm.Navigate(manage: false);
    }
}
