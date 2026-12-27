using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void PendingRenameBlocksSettingsManagementAndOpeningAnotherDeviceUntilConfirmed()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        vm.Display(cards, Now, false);
        Assert.True(vm.BeginSearch());
        vm.BeginRename.Execute(cards[0].Id);
        var draft = Assert.IsType<DeviceRename>(vm.Renaming?.Rename);
        draft.Text = "保留名称";
        Assert.False(vm.CanLeaveDetails());
        vm.Navigate(settings: true);
        vm.Navigate(manage: true);
        vm.EndSearch();
        Assert.True(vm.Searching);
        vm.Open(cards[1].Id);
        vm.BeginRename.Execute(cards[1].Id);
        Assert.True(vm.Home);
        Assert.False(vm.Manage);
        Assert.Same(draft, vm.Renaming?.Rename);
        Assert.Equal("保留名称", draft.Text);
        Assert.Contains("Enter", vm.Notice);
        draft.Cancel.Execute(null);
        vm.Navigate(settings: true);
        Assert.True(vm.SettingsOpen);
    }

    [Theory]
    [InlineData("34", true)]
    [InlineData("8", false)]
    public void DefaultReminderDraftSurvivesNavigationUntilAppliedOrDiscarded(string low, bool valid)
    {
        var vm = new PanelViewModel();
        vm.SetReminderDefaults(new(26, 10));
        vm.Navigate(settings: true);
        vm.DefaultLow = low;
        vm.Navigate();
        vm.Navigate(manage: true);
        vm.Navigate(settings: true);
        Assert.Equal(low, vm.DefaultLow);
        Assert.True(vm.TemplatePending);
        Assert.Equal(valid, vm.CanApplyTemplate);
        vm.DiscardTemplate.Execute(null);
        Assert.Equal("26", vm.DefaultLow);
        Assert.False(vm.TemplatePending);
    }

    private static void CheckPreviewCommandBinding()
    {
        var vm = new PanelViewModel();
        var intents = new List<PreviewIntent>();
        vm.PreviewRequested += intents.Add;
        var settings = new Preferences();
        settings.Groups[KeyboardModes.Radio.Id] = settings.Groups[KeyboardModes.Cable.Id] = KeyboardModes.Radio.Id;
        void Show(Endpoint endpoint, bool enabled)
        {
            var view = new ChannelView(endpoint with { PreviewProtocol = true }, LinkState.Unknown,
                enabled ? Failure.Pending : Failure.PreviewDisabled, [], [], false, enabled);
            vm.Display(DeviceLayout.Cards([view], settings), Now, false);
        }

        Show(KeyboardModes.Radio, true);
        vm.Open(KeyboardModes.Radio.Id);
        var window = new MainWindow(vm) { AllowClose = true };
        try
        {
            var root = (FrameworkElement)window.Content;
            DeviceDetails ArrangeDetails(int width = 430)
            {
                var size = new Size(width, 570);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                return Assert.Single(Descendants<DeviceDetails>(root));
            }
            PreviewButton GetButton() => Assert.Single(Descendants<PreviewButton>(ArrangeDetails()),
                b => b.Visibility == Visibility.Visible);
            var stop = GetButton();
            Assert.Equal("停止试读电量", stop.Content);
            void Click(System.Windows.Controls.Button button)
            {
                ((IInvokeProvider)new ButtonAutomationPeer(button)).Invoke();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            }
            Click(stop);
            var previous = Assert.Single(intents);
            Assert.False(previous.Enable);
            Assert.Equal(KeyboardModes.Radio.Id, previous.Channel);
            // Press, rebind in the same view and complete the click before the
            // simulated release. No system pointer or external input is used.
            stop.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseDownEvent });
            Show(KeyboardModes.Cable, false);
            var start = GetButton();
            Assert.Same(stop, start);
            Click(start);
            Assert.Single(intents);
            Assert.Contains("重新确认", vm.Notice);
            stop.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseUpEvent });
            vm.Message("");
            vm.ChangePreview.Execute(previous);
            Assert.Single(intents);
            Assert.Contains("重新确认", vm.Notice);
            Click(start);
            Assert.Equal(2, intents.Count);
            Assert.True(intents[1].Enable);
            Assert.Equal(KeyboardModes.Cable.Id, intents[1].Channel);
            Assert.Equal(previous.Group, intents[1].Group);

            var radio = ReadingRadio(ReadingMode.Manual, false);
            vm.Display(DeviceLayout.Cards([radio], settings), Now, false);
            vm.Message("");
            var view = ArrangeDetails(345);
            Assert.Equal("仅本次试读", view.ReadOnce.Content);
            Assert.Equal("始终读取", view.RememberReading.Content);
            Assert.Equal(Visibility.Visible, view.RememberReading.Visibility);
            Assert.Contains("同一接口", view.ReadingPolicy.Text);
            Assert.True(view.RememberReading.ActualWidth > 0);
            Render(root, "reading-choice", 345, 570, 1);
            Click(view.RememberReading);
            Assert.True(intents[^1].Remember && intents[^1].Enable);
            vm.SetAutomaticReading(false, writable: false);
            ArrangeDetails(345);
            Assert.Equal(Visibility.Collapsed, view.RememberReading.Visibility);
            Assert.Contains("只读", view.ReadingPolicy.Text);
            vm.SetAutomaticReading(true, writable: true);
            vm.Display(WithCableInUse(ReadingRadio(ReadingMode.Remembered, false)), Now, false);
            ArrangeDetails(345);
            Assert.Equal(Visibility.Collapsed, view.RememberReading.Visibility);
            Assert.Equal(Visibility.Collapsed, view.ReadOnce.Visibility);
            var other = Assert.Single(Descendants<PreviewButton>(view.MemberReadingControls));
            Assert.Equal("停用自动读取", other.Content);
            Assert.True(other.ActualWidth > 0);
            Render(root, "reading-bound-stop", 345, 570, 1);
            Click(other);
            Assert.Equal(4, intents.Count);
            Assert.Equal(KeyboardModes.Radio.Id, intents[^1].Channel);
            Assert.False(intents[^1].Enable);
            var disabled = ReadingRadio(ReadingMode.Disabled, false) with
            {
                Device = KeyboardModes.Radio with { PreviewProtocol = true, UsbMatch = UsbMatch.Preview }
            };
            vm.Display(WithCableInUse(disabled), Now, false);
            ArrangeDetails(345);
            var restore = Descendants<PreviewButton>(view.MemberReadingControls).ToArray();
            Assert.Equal(["仅本次试读", "始终读取"], restore.Select(b => b.Content as string));
            Assert.All(restore, button => Assert.True(button.ActualWidth > 0));
            Render(root, "reading-bound-restore", 345, 570, 1);
            // A fresh cable reading must repaint the battery without replacing
            // the buttons under the pointer or losing keyboard focus.
            vm.Display(WithCableInUse(disabled, 16), Now.AddSeconds(1), false);
            ArrangeDetails(345);
            Assert.Equal(16, vm.Selected?.Percent);
            Assert.Same(restore[0], Descendants<PreviewButton>(view.MemberReadingControls).First());
            Click(restore[0]);
            Click(restore[1]);
            Assert.Equal(6, intents.Count);
            Assert.True(intents[^1].Enable && intents[^1].Remember);
            Assert.Equal(KeyboardModes.Radio.Id, intents[^1].Channel);
            vm.SetAutomaticReading(true, writable: false);
            ArrangeDetails(345);
            Assert.Equal("仅本次试读", Assert.Single(Descendants<PreviewButton>(view.MemberReadingControls)).Content);
            var calls = new List<(string, string?)>();
            vm.Requested += (command, id) => calls.Add((command, id));
            vm.Navigate();
            vm.Display(WithCableInUse(ReadingRadio(ReadingMode.Remembered, true)), Now, false);
            vm.OpenDriver.Execute(KeyboardModes.Radio.Id);
            Assert.True(vm.FocusDriver);
            view = ArrangeDetails(345);
            var choices = Descendants<System.Windows.Controls.Button>(view.DriverInterfaces).ToArray();
            Assert.Equal(2, choices.Length);
            Assert.All(choices, button => Assert.True(button.ActualWidth > 0 && button.IsEnabled));
            var picked = Assert.Single(choices, button =>
                button.CommandParameter is DriverInterface c && c.ChannelId == KeyboardModes.Radio.Id);
            var old = picked.CommandParameter;
            Click(picked);
            Assert.Contains(("driver-interface", KeyboardModes.Radio.Id), calls);
            calls.Clear();
            vm.Display(WithCableInUse(disabled), Now, false);
            vm.OpenDriverInterface.Execute(old);
            Assert.DoesNotContain(calls, call => call.Item1 == "driver-interface");
            Assert.Contains("连接已变化", vm.Notice);
            vm.Message("");
            var direct = Assert.Single(Descendants<DriverButton>(ArrangeDetails(345).DriverSection),
                button => button.CommandParameter as string == "driver");
            direct.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseDownEvent });
            var next = WithCableInUse(disabled);
            vm.Display([next[0] with { Options = new(DriverUrl: "https://changed.example/") }], Now, false);
            ArrangeDetails(345);
            Click(direct);
            Assert.DoesNotContain(calls, call => call.Item1 == "driver");
            Assert.Contains("重新确认", vm.Notice);
            direct.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseUpEvent });
        }
        finally { window.Close(); }
    }
}
