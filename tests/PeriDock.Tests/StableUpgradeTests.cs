using System.Text.Json.Nodes;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic data written by JsonSettings and JsonHistory from v1.0.0 (152025d).
// The original writer emitted 2/3 for the same settings without a case reading,
// depending on retention. The compact history was byte-identical for all three.
public sealed class StableUpgradeTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("peridock-v1-").FullName;
    private const string Bluetooth = "old-bt.1.-.-";
    private const string Wired = "old-wire.3.-.-";
    public void Dispose() => Directory.Delete(directory, true);

    private static string Fixture(string name)
    {
        using var file = typeof(StableUpgradeTests).Assembly.GetManifestResourceStream(
            $"PeriDock.Tests.Fixtures.stable-{name}.synthetic.json");
        using var reader = new StreamReader(file!);
        return reader.ReadToEnd();
    }

    [Theory]
    [InlineData(2, 7)]
    [InlineData(3, 30)]
    [InlineData(4, 30)]
    public async Task FirstStableSettingsSurviveOfflineLaunchThenWiredReadAndRestart(int schema, int days)
    {
        var store = new JsonSettings(directory);
        var archive = new JsonHistory(directory);
        string original = Fixture("settings");
        if (schema != 4)
        {
            var json = JsonNode.Parse(original)!;
            json["last"]!.AsObject().Remove("old-ears.1.-.-");
            json["schema"] = schema;
            json["historyDays"] = days;
            original = json.ToJsonString();
        }
        File.WriteAllText(store.FilePath, original);
        File.WriteAllText(archive.FilePath, Fixture("history"));
        var loaded = store.Load();
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Check(loaded.Value);
        var at = DateTimeOffset.FromUnixTimeSeconds(1780308900);
        var before = archive.Load(at, days);
        Assert.Equal([20, 19], before.For(Bluetooth, Cell.Main, at.AddHours(-1)).Select(p => (int)p.Percent));
        Assert.Empty(before.For(Wired, Cell.Main, at.AddHours(-1)));

        var clock = new Clock();
        var bluetooth = new Endpoint(new("old-bt", LinkKind.BluetoothLE), "BT", DeviceKind.Keyboard, LinkState.Offline);
        var cable = new Endpoint(new("old-wire", LinkKind.Cable), "USB", DeviceKind.Keyboard, LinkState.Online);
        var inventory = new Inventory(bluetooth);
        var adapter = new TestBrand((d, _) =>
        {
            Assert.Equal(Wired, d.Id);
            return Task.FromResult(Observation.Report(clock.Cell(81, charge: ChargeState.Charging)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], loaded.Value, clock);
        await monitor.RefreshAsync(true);
        var offline = Assert.Single(monitor.Snapshot());
        Assert.Null(offline.Percent);
        Assert.Empty(TaskbarDevices.Select([offline], false));
        Assert.Equal(2, offline.BoundConnections.Count);
        Assert.Equal(19, Assert.Single(offline.Active.Last).Value.Percent);
        inventory.Items = [bluetooth, cable];
        await monitor.RefreshAsync(true);
        var connected = Assert.Single(monitor.Snapshot());
        Assert.Equal("桌面键盘", connected.Title);
        Assert.Equal(81, connected.Percent);
        Assert.True(Assert.Single(TaskbarDevices.Select([connected], false)).Charging);
        Assert.Equal(Wired, connected.Device.Id);
        store.Save(monitor.Settings);
        var reread = store.Load();
        Assert.Equal(LoadStatus.Loaded, reread.Status);
        Check(reread.Value);
        Assert.Equal(81, Assert.Single(reread.Value.Last[Wired]).Value.Percent);
        Assert.False(reread.Value.Alerts.ContainsKey(Bluetooth + "/main"));
        Assert.Equal(original, File.ReadAllText(store.BackupPath));

        void Check(Preferences p)
        {
            Assert.Equal(Bluetooth, p.Groups[Wired]);
            Assert.Equal(Bluetooth, p.Pinned);
            Assert.Equal(new("桌面键盘", Order: 13, Low: 23, Critical: 7, DriverUrl: "https://example.org/keyboard",
                ShowOnTaskbar: true, TaskbarColor: 0x7C58C2, ChargeTarget: 80, TaskbarRank: 0), p.For(Bluetooth));
            Assert.Equal("独立线缆", p.For(Wired).Alias);
            Assert.True(p.For("old-radio.2.1.-").Paused && p.For("old-radio.2.1.-").Hidden);
            Assert.Equal(ListOrder.Custom, p.Sort);
            Assert.Equal(ColorTheme.Chestnut, p.Theme);
            Assert.Equal(new(0, 3), p.PanelPositions[Bluetooth]);
            Assert.Equal(new(null, 750, TaskbarDensity.Compact, TaskbarStyle.Ring, false), p.Taskbar);
            Assert.True(p.HistoryEnabled && p.AutomaticReading);
            Assert.Equal(days, p.HistoryDays);
            Assert.False(p.CheckUpdatesOnStartup);
            Assert.Empty(p.ReadingChoices);
            if (schema == 4) Assert.Equal(BatteryPosition.Case, Assert.Single(p.Last["old-ears.1.-.-"]).Value.Position);
        }
    }
}
