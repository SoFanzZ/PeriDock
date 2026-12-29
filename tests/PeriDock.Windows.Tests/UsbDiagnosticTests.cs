using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static DeviceCard UsbFixture(UsbBatteryProperty property, string handle = "fake-key")
    {
        var device = KeyboardModes.Cable with { Connection = LinkState.Online, UsbProperty = property,
            Interfaces = [new(handle, 0x1234, 0x5678, 0x0001, 0, 1, 6, 9, 2, 0)] };
        return Assert.Single(DeviceLayout.Cards([new(device, LinkState.Online, Failure.Unsupported, [], [], false)], new()));
    }

    [Theory]
    [InlineData(UsbBatteryProperty.Conflicting, "不一致")]
    [InlineData(UsbBatteryProperty.Invalid, "超出范围")]
    [InlineData(UsbBatteryProperty.Missing, "未提供")]
    [InlineData(UsbBatteryProperty.NotUsed, "未采用")]
    [InlineData(UsbBatteryProperty.Available, "已提供")]
    public void UsbDiagnosticSummaryIsIndependentOfDisplayedPercentage(UsbBatteryProperty state, string expected)
    {
        var card = UsbFixture(state);
        var row = new DeviceRow(card, Now);
        Assert.Contains(expected, row.UsbSystemCheck);
        Assert.Contains("未找到", row.UsbStandardCheck);
        Assert.Null(row.Percent);
        Assert.Empty(row.Value);
        var channel = card.Active with { Device = card.Device with { StandardBatteryPreview = true, PreviewProtocol = true } };
        row.Update(card with { Active = channel, Channels = [channel] }, Now);
        Assert.Contains("试读", row.UsbStandardCheck);
        Assert.Null(row.Percent);
        Assert.False(new DeviceRow(Fixture()[1], Now).ShowUsbChecks);
    }

    [Fact]
    public void DedicatedInputIsDescribedAsAPassiveWindow()
    {
        var card = UsbFixture(UsbBatteryProperty.Missing);
        var channel = card.Active with
        {
            Device = card.Device with { StandardBatteryPreview = true, PreviewProtocol = true,
                Method = BatteryMethod.PassiveReport },
            PreviewEnabled = true, ReadingMode = ReadingMode.Automatic
        };
        var row = new DeviceRow(card with { Active = channel, Channels = [channel] }, Now);
        Assert.Contains("独立电量上报", row.UsbStandardCheck);
        Assert.Contains("不发送指令", row.ReadingHint(true));
    }

    [Fact]
    public void CompatibilityShortcutDoesNotAuthorizeOtherReportsOrRetainChangedInterfaces()
    {
        var vm = new PanelViewModel();
        var current = UsbFixture(UsbBatteryProperty.Missing);
        vm.Display([current], Now, false);
        vm.Open(current.Id);
        Assert.True(vm.PreviewCurrentUsb(current, new(10, 0), Failure.None, Failure.None, Now));
        Assert.True(vm.InspectDevice && vm.CompatibilityPreview && vm.PreviewVisible);
        Assert.False(vm.IncludeHardware || vm.GeneralDiagnostic);
        Assert.Contains("1234:5678", vm.DiagnosticPreview);
        Assert.DoesNotContain("fake-key", vm.DiagnosticPreview);
        var changed = UsbFixture(UsbBatteryProperty.Missing, "new-device");
        Assert.False(vm.PreviewCurrentUsb(changed, new(10, 0), Failure.None, Failure.None, Now));
        Assert.False(vm.IncludeHardware || vm.PreviewVisible || vm.CompatibilityPreview);
        Assert.True(vm.GeneralDiagnostic);
        Assert.True(vm.PreviewCurrentUsb(current, new(10, 0), Failure.None, Failure.None, Now));
        vm.InspectDevice = false;
        Assert.False(vm.IncludeHardware || vm.PreviewVisible || vm.CompatibilityPreview);
    }

    [Fact]
    public void SwitchingUsbInterfacesOrClosingTheDiagnosticRevokesHardwareConsent()
    {
        var vm = new PanelViewModel();
        var original = UsbFixture(UsbBatteryProperty.Missing);
        vm.Display([original], Now, false);
        vm.Open(original.Id);
        vm.InspectDevice = vm.IncludeHardware = true;
        vm.SetDiagnostic("previous-report");
        vm.Display([UsbFixture(UsbBatteryProperty.Missing)], Now.AddSeconds(1), false);
        Assert.True(vm.IncludeHardware && vm.PreviewVisible);
        vm.Display([UsbFixture(UsbBatteryProperty.Missing, "replacement")], Now.AddSeconds(2), false);
        Assert.False(vm.IncludeHardware || vm.PreviewVisible);
        vm.IncludeHardware = true;
        vm.SetDiagnostic("another-report");
        vm.InspectDevice = false;
        Assert.False(vm.IncludeHardware || vm.PreviewVisible);
        vm.InspectDevice = vm.IncludeHardware = true;
        vm.SetDiagnostic("last-report");
        vm.Display([], Now.AddSeconds(3), false);
        Assert.False(vm.IncludeHardware || vm.PreviewVisible);
    }

    [Theory]
    [InlineData(Failure.Busy, UsbMatch.Unknown, false, false, "被占用", "关闭")]
    [InlineData(Failure.Unsupported, UsbMatch.Ambiguous, false, false, "多个候选", "查找 USB")]
    [InlineData(Failure.Unsupported, UsbMatch.LayoutMismatch, false, false, "规格不同", "修订")]
    [InlineData(Failure.PreviewDisabled, UsbMatch.Preview, true, false, "手动启用", "监听")]
    [InlineData(Failure.Timeout, UsbMatch.Preview, true, true, "已在监听", "不会")]
    [InlineData(Failure.PreviewDisabled, UsbMatch.Preview, false, false, "手动启用", "试读")]
    public void SelfCheckGuidanceFollowsOnlyTheActiveChannel(Failure error, UsbMatch match, bool passive,
        bool enabled, string access, string hint)
    {
        var usb = UsbFixture(UsbBatteryProperty.Missing);
        var ep = usb.Device with { UsbMatch = match, ListenOnly = passive, PreviewProtocol = match == UsbMatch.Preview };
        var c = usb.Active with { Device = ep, Error = error, PreviewEnabled = enabled };
        var row = new DeviceRow(usb with { Active = c, Channels = [c] }, Now);
        Assert.Contains(access, row.Check.Access);
        Assert.Contains(hint, row.Check.Next);
        Assert.DoesNotContain("%", row.Check.ToString());
    }

    [Fact]
    public void UncertainOwnersHaveACheckableReasonInsteadOfARetryLoop()
    {
        var usb = UsbFixture(UsbBatteryProperty.Conflicting);
        var channel = usb.Active with { Device = usb.Device with { UsbMatch = UsbMatch.Ambiguous } };
        var row = new DeviceRow(usb with { Active = channel, Channels = [channel] }, Now);
        Assert.Empty(row.Value);
        Assert.Equal("电量归属待确认", row.Status);
        Assert.Contains("查找 USB", row.Explanation);
        Assert.Equal(row.Status, row.Check.Result);
        Assert.False(row.CanRetry);
        Assert.False(row.CanStartOrStopPreview);
    }

    [Fact]
    public void DiagnosisDescribesOnlyTheCurrentWindowsFallback()
    {
        var ep = KeyboardModes.Ble with { Connection = LinkState.Online, SystemPercent = 62 };
        RecordedCell[] current = [new(new(Cell.Main, 62, null, Origin.Windows, Now, null), Now)];
        var channel = new ChannelView(ep, LinkState.Online, Failure.None, current, current, false)
            { DirectReadError = Failure.AccessDenied };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([channel], new())), Now);
        Assert.Equal("62%", row.Value);
        Assert.Equal("已收到百分比", row.Check.Result);
        Assert.Contains("访问受限", row.Check.Next);
        Assert.Contains("Windows", row.Check.Next);
        row.Update(Assert.Single(DeviceLayout.Cards([channel with { DirectReadError = Failure.None }], new())), Now);
        Assert.DoesNotContain("访问受限", row.Check.Next);
        row.Update(Assert.Single(DeviceLayout.Cards([channel with { State = LinkState.Offline, Current = [] }], new())), Now);
        Assert.Empty(row.Value);
        Assert.DoesNotContain("访问受限", row.Check.Next);
    }

    [Theory]
    [InlineData(UsbBatteryProperty.Invalid, "超出范围")]
    [InlineData(UsbBatteryProperty.Conflicting, "不一致")]
    public void SelfCheckReportsQuarantinedWindowsBattery(UsbBatteryProperty value, string reason)
    {
        var row = new DeviceRow(UsbFixture(value), Now);
        Assert.Contains(reason, row.Check.Result);
        Assert.DoesNotContain("%", row.Check.ToString());
    }

    [Fact]
    public void ManualComparisonNeverIncludesIdentifiersOrMutatesJsonAndExpiresWithScope()
    {
        var vm = new PanelViewModel();
        var card = UsbFixture(UsbBatteryProperty.Missing);
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.Comparing = true;
        Assert.Null(vm.Comparison);
        vm.InspectDevice = true;
        vm.Comparing = true;
        var note = Assert.IsType<ComparisonNote>(vm.Comparison);
        Assert.False(note.HasPreview);
        note.Second = "0";
        note.OfficialSecond = "100";
        note.Recovery = "3600";
        string preview = vm.VerifiedComparison(card)!;
        Assert.Contains("PeriDock 0%，官方 100%", preview);
        Assert.Contains("3600 秒", preview);
        Assert.DoesNotContain(card.Title, preview);
        Assert.DoesNotContain("1234:5678", preview);
        Assert.Empty(vm.DiagnosticPreview);
        foreach (string invalid in new[] { "101", "2+1", "-1", " 0", "9％", "1\n", "٠", "0\0" })
        {
            note.First = invalid;
            Assert.True(note.HasError);
            Assert.Null(vm.VerifiedComparison(card));
        }
        note.First = "89";
        note.Official = 2;
        Assert.Empty(note.OfficialSecond);
        Assert.DoesNotContain("100%", vm.VerifiedComparison(card));
        note.Recovery = "3601";
        Assert.True(note.HasError);
        note.Recovery = "";
        var rePaired = card.Active with { Device = card.Device with { Label = "Another keyboard" } };
        Assert.Null(vm.VerifiedComparison(card with { Active = rePaired, Channels = [rePaired] }));
        var other = UsbFixture(UsbBatteryProperty.Missing, "changed");
        Assert.Null(vm.VerifiedComparison(other));
        vm.Display([other], Now, false);
        Assert.Null(vm.Comparison);
        vm.Comparing = true;
        Assert.Empty(vm.Comparison!.Preview);
        vm.InspectDevice = false;
        Assert.Null(vm.Comparison);
    }

    private static void CheckNode75Guide(PanelViewModel vm, DependencyObject root, Action<string, double, int> layout)
    {
        var radio = KeyboardModes.Node75Radio(Now);
        vm.Display([radio], Now, false);
        vm.Open(radio.Id);
        layout("node75-radio", 1.5, 400);
        var details = Assert.Single(Descendants<DeviceDetails>(root));
        var guide = details.Node75Indicator;
        Assert.InRange(guide.ActualHeight, 32, 63);
        var show = Assert.Single(Descendants<System.Windows.Controls.Primitives.ToggleButton>(guide));
        Assert.False(show.IsChecked);
        show.IsChecked = true;
        layout("node75-expanded", 1.5, 400);
        Assert.InRange(guide.ActualHeight, 70, 205);
        Assert.Contains(Descendants<TextBlock>(guide), t => t.Text.Contains("反斜杠", StringComparison.Ordinal));
        vm.Theme = ThemePalette.For(ColorTheme.Graphite);
        layout("node75-narrow", 2, 345);
        Assert.Equal(5, Descendants<TextBlock>(guide).Count(t => t.Text.EndsWith('%') && t.ActualWidth > 30));
        show.IsChecked = false;
        vm.InspectDevice = true;
        layout("node75-diagnosis", 1, 345);
        Assert.IsType<DeviceCheck>(details.SelfCheck.Content);
        details.DetailsScroll.ScrollToVerticalOffset(details.SelfCheck.TranslatePoint(default, details.DetailSections).Y - 10);
        layout("node75-selfcheck", 1.5, 345);
        Assert.Contains(Descendants<TextBlock>(details.SelfCheck), t => t.Text == "此修订未返回电量");
        Assert.Contains("键盘点阵", ((DeviceCheck)details.SelfCheck.Content).Next);
        Assert.False(vm.Selected!.CanRetry);
        Assert.Equal(3, details.ConnectionChecks.Items.Count);
        details.DetailsScroll.ScrollToVerticalOffset(details.ConnectionChecks.TranslatePoint(default, details.DetailSections).Y - 8);
        layout("node75-connections", 1.5, 345);
        Assert.Contains(Descendants<TextBlock>(details.ConnectionChecks), t => t.Text == "同修订实测受阻");
        vm.InspectDevice = false;
        details.DetailsScroll.ScrollToHome();
        vm.Display([KeyboardModes.Node75Radio(Now, bluetooth: true)], Now, false);
        layout("node75-bluetooth", 1, 345);
        Assert.Empty(details.ConnectionChecks.Items);
        Assert.Null(guide.Content);
        Assert.Empty(Descendants<TextBlock>(guide));
        vm.Display([KeyboardModes.WiredOnly()], Now, false);
        layout("node75-wired", 1, 345);
        Assert.NotNull(guide.Content);
        vm.Navigate();
    }

    private static void CheckUsbDiagnosis(PanelViewModel vm, DependencyObject root, Action<string, double, int> layout)
    {
        var usb = UsbFixture(UsbBatteryProperty.Conflicting);
        vm.Navigate();
        vm.Display([usb], Now, false, [KeyboardModes.RememberedRadio()]);
        vm.Open(usb.Id);
        vm.InspectDevice = true;
        layout("usb-checks", 1, 345);
        var details = Assert.Single(Descendants<DeviceDetails>(root));
        Assert.Equal(Visibility.Visible, details.BindingShortcut.Visibility);
        Assert.Equal(Visibility.Visible, details.UsbChecks.Visibility);
        Assert.Contains(Descendants<TextBlock>(details), t => t.Text.Contains("1234:5678", StringComparison.Ordinal));
        Assert.False(details.HardwareConsent.IsChecked);
        Assert.True(details.HardwareConsent.ActualWidth > 0);
        Assert.False(vm.IncludeHardware);
        details.DetailsScroll.ScrollToVerticalOffset(details.UsbChecks.TranslatePoint(default, details.DetailSections).Y - 12);
        layout("usb-privacy", 1, 345);
        Assert.True(details.HardwareConsent.ActualWidth <= details.DetailsScroll.ActualWidth - 32);
        Assert.True(vm.PreviewCurrentUsb(usb, new(10, 0), Failure.None, Failure.None, Now));
        layout("usb-current-report", 1, 345);
        // This visual tree is measured off-screen without a presentation source.
        Assert.Equal(Visibility.Visible, details.DiagnosticPanel.Visibility);
        Assert.Equal(Visibility.Visible, details.FeedbackForm.Visibility);
        Assert.True(details.DiagnosticPanel.ActualHeight > 0 && details.FeedbackForm.ActualWidth > 0);
        Assert.Equal(Visibility.Collapsed, ((StackPanel)details.HardwareConsent.Parent).Visibility);
        Assert.True(details.UsbReport.ActualWidth <= details.DetailsScroll.ActualWidth - 32);
        vm.Comparing = true;
        var note = Assert.IsType<ComparisonNote>(vm.Comparison);
        note.Official = 1;
        note.First = "65";
        note.OfficialFirst = "64";
        note.Recovery = "12";
        layout("usb-comparison-open", 1, 345);
        details.DetailsScroll.ScrollToVerticalOffset(details.ComparisonPanel.TranslatePoint(default, details.DetailSections).Y - 8);
        layout("usb-comparison", 1.5, 345);
        Assert.Equal(5, Descendants<TextBox>(details.ComparisonPanel).Count(b => b.ActualWidth > 50));
        Assert.Contains(Descendants<Button>(details.ComparisonPanel), b => b.Content as string == "复制对照文字" && b.Command != null);
        vm.Comparing = false;
        vm.SetDiagnostic("");
        details.BindingShortcut.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        layout("usb-bind-shortcut", 1, 345);
        var y = details.MergeTarget.TranslatePoint(default, details.DetailsScroll).Y;
        Assert.InRange(y, 0, details.DetailsScroll.ViewportHeight - details.MergeTarget.ActualHeight);
        Assert.Null(vm.MergeId);
        Assert.False(vm.HasDraft);
    }
}
