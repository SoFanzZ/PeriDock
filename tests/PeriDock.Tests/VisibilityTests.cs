using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class VisibilityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoHideKeepsNewEditsAndDoesNotReplaceANewerPin(bool changedPin)
    {
        var first = new Endpoint(new("a", LinkKind.Cable), "common", DeviceKind.Mouse, LinkState.Online);
        var other = first with { Key = new("b", LinkKind.Cable) };
        var initial = new Preferences { Pinned = first.Id, Devices = { [first.Id] = new(ShowOnTaskbar: true) } };
        await using var monitor = new DeviceMonitor(new Inventory(first, other), [], initial, new Clock());
        await monitor.RefreshAsync();
        var saved = new List<Preferences>();
        monitor.SaveRequested += saved.Add;
        Assert.False(monitor.TrySetHidden("obsolete", true));
        Assert.True(monitor.TrySetHidden(first.Id, true));
        var hidden = Assert.Single(saved);
        Assert.Null(hidden.Pinned);
        Assert.True(hidden.For(first.Id).Hidden);
        Assert.False(hidden.For(first.Id).Paused);
        Assert.True(hidden.For(first.Id).ShowOnTaskbar);
        Assert.False(monitor.TrySetHidden(first.Id, true));
        monitor.Configure(first.Id, hidden.For(first.Id) with { Low = 35 });
        if (changedPin) monitor.Pin(other.Id);
        Assert.True(monitor.TrySetHidden(first.Id, false, restorePin: true));
        Assert.False(monitor.TrySetHidden(first.Id, false, restorePin: true));
        Assert.Equal(changedPin ? other.Id : first.Id, monitor.Settings.Pinned);
        Assert.False(monitor.Settings.For(first.Id).Hidden);
        Assert.Equal(35, monitor.Settings.For(first.Id).Low);
    }
}
