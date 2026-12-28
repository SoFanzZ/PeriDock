using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public class LocalRestoreTests
{
    private static readonly string Cable = new ChannelKey("abc", LinkKind.Cable).Id;
    private static readonly string Radio = new ChannelKey("def", LinkKind.Receiver).Id;
    private static readonly string Bluetooth = new ChannelKey("ghi", LinkKind.BluetoothLE).Id;
    private static readonly DateTimeOffset Now = new(2026, 10, 1, 2, 0, 0, TimeSpan.Zero);

    private static Preferences Saved() => new()
    {
        Theme = ColorTheme.Chestnut, Pinned = Bluetooth, Sort = ListOrder.Custom,
        Devices = { [Bluetooth] = new("自定义键盘", Low: 27, Critical: 9, DriverUrl: "https://example.org",
            SnoozeUntil: Now, TaskbarColor: 0xAABBCC, ShowOnTaskbar: true)
            { QuietDischarge = new(Now, 34, "main") } },
        Groups = { [Bluetooth] = Bluetooth, [Cable] = Bluetooth, [Radio] = Bluetooth },
        PreviouslySeparate = [Radio],
        KnownConnections = { [Cable] = new(DeviceKind.Keyboard, Vendor.NuPhy, "测试型号") },
        Reminders = new(38, 6), Expansion = new(false, true, true), PanelPositions = { [Bluetooth] = new(1, 2, 3) },
        Bindings = { ["never-export-slot"] = new('B', 32) }, HistoryEnabled = true, GamepadsEnabled = true,
        Alerts = { ["never-export-alert"] = AlertSeverity.Critical }, OfflineLevels = { ["never-export-level"] = 77 },
        Last = { ["never-export-reading"] = [new(new Clock().Cell(65), Now)] }
    };

    [Fact]
    public async Task LocalRestoreRepairsDuplicateSlotsWithoutRestarting()
    {
        var source = new Preferences();
        foreach (var id in new[] { Cable, Radio })
        {
            source.Devices[id] = new(ShowOnTaskbar: true, TaskbarRank: 2);
            source.PanelPositions[id] = new(Connected: 3);
        }
        var plan = LocalRestore.Preview(LocalRestore.Capture(source, Now), new());
        await using var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
        await using var writer = new SettingsWriter(new Store { Fail = false });
        Assert.True(monitor.RestoreLocal(plan, writer, null));
        Assert.Equal([2, 3], monitor.Settings.Devices.Values.Select(x => x.TaskbarRank).Order());
        Assert.Equal([3, 4], monitor.Settings.PanelPositions.Values.Select(x => x.Connected).Order());
    }

    [Fact]
    public async Task RestoringSeparateMembersAtAlertCapacityPreservesBothLatchesAcrossRestart()
    {
        var live = new Preferences { Groups = { [Bluetooth] = Bluetooth, [Radio] = Bluetooth } };
        live.Alerts[Bluetooth + "/main"] = AlertSeverity.Critical;
        live.BoundAlerts[Bluetooth + "/main"] = live.BoundAlerts[Radio + "/main"] = AlertSeverity.Critical;
        for (int i = 0; i < 1999; i++) live.Alerts[$"inactive-{i}/main"] = AlertSeverity.Low;
        var folder = Directory.CreateTempSubdirectory("PeriDock-restore-alerts-");
        try
        {
            var store = new JsonSettings(folder.FullName);
            var plan = LocalRestore.Preview(LocalRestore.Capture(new(), Now), live);
            // Both channels are absent while restoring. Neither should be
            // evicted just because the split creates a second card-level key.
            await using (var monitor = new DeviceMonitor(new Inventory(), [], live, new Clock()))
            await using (var writer = new SettingsWriter(store))
                Assert.True(monitor.RestoreLocal(plan, writer, null));
            var saved = store.Load();
            Assert.Equal(LoadStatus.Loaded, saved.Status);
            Assert.Empty(saved.Value.BoundAlerts);
            Assert.Equal(2000, saved.Value.Alerts.Count);
            Assert.Equal(AlertSeverity.Critical, saved.Value.Alerts[Bluetooth + "/main"]);
            Assert.Equal(AlertSeverity.Critical, saved.Value.Alerts[Radio + "/main"]);
            var clock = new Clock();
            var devices = new Inventory(
                new(new("ghi", LinkKind.BluetoothLE), "蓝牙", DeviceKind.Mouse, LinkState.Online),
                new(new("def", LinkKind.Receiver), "无线", DeviceKind.Mouse, LinkState.Online));
            await using var restarted = new DeviceMonitor(devices,
                [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(8))))], saved.Value, clock);
            await restarted.RefreshAsync(true);
            var sink = new Notifications();
            var cards = restarted.ReviewReminders(sink).Cards;
            Assert.Equal(2, cards.Count);
            Assert.All(cards, card => Assert.Equal(8, card.Percent));
            Assert.Empty(sink.Sent);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task RestoringBindingsProjectsLiveAlertsWithoutExportingTheirOrigins()
    {
        var live = new Preferences { Alerts = { [Radio + "/main"] = AlertSeverity.Critical } };
        var join = LocalRestore.Preview(LocalRestore.Capture(Saved(), Now), live);
        await using var monitor = new DeviceMonitor(new Inventory(), [], live, new Clock());
        await using var writer = new SettingsWriter(new Store { Fail = false });
        Assert.True(monitor.RestoreLocal(join, writer, null));
        var grouped = monitor.Settings;
        Assert.Equal(Bluetooth + "/main", Assert.Single(grouped.Alerts).Key);
        Assert.Equal(Radio + "/main", Assert.Single(grouped.BoundAlerts).Key);
        Assert.DoesNotContain("BoundAlerts", Encoding.UTF8.GetString(LocalRestore.Capture(grouped, Now)));
        var split = LocalRestore.Preview(LocalRestore.Capture(new(), Now), grouped);
        Assert.True(monitor.RestoreLocal(split, writer, null));
        Assert.Equal(Radio + "/main", Assert.Single(monitor.Settings.Alerts).Key);
        Assert.Empty(monitor.Settings.BoundAlerts);
    }

    [Fact]
    public async Task RestoreGroupsAndPersistentOptionsOnlyAndNeverMatchNames()
    {
        var bytes = LocalRestore.Capture(Saved(), Now);
        Assert.DoesNotContain("never-export", Encoding.UTF8.GetString(bytes));
        var live = new Preferences { HistoryDays = 30, CheckUpdatesOnStartup = false };
        var plan = LocalRestore.Preview(bytes, live);
        var group = Assert.Single(plan.Groups);
        Assert.Equal("自定义键盘", group.Label);
        Assert.Equal([LinkKind.BluetoothLE, LinkKind.Cable, LinkKind.Receiver], group.Modes);
        live.OfflineLevels[Cable] = 31;
        live.Bindings["live"] = new('C', 32);
        await using var monitor = new DeviceMonitor(new Inventory(), [], live, new Clock());
        await using var writer = new SettingsWriter(new Store { Fail = false });
        Assert.True(monitor.RestoreLocal(plan, writer, null));
        var result = monitor.Settings;
        Assert.Equal(31, Assert.Single(result.OfflineLevels).Value);
        Assert.Equal("live", Assert.Single(result.Bindings).Key);
        Assert.Empty(result.Last);
        Assert.Empty(result.Alerts);
        Assert.False(result.HistoryEnabled);
        Assert.False(result.GamepadsEnabled);
        Assert.False(result.CheckUpdatesOnStartup);
        Assert.Equal(30, result.HistoryDays);
        Assert.Equal(Saved().For(Bluetooth) with { QuietDischarge = null, SnoozeUntil = null }, result.For(Bluetooth));
        Assert.Equal(Saved().Reminders, result.Reminders);
        Assert.Equal(Bluetooth, result.Groups[Radio]);
        Assert.Contains(Radio, result.PreviouslySeparate);
        Assert.Equal(Saved().Expansion, result.Expansion);
        Assert.Equal(Saved().PanelPositions[Bluetooth], result.PanelPositions[Bluetooth]);
        var unknown = new Endpoint(new("same-model", LinkKind.Cable), "测试型号", DeviceKind.Keyboard, LinkState.Online);
        Assert.Equal(unknown.Id, DeviceLayout.GroupOf(unknown, result));
        live.Devices[Cable] = new(DriverUrl: "https://new.example");
        await using var changed = new DeviceMonitor(new Inventory(), [], live, new Clock());
        Assert.False(changed.RestoreLocal(plan, writer, null));
    }

    [Fact]
    public async Task SaveRollbackFirstAndKeepQueuedOldSavesFromWinningAfterRestart()
    {
        var dir = Directory.CreateTempSubdirectory("PeriDock-restore-");
        try
        {
            var initial = new Preferences { Theme = ColorTheme.Rose, Devices = { [Cable] = new("单独有线") } };
            await using var monitor = new DeviceMonitor(new Inventory(), [], initial, new Clock());
            var file = new JsonSettings(dir.FullName);
            var review = LocalRestore.Preview(LocalRestore.Capture(Saved(), Now), monitor.Settings);
            byte[]? before = null;
            await using (var sink = new SettingsWriter(file))
            {
                Assert.Throws<IOException>(() => monitor.RestoreLocal(review, sink, (_, _) => throw new IOException()));
                Assert.Equal(initial.Theme, monitor.Settings.Theme);
                for (int i = 0; i < 10; i++) sink.Schedule(monitor.Settings);
                Assert.True(monitor.RestoreLocal(review, sink, (b, _) => before = b));
                Assert.False(monitor.RestoreLocal(review, sink, null));
            }
            var loaded = file.Load();
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            Assert.Equal(Bluetooth, loaded.Value.Groups[Cable]);
            await using var next = new DeviceMonitor(new Inventory(), [], loaded.Value, new Clock());
            await using var writer = new SettingsWriter(file);
            Assert.True(next.RestoreLocal(LocalRestore.Preview(before!, next.Settings), writer, null));
            Assert.Empty(next.Settings.Groups);
            Assert.Equal("单独有线", file.Load().Value.For(Cable).Alias);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task NoPartialActivationOnDiskFailureAndAlwaysEndTemporaryPermissionOnSuccess()
    {
        var radio = new Endpoint(new("def", LinkKind.Receiver), "模拟", DeviceKind.Keyboard, LinkState.Online,
            PreviewProtocol: true);
        await using var monitor = new DeviceMonitor(new Inventory(radio), [], new(), new Clock());
        await monitor.RefreshAsync();
        monitor.SetPreview(radio.Id, true);
        var plan = LocalRestore.Preview(LocalRestore.Capture(Saved(), Now), monitor.Settings);
        var store = new Store();
        await using var writer = new SettingsWriter(store);
        Assert.Throws<IOException>(() => monitor.RestoreLocal(plan, writer, null));
        Assert.True(Assert.Single(monitor.Snapshot()).Active.PreviewEnabled);
        Assert.Empty(monitor.Settings.Groups);
        store.Fail = false;
        Assert.True(monitor.RestoreLocal(plan, writer, null));
        Assert.False(Assert.Single(monitor.Snapshot()).Active.PreviewEnabled);
    }

    private sealed class Store : ISettingsStore
    {
        public bool Fail { get; set; } = true;
        public LoadedSettings Load() => throw new NotSupportedException();
        public void Save(Preferences value) { if (Fail) throw new IOException(); }
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("null")]
    [InlineData("v2")]
    [InlineData("invalid")]
    [InlineData("levels")]
    public void RejectUnsupportedOrUntrustedContent(string field)
    {
        var json = JsonNode.Parse(LocalRestore.Capture(Saved(), Now))!;
        var p = json["Profile"]!;
        switch (field)
        {
            case "null": p["Devices"] = null; break;
            case "v2": json["Version"] = 2; break;
            case "invalid": p["Groups"]!["unparseable"] = Cable; break;
            case "levels": p["OfflineLevels"]![Radio] = 80; break;
            default: json["Unknown"] = true; break;
        }
        Assert.Throws<InvalidDataException>(() => LocalRestore.Preview(Encoding.UTF8.GetBytes(json.ToJsonString()), new()));
    }
}
