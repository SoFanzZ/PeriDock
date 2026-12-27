using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TaskbarLabelTests
{
    private static TaskbarDevice Mouse(string id, string name) =>
        new(id, name, DeviceKind.Mouse, 50, ChargeState.Unknown, false, false, LinkKind.Receiver);

    [Fact]
    public void ModelSuffixFollowsDeviceWhenNeighboursGoOfflineOrChangeOrder()
    {
        var labels = new TaskbarLabels();
        var a = Mouse("a", "Logitech G703 LIGHTSPEED");
        var b = Mouse("b", "Logitech G903 LIGHTSPEED");
        Assert.Equal([""], labels.Resolve([a]));
        var pair = labels.Resolve([a, b]);
        Assert.Equal(["703", "903"], pair);
        Assert.Same(pair, labels.Resolve([a with { Percent = 49 }, b]));
        Assert.Equal(["903"], labels.Resolve([b]));
        Assert.Equal(["903", "703"], labels.Resolve([b, a]));
        Assert.Equal([""], labels.Resolve([a with { Title = "办公" }]));
    }

    [Fact]
    public void IdenticalNamesKeepOrdinalUntilTheTileIsRemoved()
    {
        var labels = new TaskbarLabels();
        var a = Mouse("a", "一样");
        var b = Mouse("b", "一样");
        var c = Mouse("c", "一样");
        Assert.Equal(["#1", "#2", "#3"], labels.Resolve([a, b, c]));
        Assert.Equal(["#3", "#2"], labels.Resolve([c, b]));
        Assert.Equal(["#2"], labels.Resolve([b]));
        Assert.Equal(["#1", "#2"], labels.Resolve([a, b]));
        Assert.Equal(["#2", "#1"], labels.Resolve([b, a]));
    }

    [Fact]
    public void ARepeatedModelDoesNotForceUnrelatedModelsToUseNumbers()
    {
        var labels = new TaskbarLabels();
        var a = Mouse("a", "Logitech G703 LIGHTSPEED");
        var b = Mouse("b", "Logitech G703 LIGHTSPEED");
        var c = Mouse("c", "Logitech G903 LIGHTSPEED");
        Assert.Equal(["#1", "#2", "903"], labels.Resolve([a, b, c]));
        Assert.Equal(["903", "#2"], labels.Resolve([c, b]));
        Assert.Equal(["903", "#2", "#3"], labels.Resolve([c, b, a]));
        Assert.Equal(["#3", "#2", "903"], labels.Resolve([a, b, c]));
    }

    [Fact]
    public void UniqueSuffixesInDifferentPositionsRemainDistinct()
    {
        var labels = new TaskbarLabels();
        var a = Mouse("a", "Mouse G108 Pro");
        var b = Mouse("b", "Mouse G208 Pro");
        var c = Mouse("c", "Mouse G208 Max");
        var result = labels.Resolve([a, b, c]);
        Assert.Equal(3, result.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Max", result);
        Assert.DoesNotContain(result, s => s.StartsWith('#'));
    }

    [Fact]
    public void LabelsRespectGraphemeClustersAndDoNotCollideAcrossIcons()
    {
        var labels = new TaskbarLabels();
        var a = Mouse("first", "设备一 👩‍💻橙");
        var b = Mouse("second", "设备一 👩‍💻紫");
        var keyboard = Mouse("keyboard", "设备一 👩‍💻紫") with { Kind = DeviceKind.Keyboard };
        Assert.Equal(["👩‍💻橙", "👩‍💻紫", ""], labels.Resolve([a, b, keyboard]));
    }
}
