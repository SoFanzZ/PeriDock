using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

// Only in-memory status views and commands. These tests do not open a device.
public sealed partial class DesktopTests
{
    private static ChannelView ReadingRadio(ReadingMode mode, bool enabled, bool listen = false) =>
        new(KeyboardModes.Radio with { PreviewProtocol = true, ListenOnly = listen }, LinkState.Unknown,
            enabled ? Failure.Pending : Failure.PreviewDisabled, [], [], false, enabled)
        {
            ReadingMode = mode, CanRememberReading = mode != ReadingMode.Remembered,
            AutomaticCandidate = mode == ReadingMode.Automatic
        };

    private static IReadOnlyList<DeviceCard> WithCableInUse(ChannelView radio, int percent = 67)
    {
        var settings = new Preferences();
        settings.Groups[KeyboardModes.Radio.Id] = settings.Groups[KeyboardModes.Cable.Id] = KeyboardModes.Radio.Id;
        var cells = new RecordedCell[] { new(new(Cell.Main, percent, null, Origin.VendorHid, Now, Now), Now) };
        var cable = new ChannelView(KeyboardModes.Cable, LinkState.Online, Failure.None, cells, cells, false);
        return DeviceLayout.Cards([cable, radio], settings);
    }

    [Theory]
    [InlineData(ReadingMode.Manual, false)]
    [InlineData(ReadingMode.Manual, true)]
    [InlineData(ReadingMode.Protected, false)]
    [InlineData(ReadingMode.Disabled, false)]
    public void RememberRequiresExplicitCurrentChoiceAndWritableSettings(ReadingMode mode, bool enabled)
    {
        var vm = new PanelViewModel();
        var intents = new List<PreviewIntent>();
        vm.PreviewRequested += intents.Add;
        var radio = ReadingRadio(mode, enabled, listen: true);
        vm.Display(DeviceLayout.Cards([radio], new()), Now, false);
        vm.Open(radio.Device.Id);
        var row = Assert.IsType<DeviceRow>(vm.Selected);
        Assert.True(vm.ShowRememberReading);
        Assert.Equal("始终监听", row.RememberAction);
        Assert.Equal(enabled ? "停止监听电量" : "仅本次监听", row.PreviewAction);
        if (mode is ReadingMode.Disabled or ReadingMode.Protected)
        {
            Assert.Contains("停用", row.Check.Access);
            Assert.Contains("停用", Assert.Single(row.ConnectionChecks).Support);
        }
        vm.ChangePreview.Execute(row.PreviewChange);
        Assert.False(Assert.Single(intents).Remember);
        Assert.Equal(!enabled, intents[0].Enable);
        var keep = row.RememberChange;
        vm.ChangePreview.Execute(keep);
        Assert.Equal(2, intents.Count);
        Assert.True(intents[1].Remember && intents[1].Enable);
        vm.ChangePreview.Execute(keep with { Session = keep.Session + 1 });
        vm.ChangePreview.Execute(keep with { Enable = false });
        vm.ChangePreview.Execute(keep with { Slot = 1 });
        vm.SetAutomaticReading(false, writable: false);
        Assert.False(vm.ShowRememberReading);
        vm.ChangePreview.Execute(keep);
        Assert.Equal(2, intents.Count);
        vm.SetAutomaticReading(false, writable: true);
        vm.Display(DeviceLayout.Cards([radio with { CanRememberReading = false }], new()), Now, false);
        Assert.False(vm.ShowRememberReading);
        vm.ChangePreview.Execute(keep);
        Assert.Equal(2, intents.Count);
    }

    [Theory]
    [InlineData(ReadingMode.Automatic, true)]
    [InlineData(ReadingMode.Remembered, true)]
    [InlineData(ReadingMode.Automatic, false)]
    [InlineData(ReadingMode.Remembered, false)]
    public void PersistentChoiceCanBeStoppedDuringWatcherInterruptionOrAfterCableTakesOver(ReadingMode mode, bool enabled)
    {
        var vm = new PanelViewModel();
        var intents = new List<PreviewIntent>();
        vm.PreviewRequested += intents.Add;
        var radio = ReadingRadio(mode, enabled) with { InterruptedBy = PreviewStop.Watcher };
        vm.Display(DeviceLayout.Cards([radio], new()), Now, false);
        vm.Open(radio.Device.Id);
        var row = Assert.IsType<DeviceRow>(vm.Selected);
        Assert.False(vm.ShowRememberReading);
        Assert.Empty(row.TrialStopped);
        Assert.Equal("停用自动读取", row.PreviewAction);
        Assert.True(row.CanStartOrStopPreview);
        Assert.Contains("重新连接", vm.ReadingHint);
        Assert.Empty(row.OtherReadingActions);
        vm.ChangePreview.Execute(row.PreviewChange);
        var previous = Assert.Single(intents);
        Assert.False(previous.Enable);
        vm.Display(WithCableInUse(radio), Now, false);
        var cable = Assert.IsType<DeviceRow>(vm.Selected);
        Assert.Equal(KeyboardModes.Cable.Id, cable.Card.Device.Id);
        Assert.False(cable.Preview);
        var stop = Assert.Single(cable.OtherReadingActions);
        Assert.Contains("2.4G", stop.Connection);
        Assert.Equal(KeyboardModes.Radio.Id, stop.Intent.Channel);
        Assert.False(stop.Intent.Enable);
        vm.ChangePreview.Execute(previous);
        vm.ChangePreview.Execute(stop.Intent with { Enable = true });
        vm.ChangePreview.Execute(stop.Intent with { Remember = true });
        Assert.Single(intents);
        vm.ChangePreview.Execute(stop.Intent);
        Assert.Equal(2, intents.Count);
        vm.Display(WithCableInUse(radio with { Discovered = false }), Now, false);
        Assert.Empty(vm.Selected!.OtherReadingActions);
        vm.ChangePreview.Execute(stop.Intent);
        Assert.Equal(2, intents.Count);
    }

