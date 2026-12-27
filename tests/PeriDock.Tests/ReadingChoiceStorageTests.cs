using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReadingChoiceStorageTests : IDisposable
{
    private static readonly string Bus = new('A', 32);
    private static readonly string Radio = new ChannelKey(Bus, LinkKind.Receiver, 1).Id;
    private static readonly string Cable = new ChannelKey(new string('B', 32), LinkKind.Cable).Id;
    private static readonly ReadingChoice Allow = new(new string('1', 64), true);
    private static readonly ReadingChoice Block = new(new string('F', 64), false);
    private readonly string folder = Directory.CreateTempSubdirectory("PeriDock-reading-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void DefaultsStayCompatibleAndUpgradingPreservesCustomShortcut()
    {
        var store = new JsonSettings(folder);
        Assert.True(store.Load().Value.AutomaticReading);
        var prior = new Preferences { GlanceKey = new(7, 'K'), GlanceSeconds = 8 };
        store.Save(prior);
        var old = File.ReadAllText(store.FilePath);
        Assert.Contains("\"schema\": 8", old);
        Assert.DoesNotContain("automaticReading", old);
        Assert.DoesNotContain("readingChoices", old);
        var loaded = store.Load().Value;
        Assert.True(loaded.AutomaticReading);
        Assert.Empty(loaded.ReadingChoices);
        Assert.Equal(prior.GlanceKey, loaded.GlanceKey);
        Assert.Equal(prior.GlanceSeconds, loaded.GlanceSeconds);
        store.Save(loaded with { AutomaticReading = false });
        Assert.Contains("\"schema\": 9", File.ReadAllText(store.FilePath));
        Assert.False(store.Load().Value.AutomaticReading);
    }

    [Fact]
    public async Task SnapshotOwnsItsChoicesAndWritesOnlyOpaqueChannelAndFingerprint()
    {
        var store = new JsonSettings(folder);
        var source = new Preferences();
        source.ReadingChoices[Radio] = Allow;
        source.ReadingChoices[Cable] = Block;
        source.ReadingChoices[new ChannelKey(Bus, LinkKind.Usb).Id] = Block;
        source.ReadingChoices[new ChannelKey(Bus, LinkKind.Receiver).Id] = Block;
        source.ReadingChoices[new ChannelKey(Bus, LinkKind.NearLink).Id] = Allow;
        await using (var writer = new SettingsWriter(store))
        {
            writer.Schedule(source);
            source.ReadingChoices.Clear();
        }
        var json = JsonNode.Parse(File.ReadAllText(store.FilePath))!;
        Assert.Equal(9, (int)json["schema"]!);
        Assert.Equal(2, json["readingChoices"]![Radio]!.AsObject().Count);
        var stored = store.Load().Value;
        Assert.True(stored.AutomaticReading);
        Assert.Equal(5, stored.ReadingChoices.Count);
        Assert.Equal(Allow, stored.ReadingChoices[Radio]);
        Assert.Equal(Block, stored.ReadingChoices[Cable]);
        stored.ReadingChoices.Clear();
        store.Save(stored);
        Assert.Contains("\"schema\": 2", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void ProtectionSurvivesRestartAndCannotAuthorizeReading()
    {
        var store = new JsonSettings(folder);
        var stopped = Block with { Protected = true };
        store.Save(new() { ReadingChoices = { [Radio] = stopped, [Cable] = Block } });
        var copy = new JsonSettings(folder).Load().Value.Copy();
        Assert.Equal(stopped, copy.ReadingChoices[Radio]);
        Assert.True(copy.ReadingChoices[Radio].Protected);
        Assert.False(copy.ReadingChoices[Cable].Protected);
        copy.ReadingChoices[Radio] = stopped with { Enabled = true };
        Assert.Throws<InvalidDataException>(() => store.Save(copy));
        Assert.Equal(stopped, store.Load().Value.ReadingChoices[Radio]);
    }

    [Fact]
    public void InvalidAndExcessiveChoicesNeverReplaceTheCurrentFile()
    {
        var store = new JsonSettings(folder);
        store.Save(new() { AutomaticReading = false });
        foreach (var key in new[]
        {
            new ChannelKey(@"\\?\HID#private", LinkKind.Usb), new ChannelKey("serial123", LinkKind.Receiver),
            new ChannelKey(Bus, LinkKind.Bluetooth), new ChannelKey(Bus, LinkKind.BluetoothLE),
            new ChannelKey(Bus, LinkKind.GamepadWireless), new ChannelKey(Bus, LinkKind.GamepadWired),
            new ChannelKey(Bus, LinkKind.Receiver, 2), new ChannelKey(Bus, LinkKind.Receiver, 0),
            new ChannelKey(Bus, LinkKind.Receiver, 1, Bus)
        })
            Assert.Throws<InvalidDataException>(() => store.Save(new() { ReadingChoices = { [key.Id] = Allow } }));
        foreach (var text in new[] { "", new string('A', 63), new string('B', 65), new string('a', 64), new string('G', 64) })
            Assert.Throws<InvalidDataException>(() => store.Save(new() { ReadingChoices = { [Cable] = new(text, true) } }));
        Assert.False(store.Load().Value.AutomaticReading);
        var full = new Preferences();
        for (int index = 0; index < 500; index++)
            full.ReadingChoices[new ChannelKey(FormattableString.Invariant($"{index:X32}"), LinkKind.Usb).Id] = Block;
        store.Save(full);
        full.ReadingChoices[Cable] = Allow;
        Assert.Throws<InvalidDataException>(() => store.Save(full));
        Assert.Equal(500, store.Load().Value.ReadingChoices.Count);
    }

    [Theory]
    [InlineData("missing-switch")]
    [InlineData("duplicate-switch")]
    [InlineData("duplicate-choice")]
    [InlineData("missing-map")]
    [InlineData("missing-enabled")]
    [InlineData("protected-enabled")]
    [InlineData("bad-hash")]
    [InlineData("unknown-key")]
    [InlineData("old-schema")]
    [InlineData("future")]
    public void IncompleteOrIncompatibleProfilesCannotStartReading(string fault)
    {
        var store = new JsonSettings(folder);
        store.Save(new() { ReadingChoices = { [Radio] = Allow } });
        var json = JsonNode.Parse(File.ReadAllText(store.FilePath))!.AsObject();
        switch (fault)
        {
            case "missing-switch": json.Remove("automaticReading"); break;
            case "duplicate-switch": json["AutomaticReading"] = false; break;
            case "duplicate-choice": json["readingChoices"]![Radio]!["Enabled"] = false; break;
            case "missing-map": json.Remove("readingChoices"); break;
            case "missing-enabled": json["readingChoices"]![Radio]!.AsObject().Remove("enabled"); break;
            case "protected-enabled": json["readingChoices"]![Radio]!["protected"] = true; break;
            case "bad-hash": json["readingChoices"]![Radio]!["fingerprint"] = "bad"; break;
            case "unknown-key": json["readingChoices"]![Radio]!["source"] = "other"; break;
            case "old-schema": json["schema"] = 8; break;
            case "future": json["schema"] = Preferences.CurrentSchema + 1; break;
        }
        File.WriteAllText(store.FilePath, json.ToJsonString());
        var result = store.Load();
        Assert.Equal(fault == "future" ? LoadStatus.ReadOnly : LoadStatus.Reset, result.Status);
        Assert.False(result.Value.AutomaticReading);
        Assert.Empty(result.Value.ReadingChoices);
        Assert.False(new JsonSettings(folder).Load().Value.AutomaticReading);
    }

    [Fact]
    public void OlderAutomaticBackupKeepsBlocksButCannotReinstateGrants()
    {
        var store = new JsonSettings(folder);
        store.Save(new() { ReadingChoices = { [Radio] = Allow, [Cable] = Block } });
        store.Save(new() { AutomaticReading = false });
        File.WriteAllText(store.FilePath, "{");
        var recovered = store.Load();
        Assert.Equal(LoadStatus.Restored, recovered.Status);
        Assert.False(recovered.Value.AutomaticReading);
        Assert.Equal(Block, Assert.Single(recovered.Value.ReadingChoices).Value);
        Assert.Equal(Block, recovered.Value.ReadingChoices[Cable]);
        store.Save(recovered.Value);
        Assert.False(store.Load().Value.AutomaticReading);
        Assert.False(store.Load().Value.ReadingChoices.ContainsKey(Radio));
    }

    [Fact]
    public async Task ManualBackupsAndLocalRestoreDoNotTransferReadingPermissionsInEitherDirection()
    {
        var source = new Preferences { ReadingChoices = { [Radio] = Allow, [Cable] = Block }, Theme = ColorTheme.Ocean };
        var current = new Preferences { AutomaticReading = false, ReadingChoices = { [Radio] = Block, [Cable] = Allow } };
        var now = new Clock().GetUtcNow();
        var export = SettingsBackup.Export(source, true, true);
        var point = LocalRestore.Capture(source, now);
        foreach (string text in new[] { export, Encoding.UTF8.GetString(point) })
        {
            Assert.DoesNotContain("readingChoices", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("automaticReading", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Allow.Fingerprint, text);
        }
        var payload = JsonNode.Parse(point)!;
        payload["Profile"]!["Schema"] = 8;
        var legacy = Encoding.UTF8.GetBytes(payload.ToJsonString());
        payload["Profile"]!["AutomaticReading"] = true;
        Assert.Throws<InvalidDataException>(() => LocalRestore.Preview(Encoding.UTF8.GetBytes(payload.ToJsonString()), current));
        var modified = JsonNode.Parse(export)!;
        modified["readingChoices"] = new JsonObject();
        Assert.Throws<InvalidDataException>(() => SettingsBackup.Parse(Encoding.UTF8.GetBytes(modified.ToJsonString())));

        var store = new JsonSettings(folder);
        await using var writer = new SettingsWriter(store);
        // The user disabled automatic reading and changed choices after preview.
        var previewed = current with { AutomaticReading = true, ReadingChoices = [] };
        foreach (var data in new byte[]?[] { null, point, legacy })
        {
            await using var m = new DeviceMonitor(new Inventory(), [], current, new Clock());
            if (data == null)
                Assert.True(m.Restore(SettingsBackup.Parse(Encoding.UTF8.GetBytes(export)).Preview(previewed, []), writer));
            else Assert.True(m.RestoreLocal(LocalRestore.Preview(data, previewed), writer, null));
            foreach (var result in new[] { m.Settings, store.Load().Value })
            {
                Assert.Equal(source.Theme, result.Theme);
                Assert.False(result.AutomaticReading);
                Assert.Equal(Block, result.ReadingChoices[Radio]);
                Assert.Equal(Allow, result.ReadingChoices[Cable]);
            }
        }
    }

    [Fact]
    public async Task AnOldReceiverChildCannotRemoveTheCurrentChildsChoice()
    {
        var slot = new ChannelKey(Bus, LinkKind.Receiver, 1);
        var previous = slot with { Child = new string('B', 32) };
        var paired = slot with { Child = new string('C', 32) };
        var source = new Preferences
        {
            ReadingChoices = { [slot.Id] = Allow }, Bindings = { [slot.Id] = paired.Child! },
            Devices = { [previous.Id] = new("previous"), [paired.Id] = new("current") }
        };
        var store = new JsonSettings(folder);
        await using var writer = new SettingsWriter(store);
        await using var m = new DeviceMonitor(new Inventory(), [], source, new Clock());
        await m.RefreshAsync();
        var tickets = m.OldConnections();
        Assert.Equal(2, tickets.Count);
        Assert.True(m.ForgetConnection(Assert.Single(tickets, t => t.Name == "previous"), writer));
        Assert.Equal(Allow, store.Load().Value.ReadingChoices[slot.Id]);
        Assert.True(m.ForgetConnection(Assert.Single(m.OldConnections()), writer));
        Assert.Empty(store.Load().Value.ReadingChoices);
        Assert.Empty(m.Settings.Bindings);
    }

    [Fact]
    public async Task ForgettingAnInactiveChoiceRemovesOnlyTheConfirmedChannel()
    {
        var source = new Preferences { AutomaticReading = false, ReadingChoices = { [Radio] = Allow, [Cable] = Block } };
        var store = new JsonSettings(folder);
        await using var writer = new SettingsWriter(store);
        await using var m = new DeviceMonitor(new Inventory(), [], source, new Clock());
        await m.RefreshAsync();
        var ticket = Assert.Single(m.OldConnections(), c => c.Link == LinkKind.Receiver);
        Assert.True(ticket.HasPreferences);
        Assert.True(m.ForgetConnection(ticket, writer));
        Assert.False(m.ForgetConnection(ticket, writer));
        var result = store.Load().Value;
        Assert.False(result.AutomaticReading);
        Assert.Equal(Cable, Assert.Single(result.ReadingChoices).Key);
        Assert.Equal(Block, m.Settings.ReadingChoices[Cable]);
    }
}
