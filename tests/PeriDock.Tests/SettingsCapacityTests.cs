using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SettingsCapacityTests : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory("PeriDock-capacity-").FullName;
    private readonly Clock clock = new();
    private static readonly Endpoint Mouse = new(new("new", LinkKind.Receiver, 1), "新鼠标", DeviceKind.Mouse, LinkState.Unknown);
    private static readonly string Token = new('A', 32);
    public void Dispose() => Directory.Delete(path, recursive: true);

    private Preferences Full()
    {
        var settings = new Preferences();
        for (int i = 0; i < 500; i++)
        {
            string key = "existing-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            settings.Last[key] = [new(clock.Cell(79), clock.GetUtcNow())];
            settings.Bindings[key] = Token;
            settings.OfflineLevels[key] = 77;
            settings.Devices[key] = new("已配置", Low: 31);
            foreach (string part in new[] { "main", "left", "right", "case" })
                settings.Alerts[key + "/" + part] = AlertSeverity.Low;
        }
        return settings;
    }

    [Fact]
    public async Task NewBatteryAndReceiverCannotBreakSavingExistingPreferences()
    {
        var store = new JsonSettings(path);
        store.Save(Full());
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(9)) with { BindingToken = Token }));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], store.Load().Value, clock);
        var output = new Notifications();
        var writes = new List<Preferences>();
        monitor.SaveRequested += writes.Add;
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(9, card.Percent);
        Assert.Equal(Token, card.Device.Key.Child);
        monitor.ReviewReminders(output);
        clock.Advance();
        await monitor.RefreshAsync();
        monitor.ReviewReminders(output);
        Assert.Single(output.Sent);
        Assert.Equal(card.Id, Assert.Single(monitor.Snapshot()).Id);
        monitor.Configure("existing-0", new("已修改", Low: 35));
        foreach (var snapshot in writes) store.Save(snapshot);
        var restored = store.Load().Value;
        Assert.Equal("已修改", restored.For("existing-0").Alias);
        Assert.Equal(500, restored.Devices.Count);
        Assert.True(restored.Alerts.Count <= 2000);
        Assert.Equal(AlertSeverity.Critical, restored.Alerts[card.Id + "/" + Cell.Main]);
    }

    [Fact]
    public void TooManyActiveAlertLatchesDoNotMutateTheRunningSessionOrPreventSaves()
    {
        var store = new JsonSettings(path);
        var prefs = Full();
        prefs.Alerts["live/main"] = AlertSeverity.Critical;
        store.Save(prefs);
        Assert.Equal(2001, prefs.Alerts.Count);
        Assert.Equal(AlertSeverity.Critical, prefs.Alerts["live/main"]);
        var restored = store.Load();
        Assert.Equal(LoadStatus.Loaded, restored.Status);
        Assert.Equal(2000, restored.Value.Alerts.Count);
        Assert.Equal("已配置", restored.Value.For("existing-0").Alias);
    }

    [Fact]
    public void LargeSettingsCanLoseIndentationButNotUserDataOrTheLastValidFile()
    {
        var store = new JsonSettings(path);
        var prefs = Full();
        void Fill(int count)
        {
            var parts = Enumerable.Range(0, count).Select(i => new RecordedCell(
                clock.Cell(45, "part-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                clock.GetUtcNow())).ToArray();
            foreach (var key in prefs.Last.Keys) prefs.Last[key] = parts;
        }
        Fill(10);
        store.Save(prefs);
        var text = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("\n", text);
        var restored = store.Load().Value;
        Assert.Equal(500, restored.Last.Count);
        Assert.All(restored.Last.Values, cells => Assert.Equal(10, cells.Count));
        Assert.Equal("已配置", restored.For("existing-0").Alias);
        Fill(Observation.MaxParts);
        Assert.Throws<InvalidDataException>(() => store.Save(prefs));
        Assert.Equal(text, File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(path, "*.tmp"));
    }

    [Fact]
    public async Task NewUserChangesCannotInvalidateOtherPreferencesWhenFull()
    {
        var store = new JsonSettings(path);
        var full = Full() with { Pinned = Mouse.Id };
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [], full, clock);
        await monitor.RefreshAsync();
        var snapshots = new List<Preferences>();
        monitor.SaveRequested += snapshots.Add;
        Assert.Throws<DeviceCapacityException>(() => monitor.Configure(Mouse.Id, new("不可用")));
        Assert.Throws<DeviceCapacityException>(() => monitor.Snooze(Mouse.Id, TimeSpan.FromHours(1)));
        Assert.False(monitor.TrySetHidden(Mouse.Id, true));
        Assert.Equal(Mouse.Id, monitor.Settings.Pinned);
        Assert.Equal(new DeviceSettings(), monitor.Settings.For(Mouse.Id));
        Assert.Empty(snapshots);
        monitor.SetTheme(ColorTheme.Rose);
        store.Save(Assert.Single(snapshots));
        Assert.Equal(ColorTheme.Rose, store.Load().Value.Theme);
    }

    [Fact]
    public async Task CapacityFailureKeepsAConfirmedPairIntact()
    {
        var full = Full();
        full.Devices.Remove("existing-0");
        full.Devices["confirmed-identity"] = new("共用设置");
        var first = Mouse with { ConfirmedIdentity = "identity" };
        var second = first with { Key = new("usb", LinkKind.Cable), Connection = LinkState.Online };
        await using var monitor = new DeviceMonitor(new Inventory(first, second), [], full, clock);
        await monitor.RefreshAsync();
        var combined = Assert.Single(monitor.Snapshot());
        Assert.True(combined.CanSplit);
        Assert.Throws<DeviceCapacityException>(() => monitor.Split(combined.Id));
        var intact = Assert.Single(monitor.Snapshot());
        Assert.Equal("共用设置", intact.Title);
        Assert.Equal(2, intact.Channels.Count);
        Assert.Empty(monitor.Settings.Groups);
        new JsonSettings(path).Save(monitor.Settings);
    }

    [Fact]
    public async Task FullOfflineMapStillRejectsAnUnchangedWindowsProperty()
    {
        var headset = new Endpoint(new("new-headset", LinkKind.Bluetooth), "新耳机", DeviceKind.Headset, LinkState.Offline)
            { SystemPercent = 72 };
        var inventory = new Inventory(headset);
        var brand = new TestBrand((d, _) => Task.FromResult(
            Observation.Report(clock.Cell(d.SystemPercent, source: Origin.Windows))));
        await using var monitor = new DeviceMonitor(inventory, [brand], Full(), clock);
        await monitor.RefreshAsync();
        inventory.Items = [headset with { Connection = LinkState.Online }];
        clock.Advance();
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(Failure.Cached, Assert.Single(monitor.Snapshot()).Active.Error);
        new JsonSettings(path).Save(monitor.Settings);
        inventory.Items = [headset with { Connection = LinkState.Online, SystemPercent = 69 }];
        clock.Advance();
        await monitor.RefreshAsync();
        Assert.Equal(69, Assert.Single(monitor.Snapshot()).Percent);
        new JsonSettings(path).Save(monitor.Settings);
    }
}
