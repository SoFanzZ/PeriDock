using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static DeviceAction ActionFor(PanelViewModel vm, DeviceRow row, string key) =>
        Assert.Single(vm.ActionsFor(row), a => a.Key == key);

    [Theory]
    [InlineData("retry")]
    [InlineData("taskbar-on")]
    [InlineData("pause")]
    [InlineData("snooze")]
    [InlineData("visibility")]
    public void QuickActionsUseTheRightClickedIdentityEvenIfAnotherRowHasTheSameName(string command)
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        var card = Fixture()[0];
        var other = card with { Id = "other" };
        vm.Display([card, other], Now, false);
        var target = vm.Rows[1];
        (string? Operation, string? Id) sent = default;
        vm.Requested += (action, id) => sent = (action, id);
        var action = ActionFor(vm, target, command);
        vm.Display([other, card], Now.AddSeconds(1), false);
        Assert.True(vm.TryAction(target, action));
        Assert.Equal((command, other.Id), sent);
        Assert.Null(vm.Selected);
    }

    [Fact]
    public void MenuRejectsStaleTargetsAndTogglesButDoesNotDiscardNewValues()
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        var card = Fixture()[0];
        vm.Display([card], Now, false);
        var row = Assert.Single(vm.Rows);
        var add = ActionFor(vm, row, "taskbar-on");
        var pause = ActionFor(vm, row, "pause");
        vm.Requested += (_, _) => throw new InvalidOperationException();
        vm.Display([card with { Options = new(ShowOnTaskbar: true, Paused: true) }], Now, false);
        Assert.False(vm.TryAction(row, add));
        Assert.False(vm.TryAction(row, pause));
        Assert.False(ActionFor(vm, row, "retry").Enabled);
        vm.Display([], Now, false);
        vm.Display([card], Now, false);
        Assert.NotSame(row, Assert.Single(vm.Rows));
        Assert.False(vm.TryAction(row, add));
        Assert.False(vm.TryAction(row, pause));
    }

    [Fact]
    public void MenuRespectsPauseHiddenAndCollapsedSections()
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        var card = Fixture()[0];
        vm.Display([card], Now, false);
        var row = Assert.Single(vm.Rows);
        vm.SetPaused(true);
        Assert.False(ActionFor(vm, row, "retry").Enabled);
        Assert.False(ActionFor(vm, row, "snooze").Enabled);
        vm.SetPaused(false);
        vm.Sections[0].Expanded = false;
        Assert.Empty(vm.ActionsFor(row));
        vm.Display([card with { Options = new(Hidden: true) }], Now, false);
        Assert.Empty(vm.ActionsFor(row));
        vm.Navigate(manage: true);
        Assert.Equal("取消隐藏", ActionFor(vm, row, "visibility").Label);
        Assert.False(ActionFor(vm, row, "taskbar-on").Enabled);
        Assert.True(vm.TryAction(row, ActionFor(vm, row, "connections")));
        Assert.True(vm.FocusConnections && vm.Details);
        Assert.Empty(vm.ActionsFor(row));
        vm.Navigate();
        Assert.False(vm.FocusConnections);
        Assert.True(vm.TryAction(row, ActionFor(vm, row, "rename")));
        Assert.Same(row, vm.Renaming);
        Assert.Empty(vm.ActionsFor(row));
    }

    [Fact]
    public void SnoozeCanBeCancelledAndTheMenuRevertsAfterExpiry()
    {
        var vm = new PanelViewModel();
        var card = Fixture()[0] with { Options = new(SnoozeUntil: Now.AddMinutes(1)) };
        vm.Display([card], Now, false);
        var row = Assert.Single(vm.Rows);
        string? sent = null;
        vm.Requested += (action, _) => sent = action;
        var resume = ActionFor(vm, row, "resume-alerts");
        Assert.True(vm.TryAction(row, resume));
        Assert.Equal("resume-alerts", sent);
        Assert.Equal("恢复提醒", row.SnoozeLabel);
        vm.Display([card], Now.AddMinutes(1), false);
        Assert.False(vm.TryAction(row, resume));
        Assert.Equal("snooze", row.SnoozeAction);
    }

    private static void CheckDeviceMenus(MainWindow window, PanelViewModel vm)
    {
        var original = vm.Theme;
        var cards = Descendants<Grid>(window.DeviceList).Where(g => g.Name == "Card").ToArray();
        var menu = Assert.IsType<ContextMenu>(cards[0].ContextMenu);
        Assert.All(cards, c => Assert.Same(menu, c.ContextMenu));
        var row = Assert.IsType<DeviceRow>(cards[0].DataContext);
        foreach (var theme in new[] { ColorTheme.Chestnut, ColorTheme.Graphite })
        {
            vm.Theme = ThemePalette.For(theme);
            Assert.True(window.PrepareActions(menu, row));
            menu.Measure(new Size(310, 480));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
            Assert.InRange(menu.ActualWidth, 200, 280);
            Assert.InRange(menu.ActualHeight, 250, 330);
            var items = menu.Items.OfType<MenuItem>().ToArray();
            Assert.Equal(9, items.Length);
            Assert.Single(items, i => i.Header is "网页驱动设置…" or "添加网页驱动…");
            Assert.All(items, item =>
            {
                var icon = Assert.Single(Descendants<System.Windows.Shapes.Path>(item));
                Assert.NotNull(icon.Data);
                Assert.NotEqual(Geometry.Empty, icon.Data);
            });
            Render(menu, "actions-" + theme, (int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight), 1.5);
        }
        vm.Theme = original;
        var rename = menu.Items.OfType<MenuItem>().Single(i => i.InputGestureText == "F2");
        rename.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Same(row, vm.Renaming);
        vm.CancelRename();
        menu.Items.Clear();
    }

    // Opt-in only. Use an independent non-activating window and WPF automation peers,
    // without changing the cursor, sending keystrokes or starting the device monitor.
    private static void CheckNativePopup()
    {
        static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var vm = new PanelViewModel();
        vm.Working(false);
        vm.Display(Fixture(), Now, false);
        var window = new MainWindow(vm) { ShowActivated = false, Opacity = 0, Left = -20000, Top = -20000 };
        window.AllowClose = true;
        try
        {
            window.Show();
            Flush();
            var tile = Descendants<Grid>(window.DeviceList).First(g => g.Name == "Card");
            var menu = Assert.IsType<ContextMenu>(tile.ContextMenu);
            var row = Assert.IsType<DeviceRow>(tile.DataContext);
            menu.Opacity = 0;
            menu.Placement = PlacementMode.Bottom;
            menu.PlacementTarget = tile;
            Assert.True(window.PrepareActions(menu, row));
            menu.IsOpen = true;
            Flush();
            Assert.True(menu.IsVisible);
            Assert.True(menu.ActualWidth >= 200);
            var action = menu.Items.OfType<MenuItem>().Single(m => m.Header as string == "显示与绑定…");
            ((IInvokeProvider)new MenuItemAutomationPeer(action)).Invoke();
            Flush();
            Assert.False(menu.IsOpen);
            Assert.True(vm.Details && vm.FocusConnections);
            Assert.Equal(row.Id, vm.Selected?.Id);
            Assert.Empty(menu.Items);
            var details = Assert.Single(Descendants<DeviceDetails>(window));
            Assert.True(details.DetailsScroll.VerticalOffset > 0);
            var picker = details.IconPicker;
            var choices = new List<DeviceIcon>();
            // In the running app the monitor publishes a fresh snapshot after a save.
            void SaveIcon(string id, DeviceIcon icon)
            {
                Assert.Equal(row.Id, id);
                choices.Add(icon);
                window.Dispatcher.InvokeAsync(() => vm.Display(Fixture().Select(c =>
                    c.Id == id ? c with { Options = c.Options with { Icon = icon } } : c).ToArray(), Now, false));
            }
            vm.IconChanged += SaveIcon;
            var popup = Assert.IsType<Popup>(picker.Template.FindName("PART_Popup", picker));
            popup.Child.Opacity = 0;
            picker.IsDropDownOpen = true;
            Flush();
            Assert.True(popup.IsOpen);
            Assert.Equal(8, Descendants<ComboBoxItem>(popup.Child).Count());
            picker.SetCurrentValue(ComboBox.SelectedValueProperty, DeviceIcon.Earbuds);
            picker.IsDropDownOpen = false;
            Flush();
            Assert.False(popup.IsOpen);
            vm.IconChanged -= SaveIcon;
            Assert.Equal(DeviceIcon.Earbuds, Assert.Single(choices));
            Assert.Equal(DeviceIcon.Earbuds, picker.SelectedValue);
            Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
            Assert.True(window.TryHandleShortcut(ModifierKeys.Control, Key.F));
            Flush();
            window.FindBox.SetCurrentValue(TextBox.TextProperty, "键盘");
            Flush();
            Assert.Single(vm.Rows);
            Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
            Assert.False(vm.Searching);
            vm.Display(Fixture(), Now, false);
            Flush();
            CheckHiddenLayout(window, vm, Flush);
            Assert.True(vm.OpenTaskbarSettings());
            Flush();
            var settings = Assert.Single(Descendants<SettingsView>(window));
            Assert.True(settings.TaskbarOptions.IsVisible);
            Assert.InRange(settings.TaskbarRow.TranslatePoint(default, settings.SettingsScroll).Y, 4, 8);
            vm.TaskbarEditor.Begin.Execute(null);
            Flush();
            var position = settings.PlacementEditor;
            Assert.InRange(position.TranslatePoint(default, settings.SettingsScroll).Y, 0,
                settings.SettingsScroll.ViewportHeight - position.ActualHeight);
            Assert.True(window.TryHandleShortcut(ModifierKeys.None, Key.Escape));
            Flush();
            Assert.True(vm.SettingsOpen && vm.TaskbarEditor.Locked);
        }
        finally { window.Close(); }
    }
}
