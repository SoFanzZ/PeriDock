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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PinOnlyBackupRevealsTheActualOwnerExactlyOnceAndSurvivesRestart(bool bound)
    {
        string alias = Device.Id;
        var primary = new ChannelKey("wire", LinkKind.Cable).Id;
        var archive = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(new() { Pinned = alias })));
        var live = new Preferences();
        string owner = bound ? primary : alias;
        if (bound) live.Groups[alias] = live.Groups[primary] = primary;
        live.Devices[owner] = new("Work", Hidden: true, Muted: true, Low: 35);
        var plan = archive.Preview(live, [owner]);
        Assert.True(plan.PinChanged && plan.RevealPinned);
        Assert.False(plan.PinSkipped);
        Assert.Equal(1, plan.Matched);
        Assert.Equal(1, plan.Changed);
        Assert.Equal(0, plan.Hidden);
        var dir = Directory.CreateTempSubdirectory("peridock-pin-");
        try
        {
            var file = new JsonSettings(dir.FullName);
            await using (var m = new DeviceMonitor(new Inventory(), [], live, new Clock()))
            await using (var writer = new SettingsWriter(file))
                Assert.True(m.Restore(plan, writer));
            var persisted = new JsonSettings(dir.FullName).Load().Value;
            Assert.Equal(owner, persisted.Pinned);
            Assert.Equal(live.For(owner) with { Hidden = false }, persisted.For(owner));
            Assert.Equal(0, archive.Preview(persisted, [owner]).Changed);
            var channel = new ChannelView(Device, LinkState.Online, Failure.None, [], [], false);
            Assert.Equal(owner, DeviceLayout.TrayCard(DeviceLayout.Cards([channel], persisted))?.Id);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task BackupImportRepairsDuplicateSlotsImmediately()
    {
        var first = Device.Id;
        var second = new ChannelKey("second", LinkKind.Cable).Id;
        var source = new Preferences();
        foreach (var id in new[] { first, second })
        {
            source.Devices[id] = new(ShowOnTaskbar: true, TaskbarRank: 2);
            source.PanelPositions[id] = new(Connected: 3);
        }
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(source)));
        var live = new Preferences();
        var result = Assert.IsType<Preferences>(await ApplyAsync(backup.Preview(live, [first, second]), live));
        Assert.Equal([2, 3], result.Devices.Values.Select(x => x.TaskbarRank).Order());
        Assert.Equal([3, 4], result.PanelPositions.Values.Select(x => x.Connected).Order());
        live.Devices["missing"] = new(Hidden: true, TaskbarRank: 2);
        live.PanelPositions["missing"] = new(Connected: 3);
        result = Assert.IsType<Preferences>(await ApplyAsync(backup.Preview(live, [first, second]), live));
        Assert.Equal(live.Devices["missing"], result.Devices["missing"]);
        Assert.Equal(live.PanelPositions["missing"], result.PanelPositions["missing"]);
        Assert.Equal([2, 3, 4], result.Devices.Values.Select(x => x.TaskbarRank).Order());
        Assert.Equal([3, 4, 5], result.PanelPositions.Values.Select(x => x.Connected).Order());
    }

    [Fact]
    public async Task MultipleFormerDevicesCannotRaceToWriteAGroupOrOverrideItsIndependentModes()
    {
        var radio = new ChannelKey("radio", LinkKind.Receiver).Id;
        var cable = new ChannelKey("cable", LinkKind.Cable).Id;
        var saved = new Preferences { Pinned = radio };
        saved.Devices[radio] = new("Radio", Low: 30);
        saved.Devices[cable] = new("Cable", Low: 40);
        var live = new Preferences();
        live.Groups[radio] = live.Groups[cable] = live.Groups[Device.Id] = Device.Id;
        live.Devices[Device.Id] = new("Work", Low: 35);
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(saved, true)));
        var plan = backup.Preview(live, [Device.Id]);
        Assert.True(plan.GroupedConflicts);
        Assert.Equal(2, plan.Skipped);
        Assert.Equal(1, plan.Changed);
        var result = Assert.IsType<Preferences>(await ApplyAsync(plan, live));
        Assert.Equal(Device.Id, result.Pinned);
        Assert.Equal(live.Devices, result.Devices);
        live.Groups[radio] = radio;
        Assert.Null(await ApplyAsync(plan, live));
    }

    [Fact]
    public async Task RepairedOrUnmatchedPinKeepsLocalPinAndShowsSkipReason()
    {
        var slot = new ChannelKey("shared", LinkKind.Receiver, 1);
        var old = slot with { Child = new('A', 32) };
        var source = new Preferences { Pinned = old.Id };
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(source)));
        var live = new Preferences { Pinned = Device.Id };
        live.Groups[old.Id] = Device.Id;
        live.Bindings[slot.Id] = new('B', 32);
        var review = backup.Preview(live, [Device.Id]);
        Assert.True(review.PinSkipped);
        Assert.Equal(1, review.Skipped);
        Assert.Equal(0, review.Changed);
        Assert.Equal(Device.Id, (await ApplyAsync(review, live))?.Pinned);
    }

    private sealed class MemoryStore : ISettingsStore
    {
        private Preferences saved = new();
        public LoadedSettings Load() => new(saved.Copy(), LoadStatus.Loaded);
        public void Save(Preferences value) => saved = value.Copy();
    }

    [Fact]
    public async Task KnownOfflineWiredConnectionWithoutMeasurementsMatchesByExactKeyOnly()
    {
        var cable = new Endpoint(new("wire", LinkKind.Cable), "Keyboard", DeviceKind.Keyboard,
            LinkState.Online, Vendor.NuPhy, Label: "Node 75 LP");
        var source = new Preferences();
        source.Devices[cable.Id] = new("Personal keyboard", Low: 35, Critical: 15);
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(source, true)));
        Preferences saved;
        await using (var online = new DeviceMonitor(new Inventory(cable), [], new(), new Clock()))
        {
            await online.RefreshAsync();
            saved = online.Settings;
            Assert.Empty(saved.Last);
            Assert.Equal(1, online.Preview(backup).Matched);
        }
        await using var offline = new DeviceMonitor(new Inventory(), [], saved, new Clock());
        await offline.RefreshAsync();
        var preview = offline.Preview(backup);
        Assert.Equal(1, preview.Matched);
        Assert.Equal(0, preview.Skipped);
        Assert.Empty(offline.Snapshot());
        await using var writer = new SettingsWriter(new MemoryStore());
        Assert.True(offline.Restore(preview, writer));
        Assert.Equal("Personal keyboard", offline.Settings.For(cable.Id).Alias);
        Assert.Equal(35, offline.Settings.For(cable.Id).Low);
        var other = new Preferences();
        other.KnownConnections[new ChannelKey("another", LinkKind.Cable).Id] = saved.KnownConnections[cable.Id];
        Assert.Equal(0, backup.Preview(other, []).Matched);
    }

    private static async Task<Preferences?> ApplyAsync(SettingsRestore preview, Preferences current)
    {
        await using var monitor = new DeviceMonitor(new Inventory(), [], current, new Clock());
        await using var writer = new SettingsWriter(new MemoryStore());
        return monitor.Restore(preview, writer) ? monitor.Settings : null;
    }

    [Fact]
    public async Task ARememberedSlotNeedsTheSameConfirmedChildAndStableBindingToRestore()
    {
        var slot = new ChannelKey("receiver", LinkKind.Receiver, 1);
        var child = slot with { Child = new string('A', 32) };
        var saved = new Preferences();
        saved.Devices[slot.Id] = new("Unconfirmed");
        saved.Devices[child.Id] = new("Confirmed");
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(saved, true)));
        var local = new Preferences();
        local.KnownConnections[slot.Id] = local.KnownConnections[child.Id] = new(DeviceKind.Mouse, Vendor.Atk, null);
        Assert.Equal(0, backup.Preview(local, []).Matched);
        local.Bindings[slot.Id] = new string('B', 32);
        local.Last[child.Id] = [];
        local.Devices[slot.Id] = new("Unconfirmed local slot");
        Assert.Equal(0, backup.Preview(local, []).Matched);
        local.Bindings[slot.Id] = child.Child!;
        var preview = backup.Preview(local, []);
        Assert.Equal(1, preview.Matched);
        local.Bindings.Clear();
        Assert.Null(await ApplyAsync(preview, local));
    }

    [Fact]
    public async Task OptionalTemplateAndInheritedThresholdsDoNotOverwriteUnrelatedPreferences()
    {
        var wire = new ChannelKey("wire", LinkKind.Cable).Id;
        var radio = new ChannelKey("radio", LinkKind.Receiver).Id;
        var source = new Preferences { Reminders = new(35, 15) };
        source.KnownConnections[wire] = new(DeviceKind.Keyboard, Vendor.NuPhy, "Node 75 LP");
        string json = SettingsBackup.Export(source);
        Assert.Contains("\"version\": 3", json);
        Assert.DoesNotContain(wire, json);
        Assert.DoesNotContain("Node 75 LP", json);
        var local = new Preferences { Reminders = new(28, 11) };
        local.KnownConnections[radio] = new(DeviceKind.Mouse, Vendor.Atk, null);
        local.Devices[wire] = new("Keep", 7, Muted: true) { Icon = DeviceIcon.Keyboard };
        var backup = SettingsBackup.Parse(Encoding.UTF8.GetBytes(json));
        var plan = backup.Preview(local, ["new"]);
        Assert.Equal(source.Reminders, plan.Reminders);
        Assert.Equal(1, plan.Matched);
        Assert.Equal(1, plan.Changed);
        Assert.Equal(1, plan.Muted);
        Assert.Null(await ApplyAsync(plan, local with { Reminders = new(22, 9) }));
        var restored = Assert.IsType<Preferences>(await ApplyAsync(plan, local));
        Assert.Equal(local.For(wire) with { Low = 35, Critical = 15 }, restored.For(wire));
        Assert.Equal(28, restored.For(radio).Low);
        Assert.Equal(11, restored.For("new").Critical);
        Assert.Equal(35, restored.For("later").Low);
        var legacy = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(source, includeReminders: false)));
        var legacyPlan = legacy.Preview(local, []);
        Assert.Null(legacyPlan.Reminders);
        Assert.Equal(local.Reminders, (await ApplyAsync(legacyPlan, local))!.Reminders);
        var standard = SettingsBackup.Parse(Encoding.UTF8.GetBytes(SettingsBackup.Export(new(), includeReminders: true)));
        Assert.Equal(ReminderTemplate.Standard, standard.Preview(local, []).Reminders);
    }

    [Fact]
    public void InvalidTemplateOrDuplicatedInheritedIdIsRejectedBeforePreview()
    {
        var source = Original() with { Reminders = new(33, 11) };
        var data = JsonNode.Parse(SettingsBackup.Export(source))!;
        void Reject() => Assert.Throws<InvalidDataException>(() =>
            SettingsBackup.Parse(Encoding.UTF8.GetBytes(data.ToJsonString())));
        data["reminders"]!["critical"] = 33;
        Reject();
        data["reminders"]!["critical"] = 11;
        data["inherited"]!.AsArray().Add(data["devices"]![0]!["key"]!.DeepClone());
        Reject();
        data["inherited"]!.AsArray().Clear();
        data["version"] = 1;
        Reject();
    }

    [Fact]
    public async Task IconsUseAnExplicitBackupRevisionAndLegacyImportsKeepExistingArtwork()
    {
        var settings = Original();
        var legacy = SettingsBackup.Export(settings);
        Assert.DoesNotContain("\"icon\"", legacy);
        settings.Devices[Device.Id] = settings.For(Device.Id) with { Icon = DeviceIcon.Earbuds };
        var text = SettingsBackup.Export(settings);
        Assert.DoesNotContain(Device.Id, text);
        Assert.Contains("\"version\": 2", text);
        Assert.Contains("Earbuds", text);
        var current = new Preferences { Devices = { [Device.Id] = new() { Icon = DeviceIcon.Speaker } } };
        async Task<DeviceIcon> Import(string json)
        {
            var store = new MemoryStore();
            await using var writer = new SettingsWriter(store);
            await using var monitor = new DeviceMonitor(new Inventory(), [], current, new Clock());
            var plan = SettingsBackup.Parse(Encoding.UTF8.GetBytes(json)).Preview(current, []);
            Assert.True(monitor.Restore(plan, writer));
            return store.Load().Value.For(Device.Id).Icon;
        }
        Assert.Equal(DeviceIcon.Speaker, await Import(legacy));
        Assert.Equal(DeviceIcon.Earbuds, await Import(text));
        foreach (var invalid in new[] { text.Replace("Earbuds", "bad-icon", StringComparison.Ordinal),
                     text.Replace("Earbuds", "Mouse,Keyboard", StringComparison.Ordinal),
                     text.Replace("Earbuds", "1", StringComparison.Ordinal),
                     text.Replace("\"theme\": \"Chestnut\"", "\"theme\": \"Jade,Iris\"", StringComparison.Ordinal),
                     text.Replace("\"version\": 2", "\"version\": 1", StringComparison.Ordinal),
                     legacy.Replace("\"version\": 1", "\"version\": 2", StringComparison.Ordinal) })
            Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(Encoding.UTF8.GetBytes(invalid)));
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
        Assert.True(plan.RevealPinned);
        Assert.False(result.For(Device.Id).Hidden);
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
