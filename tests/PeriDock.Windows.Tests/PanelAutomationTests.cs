using System.Windows.Automation.Peers;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckPanelAutomation(MainWindow window, PanelViewModel vm, DeviceCard[] cards,
        Action<string, double, int> layout)
    {
        var groups = Descendants<ItemsControl>(window.DeviceList).Where(c => c.Name == "Cards")
            .Select(UIElementAutomationPeer.CreatePeerForElement).ToArray();
        Button[] ReadCards()
        {
            // Stand in for the layout invalidation performed by an attached UIA client.
            // Refresh the group, not the cached per-device peers whose children we are testing.
            foreach (var group in groups) group.ResetChildrenCache();
            var buttons = Descendants<Button>(window.DeviceList).Where(b => b.Name == "CardButton").ToArray();
            var peers = groups.SelectMany(g => g.GetChildren() ?? [])
                .SelectMany(p => p.GetChildren() ?? []).OfType<ButtonAutomationPeer>()
                .Where(p => p.GetAutomationId() == "CardButton").ToArray();
            Assert.Equal(3, buttons.Length);
            Assert.Equal(buttons, peers.Select(p => (Button)p.Owner));
            Assert.Equal(vm.Sections.SelectMany(s => s.Rows).Select(r => r.AccessibleName), peers.Select(p => p.GetName()));
            return buttons;
        }

        var initial = ReadCards();
        var offline = cards[1].Active with { State = LinkState.Offline, Error = Failure.Disconnected, Current = [] };
        vm.Display([cards[0], cards[2], cards[1] with { Active = offline, Channels = [offline] }], Now.AddMinutes(3), false);
        layout("automation-offline", 1, 430);
        var remaining = ReadCards();
        Assert.Same(initial[0], remaining[0]);
        Assert.Same(initial[2], remaining[1]);
        vm.Display(cards, Now.AddMinutes(3), false);
        layout("automation-back", 1, 430);
        var restored = ReadCards();
        Assert.Same(initial[0], restored[0]);
        Assert.Same(initial[2], restored[2]);
    }
}
