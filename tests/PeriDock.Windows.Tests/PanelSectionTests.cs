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
    public void HiddenSectionRemainsAccessibleWithoutContributingToTheLowestBattery()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        var hidden = cards[0] with { Options = new(Hidden: true) };
        var unsupported = Unsupported(cards[3]);
        vm.Display([hidden, unsupported], Now, false);
        Assert.False(vm.ShowPlaceholder);
        Assert.False(vm.HasLowest);
        Assert.True(vm.Sections[0].ShowEmpty);
        Assert.True(vm.Sections[1].ShowEmpty);
        var group = vm.Sections[2];
        Assert.Equal(2, group.Count);
        Assert.Empty(group.Rows);
        group.Expanded = true;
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
        Assert.True(group.ShowEmpty);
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
        Toggle(headers[0]);
        Toggle(headers[2]);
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
