using PeriDock.Application;
using PeriDock.Application.Storage;

namespace PeriDock.Tests;

public sealed class StorageTests : IDisposable
{
    private readonly string path = Directory.CreateTempSubdirectory("PeriDock-test-").FullName;
    public void Dispose() => Directory.Delete(path, recursive: true);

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
    public void DamagedFilesAreKept(string broken)
    {
        var store = new JsonSettings(path);
        File.WriteAllText(store.FilePath, broken);
        Assert.Equal(LoadStatus.Reset, store.Load().Status);
        Assert.Equal(broken, File.ReadAllText(Assert.Single(Directory.GetFiles(path))));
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
