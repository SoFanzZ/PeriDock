using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SettingsBackupTests
{
    private static readonly Endpoint Device = new(new("unique-source", LinkKind.Bluetooth), "Private name",
        DeviceKind.Headset, LinkState.Online, SystemPercent: 66);

    private static Preferences Original() => new()
    {
        Theme = ColorTheme.Chestnut, TransparentTaskbar = false, Sort = ListOrder.Custom,
        Taskbar = new(null, 344, TaskbarDensity.Compact), Pinned = Device.Id,
        Devices =
        {
            [Device.Id] = new("personal alias", 31, Hidden: true, Paused: true, Muted: true, Low: 35,
                Critical: 15, DriverUrl: "https://example.org/private", ShowOnTaskbar: true,
                TaskbarColor: 0x00AAFF, ChargeTarget: 90, TaskbarRank: 1),
            ["unmatched-secret"] = new("second")
        },
        PanelPositions = { [Device.Id] = new(1, 3, 2) },
        HistoryEnabled = true, HistoryDays = 30, HistoryPaused = true,
        Groups = { ["paired-other"] = Device.Id },
        OfflineLevels = { [Device.Id] = 65 },
        Bindings = { ["channel"] = new string('A', 32) }
    };

    private sealed class MemoryStore : ISettingsStore
    {
        private Preferences saved = new();
        public LoadedSettings Load() => new(saved.Copy(), LoadStatus.Loaded);
        public void Save(Preferences value) => saved = value.Copy();
    }

    [Fact]
    public async Task DefaultsStripAliasesLinksRuntimeAndDirectDeviceIdentifiers()
    {
        string text = SettingsBackup.Export(Original());
        foreach (var value in new[] { "personal alias", "example.org", "history", "url", "binding", "offline",
            "groups", "paused", "unmatched-secret", Device.Id, Device.Name, Device.BusId })
            Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase);
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(text));
        var live = new Preferences
        {
            Devices = { [Device.Id] = new("local", DriverUrl: "https://local.example.com/") },
            CheckUpdatesOnStartup = false
        };
        var plan = backup.Preview(live, []);
        Assert.Equal(1, plan.Matched);
        Assert.Equal(1, plan.Skipped);
        Assert.Equal(1, plan.Changed);
        Assert.False(plan.IncludesAliases);
        var store = new MemoryStore();
        await using var writer = new SettingsWriter(store);
        await using var monitor = new DeviceMonitor(new Inventory(), [], live, new Clock());
        Assert.True(monitor.Restore(plan, writer));
        var result = store.Load().Value;
        Assert.Equal("local", result.For(Device.Id).Alias);
        Assert.Equal("https://local.example.com/", result.For(Device.Id).DriverUrl);
        Assert.Equal(35, result.For(Device.Id).Low);
        Assert.False(result.For(Device.Id).Paused);
        Assert.True(result.For(Device.Id).Hidden);
        Assert.Equal(90, result.For(Device.Id).ChargeTarget);
        Assert.Equal(0x00AAFF, result.For(Device.Id).TaskbarColor);
        Assert.Equal(2, result.PanelPositions[Device.Id].Hidden);
        Assert.Equal(Device.Id, result.Pinned);
        Assert.False(result.HistoryEnabled || result.CheckUpdatesOnStartup);
        Assert.Empty(result.Groups);
        Assert.Equal(ColorTheme.Jade, live.Theme);
        await using var changed = new DeviceMonitor(new Inventory(), [], live with { Theme = ColorTheme.Iris }, new Clock());
        Assert.False(changed.Restore(plan, writer));
        var fresh = live.Copy();
        fresh.OfflineLevels[Device.Id] = 12;
        await using var current = new DeviceMonitor(new Inventory(), [], fresh, new Clock());
        Assert.True(current.Restore(plan, writer));
        Assert.Equal(12, current.Settings.OfflineLevels[Device.Id]);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("unknown")]
    [InlineData("alias")]
    [InlineData("duplicate")]
    [InlineData("badkey")]
    [InlineData("positions")]
    [InlineData("threshold")]
    [InlineData("color")]
    [InlineData("target")]
    [InlineData("empty")]
    [InlineData("display")]
    [InlineData("missing")]
    public void InvalidBackupCannotBecomeAPreview(string mutation)
    {
        var node = JsonNode.Parse(SettingsBackup.Export(Original()))!.AsObject();
        var devices = node["devices"]!.AsArray();
        var device = devices[0]!;
        switch (mutation)
        {
            case "version": node["version"] = 99; break;
            case "unknown": device["driverUrl"] = "https://example.org"; break;
            case "alias": device["alias"] = "injected"; break;
            case "duplicate": devices.Add(device.DeepClone()); break;
            case "badkey": device["key"] = Device.Id; break;
            case "positions": device["positions"] = new JsonObject { ["hidden"] = 999 }; break;
            case "threshold": device["low"] = 10; device["critical"] = 20; break;
            case "color": device["taskbarColor"] = -1; break;
            case "target": device["chargeTarget"] = 11; break;
            case "empty": devices[0] = null; break;
            case "display": node["taskbar"]!["display"] = "not-a-display"; break;
            case "missing": node.Remove("theme"); break;
        }
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(Encoding.UTF8.GetBytes(node.ToJsonString())));
    }

    [Fact]
    public async Task PreviewWithOptionalAliasesCommitsAtomicallyWithoutResumingOrTouchingLiveData()
    {
        var home = Directory.CreateTempSubdirectory("PeriDock-import-");
        try
        {
            string path = Path.Combine(home.FullName, "备份.json");
            await LocalExport.SaveAsync(path, SettingsBackup.Export(Original(), includeAliases: true));
            var backup = await SettingsBackup.ReadAsync(path);
            var time = new Clock();
            await using var monitor = new DeviceMonitor(new Inventory(Device), [new Adapters.BluetoothAdapter(time)], new(), time);
            await monitor.RefreshAsync();
            var plan = monitor.Preview(backup);
            Assert.True(plan.IncludesAliases);
            Assert.Equal(1, plan.Matched);
            Assert.Equal(66, Assert.Single(monitor.Snapshot()).Percent);
            var store = new JsonSettings(home.FullName);
            await using (var writer = new SettingsWriter(store))
            {
                for (int i = 0; i < 20; i++) writer.Schedule(monitor.Settings);
                Assert.True(monitor.Restore(plan, writer));
                Assert.False(monitor.Restore(plan, writer));
            }
            var restored = store.Load();
            Assert.Equal(LoadStatus.Loaded, restored.Status);
            Assert.Equal(ColorTheme.Chestnut, restored.Value.Theme);
            Assert.Equal(344, restored.Value.Taskbar.Position);
            Assert.Equal("personal alias", restored.Value.For(Device.Id).Alias);
            Assert.Equal(66, Assert.Single(monitor.Snapshot()).Percent);
            Assert.Single(restored.Value.Last);
            Assert.False(restored.Value.HistoryEnabled);
            using (var file = File.OpenWrite(path)) file.SetLength(2 * 1024 * 1024 + 1);
            await Assert.ThrowsAsync<InvalidDataException>(() => SettingsBackup.ReadAsync(path));
        }
        finally { home.Delete(true); }
    }

    private sealed class FailedStore : ISettingsStore
    {
        public LoadedSettings Load() => new(new(), LoadStatus.New);
        public void Save(Preferences value) => throw new IOException("simulated failure");
    }

    [Fact]
    public async Task WriteFailureLeavesLiveSettingsUnchangedAndNoRestoreEventIsSent()
    {
        await using var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
        await using var writer = new SettingsWriter(new FailedStore());
        var plan = monitor.Preview(SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(Original()))));
        int changes = 0;
        monitor.Changed += () => changes++;
        Assert.Throws<IOException>(() => monitor.Restore(plan, writer));
        Assert.Equal(ColorTheme.Jade, monitor.Settings.Theme);
        Assert.Empty(monitor.Settings.Devices);
        Assert.Equal(0, changes);
    }
}
