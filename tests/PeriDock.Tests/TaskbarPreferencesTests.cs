using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class TaskbarPreferencesTests
{
    [Fact]
    public async Task IndependentOrderSurvivesReconnectAndDoesNotReorderThePanel()
    {
        var clock = new Clock();
        var a = new Endpoint(new("a", LinkKind.Receiver), "A", DeviceKind.Mouse, LinkState.Online);
        var b = a with { Name = "B", Key = new("b", LinkKind.Receiver) };
        var inventory = new Inventory(a, b);
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(60))));
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        monitor.Configure(a.Id, new(ShowOnTaskbar: true));
        monitor.Configure(b.Id, new(ShowOnTaskbar: true));
        await monitor.RefreshAsync();
        Assert.False(monitor.MoveTaskbarDevice(a.Id, -1));
        Assert.False(monitor.MoveTaskbarDevice("other", 1));
        Assert.False(monitor.MoveTaskbarDevice(b.Id, 2));
        Assert.True(monitor.MoveTaskbarDevice(b.Id, -1));
        Assert.Equal(["A", "B"], monitor.Snapshot().Select(x => x.Title));
        inventory.Items = [a];
        await monitor.RefreshAsync();
        Assert.Equal("A", Assert.Single(TaskbarDevices.Select(monitor.Snapshot(), false)).Title);
        inventory.Items = [b, a];
        await monitor.RefreshAsync();
        Assert.Equal(["B", "A"], TaskbarDevices.Select(monitor.Snapshot(), false).Select(x => x.Title));
    }

    [Fact]
    public void ValidPlacementAndTargetRoundTripWhileOldSettingsUseAutomaticPlacement()
    {
        var directory = Directory.CreateTempSubdirectory("peridock-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"a":{"alias":"keep"}}}""");
            var loaded = store.Load().Value;
            Assert.Equal(new TaskbarPreferences(), loaded.Taskbar);
            loaded.Devices["a"] = loaded.For("a") with { TaskbarRank = 0, ChargeTarget = 80 };
            var settings = new TaskbarPreferences(@"\\.\DISPLAY2", 382, TaskbarDensity.Compact, TaskbarStyle.Ring, false);
            Assert.True(settings.IsValid);
            store.Save(loaded with { Taskbar = settings });
            var second = store.Load().Value;
            Assert.Equal(settings, second.Taskbar);
            Assert.Equal(loaded.For("a"), second.For("a"));
            Assert.False((settings with { Display = @"C:\path" }).IsValid);
            Assert.False((settings with { Position = -1 }).IsValid);
            Assert.False((settings with { Position = 1001 }).IsValid);
            Assert.False((settings with { Style = (TaskbarStyle)99 }).IsValid);
            Assert.False(new DeviceSettings(ChargeTarget: -1).IsValid);
            Assert.False(new DeviceSettings(TaskbarRank: 500).IsValid);
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("", TaskbarStyle.Bar, true)]
    [InlineData(""","style":"Future","showPercentage":false""", TaskbarStyle.Bar, false)]
    [InlineData(""","style":"Ring","showPercentage":{}""", TaskbarStyle.Ring, true)]
    public void MissingOrInvalidAppearanceDoesNotResetPositionOrDeviceSettings(string fields, TaskbarStyle style, bool digits)
    {
        var directory = Directory.CreateTempSubdirectory("peridock-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            File.WriteAllText(store.FilePath,
                """{"schema":2,"taskbar":{"position":370,"density":"Compact" """ + fields +
                """},"devices":{"a":{"alias":"keep","showOnTaskbar":true}}}""");
            var loaded = store.Load();
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            Assert.Equal(new TaskbarPreferences(null, 370, TaskbarDensity.Compact, style, digits), loaded.Value.Taskbar);
            Assert.Equal(new DeviceSettings("keep", ShowOnTaskbar: true), loaded.Value.For("a"));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettingsBackupRestoresBothAppearanceFieldsAndSupportsLegacyBackups(bool legacy)
    {
        var directory = Directory.CreateTempSubdirectory("peridock-");
        try
        {
            var placement = new TaskbarPreferences(Position: 345, Style: TaskbarStyle.Ring, ShowPercentage: false);
            var node = JsonNode.Parse(SettingsBackup.Export(new() { Taskbar = placement }))!;
            var taskbar = node["taskbar"]!.AsObject();
            if (legacy)
            {
                taskbar.Remove("style");
                taskbar.Remove("showPercentage");
            }
            var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(node.ToJsonString()));
            var store = new JsonSettings(directory.FullName);
            await using var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
            await using var writer = new SettingsWriter(store);
            Assert.True(monitor.Restore(monitor.Preview(backup), writer));
            var expected = legacy ? new TaskbarPreferences(Position: 345) : placement;
            Assert.Equal(expected, monitor.Settings.Taskbar);
            Assert.Equal(expected, store.Load().Value.Taskbar);

            taskbar["style"] = "Unknown";
            Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(Encoding.UTF8.GetBytes(node.ToJsonString())));
        }
        finally { directory.Delete(true); }
    }
}
