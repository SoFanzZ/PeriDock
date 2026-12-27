using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void ADisplayOverrideNeverChangesHardwareOrInventsBatteryParts()
    {
        var mouse = Fixture()[0];
        foreach (var choice in IconOption.All)
        {
            var renamed = mouse with { Options = new(ShowOnTaskbar: true) { Icon = choice.Value } };
            var row = new DeviceRow(renamed, Now);
            var tile = Assert.Single(TaskbarDevices.Select([renamed], false));
            Assert.Equal(DeviceKind.Mouse, tile.Kind);
            Assert.Equal("鼠标", row.Kind);
            Assert.Null(tile.Parts);
            Assert.Equal(mouse.Percent, tile.Percent);
            Assert.Equal(row.Glyph, DeviceRow.GlyphFor(tile.DisplayIcon));
            Assert.Equal(choice.Value == DeviceIcon.Automatic ? DeviceIcon.Mouse : choice.Value, tile.DisplayIcon);
            Assert.Equal(mouse.Device, row.Card.Device);
            Assert.Equal(mouse.Active, row.Card.Active);
        }
        var unsupported = UsbFixture(UsbBatteryProperty.Missing) with
            { Options = new(ShowOnTaskbar: true) { Icon = DeviceIcon.Headset } };
        Assert.Empty(TaskbarDevices.Select([unsupported], false));
        Assert.Null(HeadsetLevels.From(unsupported));
    }

    [Fact]
    public void IconEditsAndSearchFollowTheCurrentDeviceWithoutOverwritingADraft()
    {
        var vm = new PanelViewModel();
        var cards = Fixture();
        var changes = new List<(string Id, DeviceIcon Icon)>();
        vm.IconChanged += (id, icon) => changes.Add((id, icon));
        vm.Display(cards, Now, false);
        vm.SelectedIcon = DeviceIcon.Mouse;
        vm.Open(cards[1].Id);
        vm.SelectedIcon = null;
        vm.SelectedIcon = DeviceIcon.Automatic;
        vm.SelectedIcon = (DeviceIcon)99;
        Assert.Empty(changes);
        vm.Alias = "新名称";
        vm.SelectedIcon = DeviceIcon.Speaker;
        Assert.Equal((cards[1].Id, DeviceIcon.Speaker), Assert.Single(changes));
        var updated = cards[1] with { Options = cards[1].Options with { Icon = DeviceIcon.Speaker } };
        vm.Display([cards[0], updated], Now, false);
        Assert.Equal("新名称", vm.Alias);
        Assert.True(vm.TryEdit(updated.Options, out var saved));
        Assert.Equal(DeviceIcon.Speaker, saved.Icon);
        vm.Navigate();
        Assert.True(vm.BeginSearch());
        vm.SearchText = "音箱";
        Assert.Equal(updated.Id, Assert.Single(vm.Rows).Id);
        vm.SearchText = "耳机";
        Assert.Equal(updated.Id, Assert.Single(vm.Rows).Id);
        vm.Open(updated.Id);
        vm.SelectedIcon = DeviceIcon.Automatic;
        Assert.Equal((updated.Id, DeviceIcon.Automatic), changes[1]);
    }

    private static void CheckIconPicker(PanelViewModel vm, DependencyObject root, Action<string, double, int> layout)
    {
        var card = Fixture()[1];
        vm.Navigate();
        vm.Display([card], Now, false);
        vm.Open(card.Id, connections: true);
        layout("icon-auto", 1, 345);
        var details = Assert.Single(Descendants<DeviceDetails>(root));
        Assert.Equal(DeviceIcon.Automatic, details.IconPicker.SelectedValue);
        Assert.Equal(8, details.IconPicker.Items.Count);
        var changes = new List<DeviceIcon>();
        void Save(string id, DeviceIcon icon)
        {
            Assert.Equal(card.Id, id);
            changes.Add(icon);
        }
        vm.IconChanged += Save;
        details.IconPicker.SetCurrentValue(ComboBox.SelectedValueProperty, DeviceIcon.Earbuds);
        vm.Display([card with { Options = card.Options with { Icon = DeviceIcon.Earbuds } }], Now, false);
        details.DetailsScroll.ScrollToEnd();
        layout("icon-earbuds", 1, 345);
        Assert.Equal(DeviceIcon.Earbuds, details.IconPicker.SelectedValue);
        Assert.Equal(DeviceIcon.Earbuds, Assert.Single(changes));
        Assert.Contains(Descendants<TextBlock>(details.IconPicker), t => t.Text == "入耳耳机" && t.ActualWidth > 42);
        Assert.False(vm.HasDraft);
        vm.Navigate();
        vm.IconChanged -= Save;
    }

    [Fact]
    public void FullDeviceTableRestoresSelectionWithoutCommittingAnUnrelatedDraft()
    {
        var vm = new PanelViewModel();
        var card = Fixture()[1];
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        vm.Low = "34";
        var rowChanges = new List<string?>();
        var panelChanges = new List<string?>();
        vm.Selected!.PropertyChanged += (_, e) => rowChanges.Add(e.PropertyName);
        vm.PropertyChanged += (_, e) => panelChanges.Add(e.PropertyName);
        vm.RejectCapacity(card.Id);
        Assert.Contains(nameof(DeviceRow.ShowOnTaskbar), rowChanges);
        Assert.Contains(nameof(DeviceRow.TaskbarColor), rowChanges);
        Assert.Contains(nameof(vm.SelectedIcon), panelChanges);
        Assert.Contains("未保存", vm.Notice);
        Assert.True(vm.HasDraft);
        Assert.Equal("34", vm.Low);
        Assert.True(vm.Details);
    }

    private static void CheckIconVariants()
    {
        var palette = ThemePalette.For(ColorTheme.Graphite);
        var devices = IconOption.All.Where(o => o.Value != DeviceIcon.Automatic).Select((o, i) =>
            new TaskbarDevice(o.Label, o.Label, DeviceKind.Other, 80 - 5 * i, ChargeState.Discharging, false,
                false, LinkKind.Bluetooth) { Icon = o.Value }).ToArray();
        foreach (var style in new[] { TaskbarStyle.Ring, TaskbarStyle.Bar })
        {
            var position = TaskbarLayout.Fit(new(0, 0, 590, 40), 96, devices.Length, new(Style: style))!.Value;
            var strip = new TaskbarStrip();
            strip.Display(devices, position, palette);
            int width = position.Bounds.Width, height = position.Bounds.Height;
            strip.Measure(new Size(width, height));
            strip.Arrange(new Rect(0, 0, width, height));
            strip.UpdateLayout();
            Assert.Equal(devices.Length, strip.Tiles.Items.Count);
            Render(strip, "icons-" + style, width, height, 3);
            Assert.DoesNotContain(Descendants<TextBlock>(strip), t => t.Visibility == Visibility.Visible &&
                devices.Any(d => d.Title == t.Text));
        }
        var hover = new TaskbarDetail();
        foreach (var device in devices)
        {
            hover.Display(device, palette, false);
            var geometry = Geometry.Parse(DeviceRow.GlyphFor(device.DisplayIcon));
            var format = System.Globalization.CultureInfo.InvariantCulture;
            Assert.Equal(geometry.ToString(format), hover.DeviceIcon.Data.ToString(format));
            Assert.True(new Rect(0, 0, 24, 24).Contains(geometry.Bounds));
        }
    }
}
