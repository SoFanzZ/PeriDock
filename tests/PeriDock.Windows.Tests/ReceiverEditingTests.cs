using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

// Model-only handoffs. No Windows device queries or real peripheral state.
public sealed class ReceiverEditingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;
    private static readonly Endpoint Slot = KeyboardModes.Radio with { ReceiverSlots = 6, PreviewProtocol = true };
    private static IReadOnlyList<DeviceCard> Cards(string? owner, bool enabled, bool cableOnline = true)
    {
        var radio = Slot with { Key = Slot.Key with { Child = owner } };
        var cells = new RecordedCell[] { new(new(Cell.Main, 55, null, Origin.VendorHid, Now, Now), Now) };
        var selected = new ChannelView(radio, LinkState.Unknown, Failure.PreviewDisabled, [], [], false, enabled)
            { EnabledSlots = enabled ? 1 : 0 };
        var cable = cableOnline ? new ChannelView(KeyboardModes.Cable, LinkState.Online, Failure.None, cells, cells, false)
            : new ChannelView(KeyboardModes.Cable, LinkState.Offline, Failure.Disconnected, cells, [], false);
        return DeviceLayout.Cards([selected, cable], new());
    }

    [Fact]
    public void AManuallyLinkedSingleReceiverKeepsTheEditorOnlyDuringFirstIdentification()
    {
        IReadOnlyList<DeviceCard> Joined(string? child)
        {
            var radio = Slot with { ReceiverSlots = 0, PreviewProtocol = false, UsbMatch = UsbMatch.VerifiedPath,
                Key = Slot.Key with { Child = child } };
            var settings = new Preferences();
            settings.Groups[radio.Id] = settings.Groups[KeyboardModes.Cable.Id] = radio.Id;
            ChannelView View(Endpoint device) => new(device, LinkState.Offline, Failure.Disconnected, [], [], false);
            return DeviceLayout.Cards([View(KeyboardModes.Cable), View(radio)], settings);
        }
        var vm = new PanelViewModel();
        var confirmed = Joined(new string('B', 32));
        vm.Display(Joined(null), Now, false);
        vm.OfferUndo(Slot.Id);
        vm.BeginRename.Execute(Slot.Id);
        var draft = Assert.IsType<DeviceRename>(vm.Renaming?.Rename);
        draft.Text = "继续输入";
        vm.Display(confirmed, Now, false);
        Assert.Same(draft, vm.Renaming?.Rename);
        Assert.Equal(confirmed[0].Id, vm.LastBoundId);
        string? id = null;
        vm.Requested += (command, key) => { if (command == "rename") id = key; };
        draft.Save.Execute(null);
        Assert.Equal(confirmed[0].Id, id);
        vm.Display(Joined(new string('C', 32)), Now, false);
        Assert.Null(vm.Renaming);
        vm.Display(Joined(null), Now, false);
        vm.Open(Slot.Id);
        vm.Low = "35";
        vm.Display(confirmed, Now, false);
        Assert.Equal(confirmed[0].Id, vm.Selected?.Id);
        Assert.Equal("35", vm.Low);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APlaceholderDoesNotReplaceAnExistingGroupDraftOrOverwriteItsUntouchedSettings(bool bluetoothOwner)
    {
        var radio = KeyboardModes.Radio with { Label = "测试键盘", UsbMatch = UsbMatch.Preview,
            Interfaces = [new("radio", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        var old = new ChannelKey(radio.BusId, LinkKind.Usb).Id;
        var cfg = new DeviceSettings("工作键盘", 16, Muted: true, Low: 42, Critical: 13,
            DriverUrl: "https://example.org/old", ChargeTarget: 80);
        IReadOnlyList<DeviceCard> Cards(bool complete)
        {
            string id = complete ? radio.Id : old;
            var p = new Preferences();
            string owner = bluetoothOwner ? KeyboardModes.Ble.Id : id;
            p.Groups[KeyboardModes.Ble.Id] = p.Groups[id] = owner;
            p.Devices[owner] = cfg;
            var second = complete ? radio : radio with { Label = null, UsbMatch = UsbMatch.LayoutMismatch };
            return DeviceLayout.Cards([new(KeyboardModes.Ble, LinkState.Online, Failure.None, [], [], false),
                new(second, LinkState.Unknown, Failure.Unsupported, [], [], false)], p);
        }
        string original = bluetoothOwner ? KeyboardModes.Ble.Id : old;
        string upgraded = bluetoothOwner ? KeyboardModes.Ble.Id : radio.Id;
        foreach (var selected in new[] { original, radio.Id })
        {
            var vm = new PanelViewModel();
            vm.Display(Cards(false), Now, false);
            vm.Open(selected);
            vm.OfferUndo(original);
            vm.Alias = "正在输入";
            vm.Display(Cards(true), Now, false);
            Assert.Equal(upgraded, vm.Selected?.Id);
            Assert.Equal(upgraded, vm.LastBoundId);
            Assert.True(vm.TryEdit(out var next));
            Assert.Equal(cfg with { Alias = "正在输入" }, next);
        }
    }

    [Fact]
    public void UpgradingTheSameBoundUsbKeepsEditsAndUndoButAnotherBusDoesNot()
    {
        var cable = KeyboardModes.Cable with { Label = "测试键盘",
            Interfaces = [new("kbd", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        var usb = cable with { Key = new(cable.BusId, LinkKind.Usb), Label = null };
        IReadOnlyList<DeviceCard> Joined(Endpoint primary)
        {
            var settings = new Preferences();
            settings.Groups[primary.Id] = settings.Groups[KeyboardModes.Ble.Id] = primary.Id;
            ChannelView View(Endpoint device) => new(device, LinkState.Offline, Failure.Disconnected, [], [], false);
            return DeviceLayout.Cards([View(KeyboardModes.Ble), View(primary)], settings);
        }
        var vm = new PanelViewModel();
        vm.Display(Joined(usb), Now, false);
        vm.Open(usb.Id);
        vm.OfferUndo(usb.Id);
        vm.Alias = "绑定后正在输入";
        vm.Low = "41";
        vm.Display(Joined(cable), Now, false);
        Assert.Equal(cable.Id, vm.Selected?.Id);
        Assert.Equal(cable.Id, vm.LastBoundId);
        Assert.Equal("绑定后正在输入", vm.Alias);
        Assert.Equal("41", vm.Low);
        var other = cable with { Key = new("another", LinkKind.Cable) };
        vm.Display(Joined(other), Now, false);
        Assert.Null(vm.Selected);
        vm.Open(other.Id);
        Assert.NotEqual("绑定后正在输入", vm.Alias);
        Assert.NotEqual("41", vm.Low);
    }

    [Fact]
    public void PendingSlotOffersGuidanceAndCannotStealDraftOrPreventAStop()
    {
        var vm = new PanelViewModel();
        var requests = new List<PreviewIntent>();
        vm.PreviewRequested += requests.Add;
        vm.Display(Cards(null, false), Now, false);
        vm.Open(KeyboardModes.Cable.Id);
        Assert.Empty(vm.Others);
        Assert.Contains("试读", vm.ConnectionHelp);
        vm.Open(Slot.Id);
        Assert.False(vm.CanMerge);
        vm.Low = "35";
        vm.Alias = "保留这份输入";
        vm.ChangePreview.Execute(vm.Selected!.ReceiverChoices[0].Action);
        Assert.Empty(requests);
        Assert.True(vm.HasDraft);
        Assert.Contains("保存", vm.Notice);
        vm.Display(Cards(null, true), Now, false);
        vm.ChangePreview.Execute(vm.Selected!.ReceiverChoices[0].Action);
        Assert.False(Assert.Single(requests).Enable);
        Assert.Equal("35", vm.Low);
        Assert.Equal("保留这份输入", vm.Alias);
    }

    [Fact]
    public void FirstIdentityStaysInDetailsAndChangedOwnerCannotSeeOldDraft()
    {
        var vm = new PanelViewModel();
        vm.Display(Cards(null, false), Now, false);
        vm.Open(Slot.Id);
        string token = new('A', 32);
        string owner = (Slot.Key with { Child = token }).Id;
        vm.Display(Cards(token, true), Now, false);
        Assert.Equal(owner, vm.Selected?.Id);
        Assert.True(vm.CanMerge);
        vm.Low = "35";
        vm.Alias = "原来的键盘";
        string replacement = new('B', 32);
        vm.Display(Cards(replacement, false), Now, false);
        Assert.True(vm.Home);
        Assert.Contains("暂存", vm.Notice);
        vm.Open((Slot.Key with { Child = replacement }).Id);
        Assert.Equal("", vm.Alias);
        Assert.Equal("20", vm.Low);
        Assert.False(vm.HasDraft);
        vm.Display(Cards(token, false), Now, false);
        vm.Open(owner);
        Assert.Equal("原来的键盘", vm.Alias);
        Assert.Equal("35", vm.Low);
        Assert.True(vm.HasDraft);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RenameSurvivesDisconnectUntilSaveOrCancel(bool save, bool searching)
    {
        var vm = new PanelViewModel();
        vm.Display(Cards(null, false), Now, false);
        var offline = vm.Sections.Single(s => s.Group == PanelGroup.Disconnected);
        offline.Expanded = false;
        if (searching)
        {
            Assert.True(vm.BeginSearch());
            vm.SearchText = "有线";
        }
        var editSection = vm.Sections.Single(s => s.Rows.Any(r => r.Id == KeyboardModes.Cable.Id));
        vm.BeginRename.Execute(KeyboardModes.Cable.Id);
        var row = Assert.IsType<DeviceRow>(vm.Renaming);
        var editor = Assert.IsType<DeviceRename>(row.Rename);
        editor.Text = "我的键盘";
        for (int i = 0; i < 5; i++)
        {
            vm.Display(Cards(null, false, i % 2 == 1), Now, false);
            Assert.Same(editor, row.Rename);
            Assert.Contains(row, editSection.Rows);
        }
        Assert.False(row.Online);
        Assert.Null(row.Card.Percent);
        Assert.False(offline.Expanded);
        if (save)
        {
            string? name = null;
            Assert.True(vm.CommitRename(row.Id, row.Card, (_, options) => { name = options.Alias; return true; }));
            Assert.Equal("我的键盘", name);
        }
        else editor.Cancel.Execute(null);
        Assert.Null(row.Rename);
        if (!searching)
        {
            Assert.DoesNotContain(row, editSection.Rows);
            Assert.Contains(row, offline.Members);
            Assert.False(offline.Expanded);
        }
    }
}
