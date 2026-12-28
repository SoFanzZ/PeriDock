using PeriDock.Application;
using PeriDock.Application.Storage;

namespace PeriDock.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory("PeriDock-test-").FullName;
    public void Dispose() => Directory.Delete(path, recursive: true);

    [Fact]
    public async Task NearLinkRemembersOnlyTheCatalogueModelAndKeepsItInTheOfflinePicker()
    {
        var device = new Core.Endpoint(new("star", Core.LinkKind.NearLink), "private Windows name",
            Core.DeviceKind.Mouse, Core.LinkState.Online, Core.Vendor.Atk, Label: "ATK X1 Ultimate", PreviewProtocol: true);
        var store = new JsonSettings(path);
        await using (var first = new DeviceMonitor(new Inventory(device), [], new(), new Clock()))
        {
            await first.RefreshAsync();
            store.Save(first.Settings);
        }
        Assert.DoesNotContain(device.Name, File.ReadAllText(store.FilePath));
        var prefs = store.Load().Value;
        Assert.Equal(device.Label, prefs.KnownConnections[device.Id].NearLinkModel);
        await using var restored = new DeviceMonitor(new Inventory(), [], prefs, new Clock());
        await restored.RefreshAsync();
        Assert.Equal(device.Label, Assert.Single(restored.RememberedConnections()).Title);
        Assert.Empty(restored.Snapshot());
    }

    [Fact]
    public void PendingPreferencesKeepTheirOriginalReadOnlyMeasurementsUntilSaved()
    {
        var store = new JsonSettings(path);
        var time = new Clock();
        var samples = new Telemetry(time: time);
        samples.Apply(Core.Observation.Report(time.Cell(48)), time.GetUtcNow());
        var queued = new Preferences { Last = { ["mouse"] = samples.Last } };
        time.Advance();
        samples.Apply(Core.Observation.Report(time.Cell(39)), time.GetUtcNow());
        store.Save(queued);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(48, Assert.Single(loaded.Value.Last["mouse"]).Value.Percent);
        Assert.Equal(39, Assert.Single(samples.Last).Value.Percent);
    }

    [Fact]
    public void BroadcastSourceRequiresNewReaderOnlyWhileRetained()
    {
        var store = new JsonSettings(path);
        var clock = new Clock();
        var settings = new Preferences();
        settings.Last["earphones"] = [new(clock.Cell(60, "left", source: Core.Origin.BluetoothAdvert), clock.GetUtcNow())];
        store.Save(settings);
        Assert.Contains("\"schema\": 11", File.ReadAllText(store.FilePath));
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(Core.Origin.BluetoothAdvert, Assert.Single(loaded.Value.Last["earphones"]).Value.Source);
        Assert.Null(loaded.Value.AlternateRollback);
        loaded.Value.Last.Clear();
        store.Save(loaded.Value);
        Assert.Contains("\"schema\": 2", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void AChargeOnlyRecordCannotBeMisreadAsInvalidSettingsByV5()
    {
        var store = new JsonSettings(path);
        var clock = new Clock();
        var preferences = new Preferences();
        var sample = clock.Cell(null, charge: Core.ChargeState.Charging) with { ChargeOnly = true };
        preferences.Last["controller"] = [new(sample, clock.GetUtcNow())];
        store.Save(preferences);
        Assert.Contains("\"schema\": 6", File.ReadAllText(store.FilePath));
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.True(Assert.Single(loaded.Value.Last["controller"]).Value.ChargeOnly);
        loaded.Value.Last.Clear();
        store.Save(loaded.Value);
        Assert.Contains("\"schema\": 2", File.ReadAllText(store.FilePath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StaleBackupDoesNotRestorePermissionsOrConsumeUnfinishedFiles(bool corrupt)
    {
        var store = new JsonSettings(path);
        var prior = new Preferences
        {
            HistoryEnabled = true, GamepadsEnabled = true, GlanceKey = GlanceShortcut.CtrlAltB,
            CheckUpdatesOnStartup = true, Theme = ColorTheme.Ocean
        };
        prior.Devices["radio"] = new(Alias: "原键盘");
        prior.Groups["cable"] = "radio";
        store.Save(prior);
        var valid = store.Load().Value;
        Assert.True(valid.CheckUpdatesOnStartup && valid.GamepadsEnabled && valid.HistoryEnabled && !valid.HistoryPaused);
        Assert.Equal(prior.GlanceKey, valid.GlanceKey);
        var staging = store.FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.Copy(store.FilePath, staging);
        store.Save(new() { CheckUpdatesOnStartup = false });
        if (corrupt) File.WriteAllText(store.FilePath, "{");
        else File.Delete(store.FilePath);
        var recovered = store.Load();
        Assert.Equal(LoadStatus.Restored, recovered.Status);
        var value = recovered.Value;
        Assert.True(value.HistoryEnabled && value.HistoryPaused);
        Assert.False(value.CheckUpdatesOnStartup || value.GamepadsEnabled);
        Assert.Equal(GlanceShortcut.Disabled, value.GlanceKey);
        Assert.Equal("radio", value.Groups["cable"]);
        Assert.Equal("原键盘", value.For("radio").Alias);
        Assert.Equal(ColorTheme.Ocean, value.Theme);
        Assert.True(File.Exists(staging));
        store.Save(value);
        Assert.True(store.Load().Value.HistoryPaused);
    }

    [Fact]
    public void InaccessiblePrimaryCannotFallBackToAnOlderBackup()
    {
        var store = new JsonSettings(path);
        store.Save(new());
        File.Move(store.FilePath, store.BackupPath);
        Directory.CreateDirectory(store.FilePath);
        var result = store.Load();
        Assert.Equal(LoadStatus.ReadOnly, result.Status);
        Assert.False(result.Value.CheckUpdatesOnStartup);
        Assert.Throws<UnauthorizedAccessException>(() => store.Save(new()));
    }

    [Fact]
    public void InterruptedHistoryIsNeverLoadedAndOnlyExactStagingFilesArePurged()
    {
        var history = new JsonHistory(path);
        var interrupted = history.FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var unrelated = new[]
        {
            history.FilePath + ".user.tmp", history.FilePath + ".not-a-guid.tmp",
            interrupted + ".txt", Path.Combine(path, "settings.json." + Guid.NewGuid().ToString("N") + ".tmp")
        };
        foreach (string other in unrelated) File.WriteAllText(other, "keep");
        Assert.False(history.MayHaveArchive);
        File.WriteAllText(interrupted, "{");
        Assert.True(history.MayHaveArchive);
        Assert.Empty(history.Load(DateTimeOffset.UtcNow).Snapshot().Series);
        Assert.True(File.Exists(interrupted));
        history.Save(null);
        Assert.False(history.MayHaveArchive);
        Assert.All(unrelated, other => Assert.Equal("keep", File.ReadAllText(other)));
    }

    [Fact]
    public void ShortcutsOptInOnlyAndAreNeverGrantedByLegacyOrUnrecognizedSettings()
    {
        var store = new JsonSettings(path);
        store.Save(new() { GlanceKey = GlanceShortcut.CtrlShiftF9, Theme = ColorTheme.Ocean });
        var text = File.ReadAllText(store.FilePath);
        Assert.Contains("\"schema\": 7", text);
        Assert.Equal(GlanceShortcut.CtrlShiftF9, store.Load().Value.GlanceKey);
        File.WriteAllText(store.FilePath, text.Replace("CtrlShiftF9", "Other", StringComparison.Ordinal));
        Assert.Equal(GlanceShortcut.Disabled, store.Load().Value.GlanceKey);
        Assert.Equal(ColorTheme.Ocean, store.Load().Value.Theme);
        File.WriteAllText(store.FilePath, text.Replace("\"schema\": 7", "\"schema\": 6", StringComparison.Ordinal));
        Assert.Equal(GlanceShortcut.Disabled, store.Load().Value.GlanceKey);
        store.Save(new());
        Assert.DoesNotContain("glanceKey", File.ReadAllText(store.FilePath));
        Assert.Contains("\"schema\": 2", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public async Task GlanceChangesAreIndependentAndOnlySaveOncePerChange()
    {
        var store = new JsonSettings(path);
        await using var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
        int writes = 0;
        monitor.SaveRequested += settings => { writes++; store.Save(settings); };
        var shortcut = new GlanceShortcut(7, 'K');
        Assert.Equal("Ctrl + Alt + Shift + K", shortcut.Label);
        Assert.Equal("Ctrl + Num 9", new GlanceShortcut(2, 0x69).Label);
        Assert.Equal("Alt + F11", new GlanceShortcut(1, 0x7A).Label);
        Assert.Equal("Ctrl + 0", new GlanceShortcut(2, '0').Label);
        monitor.SetGlanceKey(shortcut);
        monitor.SetGlanceKey(shortcut);
        Assert.Equal(4, store.Load().Value.GlanceSeconds);
        Assert.Equal(shortcut, store.Load().Value.GlanceKey);
        monitor.SetGlanceSeconds(60);
        monitor.SetGlanceSeconds(60);
        Assert.Equal(2, writes);
        Assert.Contains("\"schema\": 8", File.ReadAllText(store.FilePath));
        var restored = store.Load().Value;
        Assert.Equal(60, restored.GlanceSeconds);
        Assert.Equal(shortcut, restored.GlanceKey);
        monitor.SetGlanceKey(GlanceShortcut.Disabled);
        Assert.Equal(60, store.Load().Value.GlanceSeconds);
        Assert.DoesNotContain("glanceKey", File.ReadAllText(store.FilePath));
        // Loading the older backup must not silently reinstate the custom hotkey.
        File.WriteAllText(store.FilePath, "{");
        var recovery = store.Load();
        Assert.Equal(LoadStatus.Restored, recovery.Status);
        Assert.Equal(GlanceShortcut.Disabled, recovery.Value.GlanceKey);
        Assert.Equal(60, recovery.Value.GlanceSeconds);
    }

    [Fact]
    public async Task GlanceRejectsUnsafeShortcutsAndOutOfRangeDurationsWithoutSaving()
    {
        await using var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
        int writes = 0;
        monitor.SaveRequested += _ => writes++;
        GlanceShortcut[] rejected =
        [
            new(0, 'A'), new(4, 'A'), new(10, 'A'), new(1, 0x73), new(2, 0x7B),
            new(2, 0), new(3, 0x20), new(2, 0x6A), new(0x4003, 'B')
        ];
        foreach (var shortcut in rejected)
            Assert.Throws<ArgumentOutOfRangeException>(() => monitor.SetGlanceKey(shortcut));
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.SetGlanceSeconds(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.SetGlanceSeconds(61));
        Assert.Equal(0, writes);
        Assert.Equal(GlanceShortcut.Disabled, monitor.Settings.GlanceKey);
        Assert.Equal(4, monitor.Settings.GlanceSeconds);
    }

    [Theory]
    [InlineData(7, """{"modifiers":2,"key":65}""", "15", 4)]
    [InlineData(7, """{"modifiers":3,"key":66}""", "1", 4)]
    [InlineData(8, """{"modifiers":1,"key":115}""", "1", 1)]
    [InlineData(8, """{"modifiers":2,"key":90,"unexpected":1}""", "60", 60)]
    [InlineData(8, """{"modifiers":2}""", "0", 4)]
    [InlineData(8, """{"modifiers":4,"key":66}""", "61", 4)]
    [InlineData(8, "1", "[1]", 4)]
    [InlineData(8, "null", "null", 4)]
    public void DamagedGlanceOptionsNeverResetUnrelatedPreferences(int schema, string key, string seconds, int expected)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, $$$"""
            {"schema":{{{schema}}},"theme":"Ocean","glanceKey":{{{key}}},"glanceSeconds":{{{seconds}}}}
            """);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(ColorTheme.Ocean, loaded.Value.Theme);
        Assert.Equal(GlanceShortcut.Disabled, loaded.Value.GlanceKey);
        Assert.Equal(expected, loaded.Value.GlanceSeconds);
    }

    [Fact]
    public void NamedShortcutRemainsCompatibleWhenChangingOnlyTheDisplayDuration()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":7,"glanceKey":"ctrlaltf10"}""");
        var original = store.Load().Value;
        Assert.Equal(GlanceShortcut.CtrlAltF10, original.GlanceKey);
        store.Save(original with { GlanceSeconds = 1 });
        var updated = store.Load().Value;
        Assert.Equal(1, updated.GlanceSeconds);
        Assert.Equal(GlanceShortcut.CtrlAltF10, updated.GlanceKey);
        store.Save(updated with { GlanceSeconds = 4 });
        Assert.Contains("\"schema\": 7", File.ReadAllText(store.FilePath));
        Assert.DoesNotContain("glanceSeconds", File.ReadAllText(store.FilePath));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(7, 2)]
    [InlineData(30, 3)]
    public void ExtendedHistoryIsProtectedFromOlderBuilds(int days, int schema)
    {
        var store = new JsonSettings(path);
        store.Save(new Preferences { HistoryDays = days, HistoryEnabled = true });
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(schema, json.RootElement.GetProperty("schema").GetInt32());
        Assert.Equal(days, store.Load().Value.HistoryDays);
    }

    [Fact]
    public void IconChoiceRoundTripsAndAnUnknownIconDefaultsWithoutLosingSettings()
    {
        var store = new JsonSettings(path);
        var settings = new Preferences();
        settings.Devices["ear"] = new("耳机", Low: 35) { Icon = DeviceIcon.Earbuds };
        settings.Devices["other"] = new();
        store.Save(settings);
        var saved = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("Automatic", saved);
        Assert.Contains("Earbuds", saved);
        Assert.Equal(DeviceIcon.Earbuds, store.Load().Value.For("ear").Icon);
        foreach (var invalid in new[] { "unsupported-icon", "Mouse,Keyboard", "1" })
        {
            File.WriteAllText(store.FilePath, saved.Replace("Earbuds", invalid, StringComparison.Ordinal));
            var result = store.Load();
            Assert.Equal(LoadStatus.Loaded, result.Status);
            Assert.Equal(DeviceIcon.Automatic, result.Value.For("ear").Icon);
            Assert.Equal("耳机", result.Value.For("ear").Alias);
            Assert.Equal(35, result.Value.For("ear").Low);
        }
        settings.Devices["ear"] = new() { Icon = (DeviceIcon)99 };
        Assert.Throws<InvalidDataException>(() => store.Save(settings));
    }

    [Fact]
    public void GamepadDiscoveryIsOptInAndMayBeDisabledWithoutAnUpgradeLock()
    {
        var store = new JsonSettings(path);
        Assert.False(store.Load().Value.GamepadsEnabled);
        store.Save(new Preferences { GamepadsEnabled = true });
        var enabled = store.Load().Value;
        Assert.True(enabled.GamepadsEnabled);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(5, doc.RootElement.GetProperty("schema").GetInt32());
        store.Save(enabled with { GamepadsEnabled = false });
        using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(2, saved.RootElement.GetProperty("schema").GetInt32());
    }

    [Fact]
    public void ANewDeviceCategoryProtectsOlderReadersOnlyWhenActuallyUsed()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":4,"historyEnabled":true,"historyPaused":true}""");
        var old = store.Load();
        Assert.Equal(LoadStatus.Loaded, old.Status);
        Assert.True(old.Value.HistoryPaused);
        old.Value.KnownConnections["test"] = new(Core.DeviceKind.Gamepad, Core.Vendor.Other, null);
        store.Save(old.Value);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(5, doc.RootElement.GetProperty("schema").GetInt32());
        var loaded = store.Load();
        Assert.Equal(Core.DeviceKind.Gamepad, loaded.Value.KnownConnections["test"].Kind);
        Assert.True(loaded.Value.HistoryPaused);
        loaded.Value.KnownConnections.Clear();
        store.Save(loaded.Value);
        using var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(4, saved.RootElement.GetProperty("schema").GetInt32());
    }

    [Fact]
    public void StandardBatterySamplesProtectSettingsAndSurviveHistoryReload()
    {
        var clock = new Clock();
        var now = clock.GetUtcNow();
        var store = new JsonSettings(path);
        var cell = clock.Cell(45) with { Source = Core.Origin.StandardHid, Charge = Core.ChargeState.Unknown };
        var settings = new Preferences { Last = { ["test"] = [new(cell, now)] } };
        store.Save(settings);
        using var current = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(5, current.RootElement.GetProperty("schema").GetInt32());
        Assert.Equal(cell, Assert.Single(store.Load().Value.Last["test"]).Value);
        var point = new HistoryPoint(now.ToUnixTimeSeconds(), 45, Phase.Unknown, Core.Origin.StandardHid, false);
        var archive = new JsonHistory(path);
        archive.Save(new(new() { [new string('A', 32)] = [point] }));
        Assert.Equal(point, Assert.Single(Assert.Single(archive.Load(now).Snapshot().Series).Value));
        settings.Last.Clear();
        store.Save(settings);
        using var compatible = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(2, compatible.RootElement.GetProperty("schema").GetInt32());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("""{"hidden":[123]}""")]
    public void MalformedExpansionDoesNotDiscardBindingsOrSettings(string damaged)
    {
        var store = new JsonSettings(path);
        string input = $$$"""{"schema":2,"expansion":{{{damaged}}},"devices":{"item":{"alias":"保留名称"}},"groups":{"a":"b"}}""";
        File.WriteAllText(store.FilePath, input);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(new PanelExpansion(), loaded.Value.Expansion);
        Assert.Equal("保留名称", loaded.Value.For("item").Alias);
        Assert.Equal("b", loaded.Value.Groups["a"]);
        Assert.Equal(input, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void ChargingCaseAndPauseUseDowngradeProtection()
    {
        var clock = new Clock();
        var store = new JsonSettings(path);
        var cell = clock.Cell(71) with { Position = Core.BatteryPosition.Case };
        var settings = new Preferences { Last = { ["test"] = [new(cell, clock.GetUtcNow())] } };
        store.Save(settings);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(store.FilePath));
        Assert.Equal(4, doc.RootElement.GetProperty("schema").GetInt32());
        Assert.Equal(Core.BatteryPosition.Case, store.Load().Value.Last["test"][0].Value.Position);
        store.Save(new() { HistoryEnabled = true, HistoryPaused = true });
        Assert.True(store.Load().Value.HistoryPaused);
    }

    [Fact]
    public async Task TaskbarColorsRoundTripByDeviceAndResetIndependently()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"A":{"alias":"键盘","showOnTaskbar":true}}}""");
        var old = store.Load();
        Assert.Equal(LoadStatus.Loaded, old.Status);
        Assert.Null(old.Value.For("A").TaskbarColor);
        await using var monitor = new DeviceMonitor(new Inventory(), [], old.Value, new Clock());
        monitor.SaveRequested += store.Save;
        monitor.Configure("A", old.Value.For("A") with { TaskbarColor = 0 });
        monitor.Configure("B", new(TaskbarColor: 0xFFFFFF));
        var first = store.Load().Value;
        Assert.Equal(new DeviceSettings(Alias: "键盘", ShowOnTaskbar: true, TaskbarColor: 0), first.For("A"));
        Assert.Equal(0xFFFFFF, first.For("B").TaskbarColor);
        monitor.Configure("B", first.For("B") with { ShowOnTaskbar = true, TaskbarColor = 0x00B9E7 });
        monitor.Configure("A", first.For("A") with { TaskbarColor = null });
        var second = new JsonSettings(path).Load().Value;
        Assert.Equal(old.Value.For("A"), second.For("A"));
        Assert.Equal(new DeviceSettings(ShowOnTaskbar: true, TaskbarColor: 0x00B9E7), second.For("B"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0x1000000)]
    public async Task InvalidTaskbarColorCannotOverwriteSavedSettings(int rgb)
    {
        var store = new JsonSettings(path);
        var saved = new Preferences();
        saved.Devices["A"] = new(TaskbarColor: 0x77BBDD);
        store.Save(saved);
        await using var monitor = new DeviceMonitor(new Inventory(), [], saved, new Clock());
        var invalid = saved.For("A") with { TaskbarColor = rgb };
        Assert.Throws<ArgumentException>(() => monitor.Configure("A", invalid));
        var rejected = saved.Copy();
        rejected.Devices["A"] = invalid;
        Assert.Throws<InvalidDataException>(() => store.Save(rejected));
        Assert.Equal(saved.For("A"), monitor.Settings.For("A"));
        Assert.Equal(saved.For("A"), store.Load().Value.For("A"));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("16777216")]
    [InlineData("4294967296")]
    [InlineData("3.5")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("\"blue\"")]
    [InlineData("""{"x":[1]}""")]
    public void InvalidOptionalTaskbarColorOnlyResetsThatColor(string token)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, $$"""
            {
              "schema":3,"historyDays":30,"devices":{
                "A":{"taskbarColor":{{token}},"alias":"键盘","showOnTaskbar":true},
                "B":{"taskbarColor":100,"muted":true}
              }
            }
            """);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(30, loaded.Value.HistoryDays);
        Assert.Equal(new DeviceSettings(Alias: "键盘", ShowOnTaskbar: true), loaded.Value.For("A"));
        Assert.Equal(new DeviceSettings(Muted: true, TaskbarColor: 100), loaded.Value.For("B"));
    }

    [Fact]
    public async Task PanelExpansionSurvivesRestartWithoutChangingOrderOrDeviceOptions()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":2,"sort":"Custom","devices":{"A":{"hidden":true}}}""");
        var saved = store.Load().Value;
        Assert.Equal(new(true, true, false), saved.Expansion);
        await using var monitor = new DeviceMonitor(new Inventory(), [], saved, new Clock());
        int saves = 0;
        monitor.SaveRequested += value => { saves++; store.Save(value); };
        monitor.SetPanelExpansion(new());
        monitor.SetPanelExpansion(new(false, false, true));
        monitor.SetPanelExpansion(new(false, false, true));
        Assert.Equal(1, saves);
        var updated = store.Load().Value;
        Assert.Equal(new(false, false, true), updated.Expansion);
        Assert.Equal(ListOrder.Custom, updated.Sort);
        Assert.True(updated.For("A").Hidden);
        Assert.Throws<InvalidDataException>(() => store.Save(updated with { Expansion = null! }));
    }

    [Fact]
    public async Task TransparentTaskbarChoiceDoesNotResetTheDeviceList()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"A":{"showOnTaskbar":true}}}""");
        var saved = store.Load().Value;
        Assert.True(saved.TransparentTaskbar);
        await using var monitor = new DeviceMonitor(new Inventory(), [], saved, new Clock());
        monitor.SaveRequested += store.Save;
        monitor.SetTaskbarTransparency(false);
        var updated = store.Load().Value;
        Assert.False(updated.TransparentTaskbar);
        Assert.True(updated.For("A").ShowOnTaskbar);
        monitor.SetTaskbarTransparency(true);
        Assert.True(store.Load().Value.TransparentTaskbar);
    }

    [Fact]
    public async Task UpdatePreferenceSurvivesRestartAndDoesNotChangeDeviceSettings()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"A":{"alias":"键盘"}}}""");
        var old = store.Load();
        Assert.True(old.Value.CheckUpdatesOnStartup);
        await using var monitor = new DeviceMonitor(new Inventory(), [], old.Value, new Clock());
        monitor.SaveRequested += store.Save;
        monitor.SetUpdateChecks(false);
        var saved = store.Load().Value;
        Assert.False(saved.CheckUpdatesOnStartup);
        Assert.Equal("键盘", saved.For("A").Alias);
    }

    [Theory]
    [InlineData("{\"schema\":2,\"checkUpdatesOnSettings\":false}", false)]
    [InlineData("{\"schema\":2,\"checkUpdatesOnSettings\":true}", true)]
    [InlineData("{\"schema\":2,\"checkUpdatesOnSettings\":false,\"checkUpdatesOnStartup\":true}", true)]
    public void StartupCheckPreservesThePreviousOptOutUnlessExplicitlyChanged(string json, bool enabled)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, json);
        var settings = store.Load();
        Assert.Equal(LoadStatus.Loaded, settings.Status);
        Assert.Equal(enabled, settings.Value.CheckUpdatesOnStartup);
        store.Save(settings.Value);
        Assert.Equal(enabled, store.Load().Value.CheckUpdatesOnStartup);
    }

    [Fact]
    public async Task DriverChoiceAndThemePersistAcrossChangesWithoutAnExtraScan()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"A":{"alias":"键盘"}}}""");
        var old = store.Load();
        Assert.Equal(ColorTheme.Jade, old.Value.Theme);
        Assert.Null(old.Value.For("A").DriverUrl);
        await using var monitor = new DeviceMonitor(new Inventory(), [], old.Value, new Clock());
        int saves = 0;
        monitor.SaveRequested += settings => { store.Save(settings); saves++; };
        const string address = "https://example.org/config?lang=zh-CN#/keyboard";
        monitor.Configure("A", old.Value.For("A") with { DriverUrl = address });
        monitor.SetTheme(ColorTheme.Chestnut);
        monitor.SetTheme(ColorTheme.Chestnut);
        Assert.Equal(2, saves);
        var restored = store.Load().Value;
        Assert.Equal(ColorTheme.Chestnut, restored.Theme);
        Assert.Equal(address, restored.For("A").DriverUrl);
        Assert.Equal("键盘", restored.For("A").Alias);
        Assert.Null(restored.For("B").DriverUrl);
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.SetTheme((ColorTheme)999));
        Assert.Throws<ArgumentException>(() => monitor.Configure("A", new(DriverUrl: "file:///C:/bad")));
        Assert.Equal(2, saves);
        monitor.Configure("A", restored.For("A") with { DriverUrl = null });
        Assert.Null(store.Load().Value.For("A").DriverUrl);
        Assert.Equal(address, restored.For("A").DriverUrl);
    }

    [Fact]
    public void CorruptOptionalPreferencesNeverLaunchOrDiscardUnrelatedSettings()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """
            {"schema":2,"theme":"unknown","devices":{
              "A":{"alias":"鼠标","driverUrl":"ms-settings:bluetooth"},
              "B":{"muted":true,"driverUrl":"http://localhost:8123/test"}}}
            """);
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(ColorTheme.Jade, loaded.Value.Theme);
        Assert.Null(loaded.Value.For("A").DriverUrl);
        Assert.Equal("鼠标", loaded.Value.For("A").Alias);
        Assert.True(loaded.Value.For("B").Muted);
        Assert.Equal("http://localhost:8123/test", loaded.Value.For("B").DriverUrl);
    }

    [Fact]
    public void WindowsPropertySuppressionSurvivesJsonRoundTripWithoutChangingTheSchema()
    {
        var clock = new Clock();
        var store = new JsonSettings(path);
        var settings = new Preferences();
        var cell = clock.Cell(52, source: Core.Origin.Gatt);
        settings.Last["channel"] = [new(cell, clock.GetUtcNow(), 87)];
        settings.OfflineLevels["test-earbuds"] = 0;
        store.Save(settings);
        var restored = store.Load();
        Assert.Equal(LoadStatus.Loaded, restored.Status);
        var sample = Assert.Single(restored.Value.Last["channel"]);
        Assert.Equal(87, sample.SupersededWindowsPercent);
        Assert.Equal(0, restored.Value.OfflineLevels["test-earbuds"]);
        Assert.Equal(cell, sample.Value);
        settings.Last["channel"] = [sample with { SupersededWindowsPercent = 101 }];
        Assert.Throws<InvalidDataException>(() => store.Save(settings));
        Assert.Equal(sample, Assert.Single(store.Load().Value.Last["channel"]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UndoReinstatesAnExplicitSplitEvenWhenItsOwnerIsAbsentAfterRestart(bool showPrimary)
    {
        var store = new JsonSettings(path);
        var clock = new Clock();
        var prefs = new Preferences();
        var radio = new Core.Endpoint(new("radio", Core.LinkKind.Receiver), "无线", Core.DeviceKind.Mouse,
            Core.LinkState.Online, ConfirmedIdentity: "physical");
        var cable = radio with { Key = new("wire", Core.LinkKind.Cable) };
        var a = new Telemetry().View(radio, false, clock.GetUtcNow());
        var b = new Telemetry().View(cable, false, clock.GetUtcNow());
        var original = Assert.Single(DeviceLayout.Cards([a, b], prefs));
        prefs.Devices[original.Id] = new(Alias: "原主通道", Paused: true);
        DeviceLayout.Split(prefs, original);
        var separate = DeviceLayout.Cards([a, b], prefs);
        var primary = Assert.Single(separate, c => c.Id == original.Id);
        var other = Assert.Single(separate, c => c.Id != original.Id);
        prefs.Devices.Remove(other.Id);
        DeviceLayout.Merge(prefs, primary, other);
        Assert.False(prefs.Devices.ContainsKey(other.Id));
        Assert.Contains(other.Id, prefs.PreviouslySeparate);
        store.Save(prefs.Copy());
        var roundTrip = store.Load().Value;
        var visible = Assert.Single(DeviceLayout.Cards([showPrimary ? primary.Active : other.Active], roundTrip));
        Assert.True(visible.CanSplit);
        DeviceLayout.Split(roundTrip, visible);
        Assert.Empty(roundTrip.PreviouslySeparate);
        Assert.Contains(other.Id, prefs.PreviouslySeparate);
        store.Save(roundTrip);
        var restored = DeviceLayout.Cards([b, a], store.Load().Value);
        Assert.Equal(2, restored.Count);
        Assert.True(restored.Single(c => c.Id == original.Id).Paused);
        Assert.Equal("原主通道", restored.Single(c => c.Id == original.Id).Title);
        Assert.False(restored.Single(c => c.Id == other.Id).Paused);
    }

    [Fact]
    public void V1MigrationAndCorruptPrimaryRecoverPriorSnapshot()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"version":1,"aliases":{"dev":"键盘"}}""");
        var old = store.Load();
        Assert.Equal(LoadStatus.Migrated, old.Status);
        Assert.Equal("键盘", old.Value.For("dev").Alias);
        var value = old.Value;
        value.Alerts["dev/main"] = AlertSeverity.Critical;
        var clock = new Clock();
        value.Last["dev"] = [new(clock.Cell(0), clock.GetUtcNow())];
        store.Save(value);
        store.Save(value with { Sort = ListOrder.Custom });
        File.WriteAllText(store.FilePath, "bad data");
        var recovery = store.Load();
        Assert.Equal(LoadStatus.Restored, recovery.Status);
        Assert.Equal("bad data", File.ReadAllText(Assert.Single(Directory.GetFiles(path, "*.broken-*"))));
        Assert.Equal(0, Assert.Single(recovery.Value.Last["dev"]).Value.Percent);
        Assert.Equal(AlertSeverity.Critical, recovery.Value.Alerts["dev/main"]);
        Assert.Equal(ListOrder.Battery, recovery.Value.Sort);
        store.Save(recovery.Value);
        Assert.Equal(LoadStatus.Loaded, store.Load().Status);
        Assert.Empty(Directory.GetFiles(path, "*.tmp"));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":1,"aliases":{"dev":"\uD800"}}""")]
    [InlineData("""{"version":1,"aliases":{"\uDC00":"设备"}}""")]
    [InlineData("""{"schema":2,"version":1}""")]
    [InlineData("""{"schema":2,"schema":2}""")]
    [InlineData("""{"schema":2,"devices":{"dev":{"paused":true,"paused":false}}}""")]
    [InlineData("""{"schema":2,"devices":null}""")]
    [InlineData("""{"schema":2,"last":{"dev":[null]}}""")]
    [InlineData("""{"schema":2,"offlineLevels":{"dev":101}}""")]
    [InlineData("""{"schema":2,"devices":{"dev":{"low":0}}}""")]
    [InlineData("""{"schema":2,"groups":{"dev":null}}""")]
    [InlineData("""{"schema":2,"previouslySeparate":null}""")]
    [InlineData("""{"schema":2,"previouslySeparate":[null]}""")]
    [InlineData("""{"schema":2,"previouslySeparate":["unmapped"]}""")]
    public void DamagedFilesAreKept(string broken)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, broken);
        Assert.Equal(LoadStatus.Reset, store.Load().Status);
        Assert.Equal(broken, File.ReadAllText(Assert.Single(Directory.GetFiles(path))));
    }

    [Fact]
    public async Task InterruptedResetCannotSilentlyEnableStartupChecksOnTheNextLaunch()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, "{");
        File.WriteAllText(store.BackupPath, "{");
        Assert.Equal(LoadStatus.Reset, store.Load().Status);
        // Simulate an interruption after quarantine but before the queued save.
        var next = new JsonSettings(path).Load();
        Assert.Equal(LoadStatus.Reset, next.Status);
        Assert.False(next.Value.CheckUpdatesOnStartup);
        await using (var writer = new SettingsWriter(store)) writer.Schedule(next.Value);
        var saved = new JsonSettings(path).Load();
        Assert.Equal(LoadStatus.Loaded, saved.Status);
        Assert.False(saved.Value.CheckUpdatesOnStartup);
        Assert.Equal(2, Directory.GetFiles(path, "*.broken-*").Length);
        // Explicitly enabling checks later still takes effect.
        store.Save(saved.Value with { CheckUpdatesOnStartup = true });
        Assert.True(store.Load().Value.CheckUpdatesOnStartup);
    }

    [Fact]
    public void AFileWithSimilarNameDoesNotMakeANewInstallationLookDamaged()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath + ".broken-not-a-guid", "other");
        var loaded = store.Load();
        Assert.Equal(LoadStatus.New, loaded.Status);
        Assert.True(loaded.Value.CheckUpdatesOnStartup);
    }

    [Fact]
    public void MigrationHandlesAliasAndVersionCaseConsistently()
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, """{"Version":1,"Aliases":{"dev":"键盘"}}""");
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Migrated, loaded.Status);
        Assert.Equal("键盘", loaded.Value.For("dev").Alias);
    }

    [Theory]
    [InlineData("""{"schema":123}""")]
    [InlineData("""{"Schema":123}""")]
    [InlineData("""{"VERSION":123}""")]
    [InlineData("""{"version":123,"schema":2}""")]
    [InlineData("""{"schema":123,"schema":2}""")]
    [InlineData("""{"schema":2,"Schema":123}""")]
    public void NewerSchemaIsNeverOverwritten(string future)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, future);
        File.WriteAllText(store.BackupPath, """{"schema":2}""");
        Assert.Equal(LoadStatus.ReadOnly, store.Load().Status);
        Assert.Throws<UnauthorizedAccessException>(() => store.Save(new()));
        Assert.Equal(future, File.ReadAllText(store.FilePath));
        Assert.Equal("""{"schema":2}""", File.ReadAllText(store.BackupPath));
        Assert.Empty(Directory.GetFiles(path, "*.broken-*"));
    }

    [Fact]
    public async Task LastScheduledSnapshotSurvivesShutdown()
    {
        var store = new JsonSettings(path);
        await using (var writer = new SettingsWriter(store))
        {
            for (int i = 0; i < 50; i++) writer.Schedule(new Preferences { Pinned = i.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        }
        Assert.Equal("49", store.Load().Value.Pinned);
    }

    [Fact]
    public void BoundedLogHasOnlyEventCodes()
    {
        var log = new LocalLog(path, 512);
        for (var i = 0; i < 100; i++) log.Write(LogEvent.Read, Core.Failure.Busy);
        Assert.Equal(2, Directory.GetFiles(path).Length);
        foreach (var file in Directory.GetFiles(path))
        {
            Assert.InRange(new FileInfo(file).Length, 1, 512);
            Assert.All(File.ReadLines(file), line => Assert.EndsWith(" Read Busy", line));
        }
    }
}