    [Fact]
    public void ActionsOnTheBoundMemberRespectReadOnlyModeAndNeverRetarget()
    {
        var vm = new PanelViewModel();
        var intents = new List<PreviewIntent>();
        vm.PreviewRequested += intents.Add;
        var radio = ReadingRadio(ReadingMode.Disabled, false, listen: true) with
        {
            Device = KeyboardModes.Radio with { PreviewProtocol = true, ListenOnly = true, UsbMatch = UsbMatch.Preview }
        };
        vm.Display(WithCableInUse(radio), Now, false);
        vm.Open(KeyboardModes.Radio.Id);
        var row = Assert.Single(vm.BoundReadingControls);
        Assert.Contains("2.4G", row.Connection);
        Assert.Contains("停用", row.Description);
        var once = Assert.Single(row.Buttons, b => !b.Intent.Remember);
        var keep = Assert.Single(row.Buttons, b => b.Intent.Remember);
        Assert.Equal("仅本次监听", once.Action);
        Assert.Equal("始终监听", keep.Action);
        vm.Alias = "编辑中";
        vm.ChangePreview.Execute(keep.Intent);
        Assert.Equal(radio.Device.Id, Assert.Single(intents).Channel);
        Assert.Equal("编辑中", vm.Alias);
        vm.SetAutomaticReading(false, writable: false);
        Assert.Equal(once.Intent, Assert.Single(Assert.Single(vm.BoundReadingControls).Buttons).Intent);
        vm.ChangePreview.Execute(keep.Intent);
        vm.ChangePreview.Execute(once.Intent);
        Assert.Equal(2, intents.Count);
        vm.SetAutomaticReading(true, writable: true);
        foreach (var excluded in new[]
        {
            radio with { Discovered = false }, radio with { BusReleased = true },
            radio with { Paused = true }, radio with { Device = radio.Device with { ReceiverSlots = 2 } },
            radio with { Device = radio.Device with { UsbMatch = UsbMatch.LayoutMismatch } },
            radio with { Device = radio.Device with { DiscoveryError = Failure.AccessDenied } },
            radio with { Device = radio.Device with { UsbMatch = UsbMatch.IdentificationOnly, PreviewProtocol = false } }
        })
        {
            vm.Display(WithCableInUse(excluded), Now, false);
            Assert.Empty(vm.BoundReadingControls);
            vm.ChangePreview.Execute(keep.Intent);
            vm.ChangePreview.Execute(once.Intent);
            Assert.Equal(2, intents.Count);
        }
    }

    [Fact]
    public void AReceiverSlotHasOnlyOneStopControlEvenIfItsSiblingIsBound()
    {
        var radio = ReadingRadio(ReadingMode.Manual, true);
        var first = radio with
        {
            Device = radio.Device with { ReceiverSlots = 2 },
            CanRememberReading = false, EnabledSlots = 3, State = LinkState.Online
        };
        var second = first with
        {
            Device = first.Device with { Key = first.Device.Key with { Slot = 2 } },
            State = LinkState.Unknown
        };
        var settings = new Preferences();
        settings.Groups[second.Device.Id] = settings.Groups[first.Device.Id] = first.Device.Id;
        var card = Assert.Single(DeviceLayout.Cards([first, second], settings));
        var row = new DeviceRow(card, Now);
        Assert.True(row.MultiSlot);
        Assert.Empty(row.OtherReadingActions);
        Assert.False(row.AcceptsPreview(Assert.Single(PreviewIntent.OtherStops(card))));
        Assert.True(row.AcceptsPreview(PreviewIntent.From(card, 2)));
    }

    [Fact]
    public void AutomaticReadingOnlyRequestsActualChangesOutsideRestore()
    {
        var vm = new PanelViewModel();
        var actions = new List<string>();
        vm.Requested += (action, _) => actions.Add(action);
        Assert.True(vm.AutomaticReading);
        vm.SetAutomaticReading(false, writable: true);
        vm.AutomaticReading = false;
        vm.BackupBusy = true;
        vm.AutomaticReading = true;
        Assert.Empty(actions);
        vm.BackupBusy = false;
        vm.AutomaticReading = true;
        vm.SetAutomaticReading(true, writable: true);
        vm.AutomaticReading = false;
        Assert.Equal(["auto-reading-on", "auto-reading-off"], actions);
        vm.SyncAutomaticReading(false);
        Assert.False(vm.AutomaticReading);
        Assert.Contains("上限", vm.Notice);
        Assert.Equal(2, actions.Count);
        vm.SetAutomaticReading(false, writable: false);
        Assert.Contains("只读", vm.AutomaticReadingHelp);
    }
}
