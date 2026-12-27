using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static DeviceCard Unsupported(DeviceCard template)
    {
        var active = template.Active with { Error = Failure.Unsupported, State = LinkState.Offline, Current = [] };
        return template with { Active = active, Channels = [active] };
    }

    [Fact]
    public void OnlyExplicitTogglesChangeRememberedGroupsEvenAfterSearchOrManagement()
    {
        var vm = new PanelViewModel();
        var changes = new List<PanelExpansion>();
        vm.PanelExpansionChanged += changes.Add;
        vm.RestoreSections(new(false, true, true));
        vm.Display(Fixture(), Now, false);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "键盘";
        vm.EndSearch();
        vm.Navigate(manage: true);
        vm.Navigate(manage: false);
        vm.Display(Fixture(), Now.AddMinutes(1), true);
        Assert.Equal([false, true, true], vm.Sections.Select(s => s.Expanded));
        Assert.Empty(changes);
        vm.Sections[1].Expanded = false;
        vm.Sections[1].Expanded = false;
        Assert.Equal(new(false, false, true), Assert.Single(changes));
    }

    [Fact]
    public void UncertainSectionTracksChangesWithoutLosingCollapseOrCallingTheDongleOffline()
    {
        var vm = new PanelViewModel();
        var receiver = KeyboardModes.Node75Radio(Now);
        vm.Display([receiver], Now, false);
        var section = vm.Sections[1];
        Assert.Equal("待确认", section.Name);
        var row = Assert.Single(section.Rows);
        Assert.Contains("键盘状态未知", row.CardDetail);
        Assert.Empty(row.Value);
        section.Expanded = false;
        var changes = new List<string?>();
        section.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        var absent = receiver.Active with { State = LinkState.Offline, Error = Failure.Disconnected, Discovered = false };
        vm.Display([receiver with { Active = absent, Channels = [absent] }], Now, false);
        Assert.Equal("未连接", section.Name);
        Assert.Contains(nameof(DeviceSection.Header), changes);
        Assert.Empty(section.Rows);
        Assert.Same(row, Assert.Single(section.Members));
        var second = absent with { Device = KeyboardModes.Cable };
        var other = new DeviceCard(second.Device.Id, "另一个设备", new(), second, [second], false);
        vm.Display([other, receiver], Now, false);
        Assert.Equal("未连接与待确认", section.Name);
        Assert.DoesNotContain("另一个设备", section.Header);
        Assert.False(section.Expanded);
    }

    [Fact]
    public void HiddenSummaryFollowsCapabilityChangesEvenWhenRowsAreReused()
    {
        var vm = new PanelViewModel();
        var original = Fixture()[0] with { Options = new(Hidden: true) };
        vm.Working(false);
        var unsupported = Unsupported(original);
        vm.Display([unsupported], Now, false);
        Assert.Equal("已发现 1 台设备  ·  均在“隐藏”分组", vm.Summary);
        var group = vm.Sections[2];
        var row = Assert.Single(group.Members);
        Assert.Equal("1 台暂未适配", group.SupportHint);
        Assert.Contains("1 台暂未适配", group.Header);
        Assert.DoesNotContain(original.Title, group.Header);
        Assert.DoesNotContain("%", group.Header);
        var changes = new List<string?>();
        group.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        vm.Display([original], Now.AddSeconds(10), false);
        Assert.Same(row, Assert.Single(group.Members));
        Assert.Empty(group.SupportHint);
        Assert.Contains(nameof(DeviceSection.SupportHint), changes);
        Assert.Contains(nameof(DeviceSection.Header), changes);
        Assert.False(vm.HasLowest);
        vm.SetPaused(true);
        Assert.Contains("已发现 1 台", vm.Summary);
        vm.SetPaused(false);
        vm.Display([], Now.AddMinutes(1), false);
        Assert.True(vm.ShowPlaceholder);
        Assert.DoesNotContain("隐藏", vm.Summary);
    }

    [Fact]
    public void PassiveUsbAccessoriesDoNotInflateSupportCountsOrOfferAnEmptyTaskbarSlot()
    {
        var endpoint = new Endpoint(new("usb", LinkKind.Usb), "附件", DeviceKind.Other, LinkState.Online);
        var channel = new ChannelView(endpoint, LinkState.Online, Failure.Unsupported, [], [], false);
        var accessory = new DeviceCard(endpoint.Id, endpoint.Name, new(), channel, [channel], false);
        var receiver = Unsupported(Fixture()[3]);
        var vm = new PanelViewModel();
        vm.Display([accessory, receiver], Now, false);
        var group = vm.Sections[2];
        Assert.Equal("1 台暂未适配", group.SupportHint);
        Assert.All(group.Members, r =>
        {
            Assert.False(r.CanChangeVisibility);
            Assert.Equal("已自动收起", r.HideText);
            Assert.False(r.CanSelectTaskbar);
        });
        vm.Navigate(settings: true);
        Assert.Empty(vm.TaskbarChoices);
        vm.Display([accessory, receiver with { Options = new(ShowOnTaskbar: true) }], Now, false);
        var chosen = Assert.Single(vm.TaskbarChoices);
        Assert.True(chosen.CanSelectTaskbar);
        Assert.True(chosen.ShowOnTaskbar);
        Assert.Equal(receiver.Id, chosen.Id);
    }

    [Fact]
    public void AutomaticOnlyGuideDoesNotRevealANameOrChangeExpansion()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        var unsupported = Unsupported(cards[3]);
        vm.Display([unsupported], Now, false);
        Assert.True(vm.ShowHiddenGuide);
        Assert.Equal("all", vm.EmptyCommand);
        Assert.DoesNotContain(unsupported.Title, vm.HiddenGuide);
        vm.Navigate(manage: true);
        Assert.False(vm.ShowHiddenGuide);
        vm.Navigate(manage: false);
        Assert.True(vm.ShowHiddenGuide);
        vm.SetPaused(true);
        Assert.Equal("pause-all", vm.EmptyCommand);
        vm.SetPaused(false);
        vm.Display([cards[0], unsupported], Now, false);
        Assert.False(vm.ShowHiddenGuide);
        Assert.False(vm.Sections[2].Expanded);
        vm.Display([], Now, false);
        Assert.True(vm.ShowPlaceholder);
        Assert.False(vm.ShowHiddenGuide);
    }

    [Fact]
    public void HiddenSectionRemainsAccessibleWithoutContributingToTheLowestBattery()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        var hidden = cards[0] with { Options = new(Hidden: true) };
        var unsupported = Unsupported(cards[3]);
        vm.Display([hidden, unsupported], Now, false);
        Assert.False(vm.ShowPlaceholder);
        Assert.True(vm.ShowHiddenGuide);
        Assert.DoesNotContain(hidden.Title, vm.HiddenGuide);
        Assert.Equal("all", vm.EmptyCommand);
        Assert.False(vm.HasLowest);
        Assert.Equal("已连接，0 台设备", vm.Sections[0].Header);
        Assert.Equal("未连接，0 台设备", vm.Sections[1].Header);
        var group = vm.Sections[2];
        Assert.Equal(2, group.Count);
        Assert.Empty(group.Rows);
        group.Expanded = true;
        Assert.False(vm.ShowHiddenGuide);
        Assert.True(group.Rows[0].Hidden);
        Assert.False(group.Rows[1].Hidden);
        Assert.Equal("暂未适配", group.Rows[1].Status);
        vm.BeginRename.Execute(unsupported.Id);
        Assert.NotNull(group.Rows[1].Rename);
        vm.CancelRename();
        vm.Display([cards[1], hidden, unsupported], Now, false);
        Assert.True(group.Expanded);
        Assert.Equal(cards[1].Id, vm.Lowest!.Id);
        Assert.True(vm.BeginReorder(group.Rows[0]));
        vm.FinishReorder(group.Rows[1], true);
        vm.Navigate(manage: true);
        Assert.Equal(3, Assert.Single(vm.Sections).Rows.Count);
        Assert.False(vm.BeginReorder(vm.Rows[0]));
        vm.Navigate(manage: false);
        Assert.Same(group, vm.Sections[2]);
        vm.Display([cards[0], cards[1], cards[3]], Now, false);
        Assert.Equal(2, vm.Sections[0].Count);
        Assert.Equal(1, vm.Sections[1].Count);
        Assert.Empty(group.Rows);
        Assert.Equal("隐藏，0 台设备", group.Header);
    }

    [Fact]
    public void CustomOrderReplaysEachSectionWithoutChangingTheBatteryMode()
    {
        var vm = new PanelViewModel();
        var source = Fixture();
        var prefs = new Preferences();
        prefs.PanelPositions[source[0].Id] = new(Connected: 1);
        prefs.PanelPositions[source[1].Id] = new(Connected: 0);
        var snapshot = DeviceLayout.Cards(source.Select(c => c.Active), prefs);
        vm.Display(snapshot, Now, false);
        Assert.Equal(source[0].Id, vm.Sections[0].Rows[0].Id);
        vm.Display(snapshot, Now, true);
        Assert.Equal(source[1].Id, vm.Sections[0].Rows[0].Id);
        Assert.Equal(source[0].Id, vm.Lowest!.Id);
        vm.Display(snapshot, Now, false);
        Assert.Equal(source[0].Id, vm.Sections[0].Rows[0].Id);
    }

    [Theory]
    [InlineData(ListOrder.Battery)]
    [InlineData(ListOrder.Custom)]
    public void ManagementFlattensTheHomeOrderIncludingFoldedGroupsAndFilteredResults(ListOrder sort)
    {
        var vm = new PanelViewModel { UsbSearch = new UsbSearchStub() };
        vm.Working(false);
        vm.RestoreSections(new(false, false, false));
        var source = Fixture();
        var hidden = source[0].Active with { Device = source[0].Device with { Key = new("hidden", LinkKind.Receiver) } };
        var unsupported = Unsupported(source[3]).Active with
        {
            Device = source[3].Device with { Key = new("unsupported", LinkKind.Receiver) }
        };
        var prefs = new Preferences { Sort = sort };
        prefs.Devices[hidden.Device.Id] = new(Order: 0, Hidden: true);
        prefs.PanelPositions[source[1].Id] = new(Connected: 0);
        prefs.PanelPositions[source[3].Id] = new(Disconnected: 0);
        prefs.PanelPositions[unsupported.Device.Id] = new(Hidden: 0);
        var cards = DeviceLayout.Cards([hidden, unsupported, .. source.Select(c => c.Active)], prefs);
        bool custom = sort == ListOrder.Custom;
        vm.Display(cards, Now, custom);
        var home = vm.Sections.SelectMany(s => s.Members).ToArray();
        Assert.Equal(6, home.Length);
        Assert.Equal(source[custom ? 1 : 0].Id, home[0].Id);
        Assert.Equal(custom ? unsupported.Device.Id : hidden.Device.Id, home[4].Id);
        vm.Navigate(manage: true);
        Assert.Equal(home, vm.Rows);
        Assert.Equal(home, Assert.Single(vm.Sections).Rows);
        Assert.True(vm.BeginSearch());
        vm.SearchText = "隐藏";
        Assert.Equal(home.Skip(4), vm.Rows);
        vm.EndSearch();
        vm.ToggleUsbSearch();
        var matches = new HashSet<string> { source[0].Id, hidden.Device.Id, unsupported.Device.Id };
        vm.Display(cards, Now, custom, usbMatches: matches);
        Assert.Equal(home.Where(r => matches.Contains(r.Id)), vm.Rows);
        vm.EndUsbSearch();
        Assert.Equal(home, vm.Rows);
        vm.Navigate(manage: false);
        Assert.All(vm.Sections, s => Assert.False(s.Expanded));
    }

    [Fact]
    public void ManagementUpdatesLiveWithoutOpeningHomeAndKeepsTheRenameEditorStable()
    {
        var vm = new PanelViewModel();
        vm.Navigate(manage: true);
        var source = Fixture();
        vm.Display(source, Now, false);
        var first = vm.Rows[0];
        vm.BeginRename.Execute(first.Id);
        var editor = Assert.IsType<DeviceRename>(first.Rename);
        var prefs = new Preferences { Sort = ListOrder.Custom };
        prefs.PanelPositions[source[1].Id] = new(Connected: 0);
        var cards = DeviceLayout.Cards(source.Select(c => c.Active), prefs);
        vm.Display(cards, Now, true);
        Assert.Same(editor, vm.Rows[0].Rename);
        vm.CancelRename();
        Assert.Equal(source[1].Id, vm.Rows[0].Id);
        Assert.Same(first, vm.Rows[1]);
        vm.Display([Unsupported(source[1]), first.Card, source[2]], Now, true);
        Assert.Equal([first.Id, source[2].Id, source[1].Id], vm.Rows.Select(r => r.Id));
        Assert.Equal(vm.Rows, Assert.Single(vm.Sections).Rows);
    }

    [Fact]
    public void DragFreezesTheDisplayOrderAndRejectsStaleCrossGroupOrEmptyDrops()
    {
        var vm = new PanelViewModel();
        var cards = Fixture().ToArray();
        vm.Display(cards, Now, false);
        var connected = vm.Sections[0];
        var first = connected.Rows[0];
        var second = connected.Rows[1];
        var offline = vm.Sections[1].Rows[0];
        List<(PanelGroup Group, IReadOnlyList<string> Order)> writes = [];
        vm.PanelOrderChanged += (group, ids) => writes.Add((group, ids));
        Assert.True(vm.BeginReorder(first));
        vm.FinishReorder(offline, false);
        Assert.True(vm.BeginReorder(first));
        vm.FinishReorder(null, false);
        Assert.True(vm.BeginReorder(first));
        vm.FinishReorder(second, false);
        Assert.True(vm.BeginReorder(first));
        vm.Display([cards[1], cards[0], .. cards.Skip(2)], Now, false);
        Assert.Same(first, connected.Rows[0]);
        vm.FinishReorder(second, true);
        var write = Assert.Single(writes);
        Assert.Equal(PanelGroup.Connected, write.Group);
        Assert.Equal([second.Id, first.Id], write.Order);
        Assert.True(vm.BeginReorder(second));
        vm.Display([Unsupported(cards[0]), .. cards.Skip(1)], Now, false);
        vm.Display(cards, Now, false);
        vm.FinishReorder(first, true);
        Assert.Single(writes);
        Assert.False(vm.MoveWithinSection(first, false));
        Assert.True(vm.MoveWithinSection(offline, true));
        Assert.Equal(PanelGroup.Disconnected, writes[1].Group);
        Assert.Equal([cards[3].Id, offline.Id], writes[1].Order);
        vm.BeginRename.Execute(first.Id);
        Assert.False(vm.BeginReorder(second));
        vm.CancelRename();
        connected.Expanded = false;
        Assert.False(vm.BeginReorder(first));
        vm.Display(cards, Now, false);
        Assert.Empty(connected.Rows);
        Assert.Equal(2, connected.Count);
    }

    private static void CheckHiddenLayout(MainWindow window, PanelViewModel vm, Action layout)
    {
        var cards = Fixture();
        var list = window.DeviceList;
        var hidden = cards[2] with { Id = "hidden-item", Title = "备用键盘", Options = new(Hidden: true) };
        vm.Display([hidden, Unsupported(cards[3])], Now, false);
        layout();
        var headers = Descendants<ToggleButton>(list).Where(t => t.DataContext is DeviceSection).ToArray();
        Assert.Equal(3, headers.Length);
        Assert.InRange(headers[2].TranslatePoint(default, list).Y - headers[0].TranslatePoint(default, list).Y, 52, 64);
        Assert.DoesNotContain(Descendants<TextBlock>(list), t => t.Text is "暂无已连接的设备" or "暂无未连接的设备");
        Assert.Contains(Descendants<TextBlock>(list), t => t.Text == "1 台暂未适配" && t.ActualWidth > 55);
        Assert.DoesNotContain(Descendants<Button>(list), b => b.Command == vm.SelectDevice);
        Assert.Equal(Visibility.Visible, window.HiddenGuideCard.Visibility);
        Assert.Contains(Descendants<Button>(window.HiddenGuideCard), b => b.CommandParameter is "compatibility-guide");
        Assert.DoesNotContain(Descendants<TextBlock>(window.HiddenGuideCard), t => t.Text.Contains(hidden.Title, StringComparison.Ordinal));
        vm.Sections[2].Expanded = true;
        Assert.Equal(Visibility.Collapsed, window.HiddenGuideCard.Visibility);
        vm.Sections[2].Expanded = false;
    }

    private static void CheckPanelSections(MainWindow window, PanelViewModel vm, DeviceCard[] cards,
        Action<string, double, int> layout)
    {
        static void Toggle(ToggleButton button) =>
            ((IToggleProvider)new ToggleButtonAutomationPeer(button)).Toggle();
        var list = window.DeviceList;
        var oldTheme = vm.Theme;
        vm.Theme = ThemePalette.For(ColorTheme.Chestnut);
        var hidden = cards[2] with { Id = "hidden-item", Title = "备用键盘", Options = new(Hidden: true) };
        DeviceCard[] grouped = [.. cards.Take(3), hidden, Unsupported(cards[3])];
        vm.Display(grouped, Now, false);
        layout("groups-first", 1, 400);
        layout("groups", 2, 430);
        var headers = Descendants<ToggleButton>(list).Where(t => t.DataContext is DeviceSection).ToArray();
        Assert.Equal(3, headers.Length);
        Assert.True(headers[0].IsChecked);
        Assert.True(headers[1].IsChecked);
        Assert.False(headers[2].IsChecked);
        var finalHeader = headers[2].TranslatePoint(new Point(0, headers[2].ActualHeight), window.DeviceScroll);
        Assert.True(finalHeader.Y <= window.DeviceScroll.ActualHeight,
            $"Last group ends at {finalHeader.Y}, scroll viewport {window.DeviceScroll.ActualHeight} " +
            string.Join(" / ", Descendants<ItemsControl>(list).Where(c => c.Name == "Cards").Select(c =>
                $"{c.Items.Count} : {c.ActualHeight} ({c.DesiredSize.Height}) {c.IsMeasureValid}")));
        Assert.Equal(3, Descendants<Button>(list).Count(b => b.Command == vm.SelectDevice));
        Assert.DoesNotContain(Descendants<TextBlock>(list), b => b.Text == "暂未适配");
        var firstButton = Descendants<Button>(list).First(b => b.Command == vm.SelectDevice);
        var lists = Descendants<ItemsControl>(list).Where(control => control.Name == "Cards").ToArray();
        var cardsOnScreen = Descendants<Button>(list).Where(b => b.Command == vm.SelectDevice).ToArray();
        var viewport = window.DeviceScroll;
        Point At(Button button, double y) => button.TranslatePoint(new Point(32, button.ActualHeight * y), viewport);
        var point = At(firstButton, 0.5);
        var grab = Assert.IsType<MainWindow.Grab>(window.GrabCard(Descendants<TextBlock>(firstButton).First(), point));
        Assert.Same(lists[0], grab.List);
        Assert.Same(firstButton, grab.Card);
        Assert.False(grab.Moved(point));
        Assert.True(grab.Moved(At(cardsOnScreen[1], 0.8)));
        Assert.Null(window.GrabCard(Descendants<Button>(firstButton).Single(b => b.Command == vm.BeginRename), point));
        Assert.Null(window.GrabCard(Descendants<Button>(list).First(b => b.Command == vm.OpenDriver), point));
        Assert.Null(window.GrabCard(headers[0], point));
        var second = vm.Sections[0].Rows[1];
        Assert.Same(second, MainWindow.DropAt(viewport, lists[0], At(cardsOnScreen[1], 0.25), out bool below, out var upper));
        Assert.False(below);
        Assert.Same(second, MainWindow.DropAt(viewport, lists[0], At(cardsOnScreen[1], 0.75), out below, out var lower));
        Assert.True(below);
        Assert.True(upper.Bottom < At(cardsOnScreen[1], 0.25).Y && lower.Top > At(cardsOnScreen[1], 0.75).Y);
        Assert.True(upper.Width > 300 && lower.Bottom <= viewport.ActualHeight);
        Assert.Null(MainWindow.DropAt(viewport, lists[0], At(cardsOnScreen[2], 0.5), out _, out _));
        Assert.Null(MainWindow.DropAt(viewport, lists[0], new Point(-1, 100), out _, out _));
        Assert.Null(MainWindow.DropAt(viewport, lists[0], headers[1].TranslatePoint(new Point(25, 8), viewport), out _, out _));
        IReadOnlyList<string>? order = null;
        void Save(PanelGroup group, IReadOnlyList<string> ids) => order = ids;
        vm.PanelOrderChanged += Save;
        Assert.True(vm.BeginReorder(grab.Row));
        var drop = MainWindow.DropAt(viewport, grab.List, At(cardsOnScreen[1], 0.8), out bool after, out _);
        vm.FinishReorder(drop, after);
        Assert.Equal([cards[1].Id, cards[0].Id], order);
        order = null;
        Assert.True(window.TryHandleShortcut(ModifierKeys.Alt, Key.Down, source: firstButton));
        Assert.Equal([cards[1].Id, cards[0].Id], order);
        vm.PanelOrderChanged -= Save;
        var expansion = new List<PanelExpansion>();
        vm.PanelExpansionChanged += expansion.Add;
        Toggle(headers[0]);
        Toggle(headers[2]);
        vm.PanelExpansionChanged -= expansion.Add;
        Assert.Equal([new(false, true, false), new(false, true, true)], expansion);
        vm.Display(grouped, Now.AddMinutes(1), false);
        layout("groups-hidden", 2, 430);
        Assert.False(headers[0].IsChecked);
        Assert.Equal(3, Descendants<Button>(list).Count(b => b.Command == vm.SelectDevice));
        Assert.Contains(Descendants<TextBlock>(list), b => b.Text == "暂未适配");
        var unsupported = Descendants<Button>(list).Single(b => b.Command == vm.SelectDevice &&
            b.CommandParameter == vm.Sections[2].Rows[1]);
        ExecuteBoundCommand(unsupported);
        Assert.Equal(cards[3].Id, vm.Selected!.Id);
        vm.Navigate();
        vm.Theme = ThemePalette.For(ColorTheme.Graphite);
        layout("groups-narrow", 1.5, 345);
        Toggle(headers[2]);
        Toggle(headers[0]);
        vm.Theme = oldTheme;
        vm.Display(cards, Now, false);
        layout("groups-restored", 1, 430);
    }
}
