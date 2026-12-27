using System.IO;
using System.Security.Cryptography;
using System.Text;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Theory]
    [InlineData("locked")]
    [InlineData("staged")]
    [InlineData("success")]
    [InlineData("duplicate")]
    public async Task EncryptedRollbackTracksOnlyTheCommittedSettingsAfterRestart(string outcome)
    {
        var dir = Directory.CreateTempSubdirectory("PeriDock-staged-");
        try
        {
            var points = new RestorePointStore(dir.FullName);
            var store = new JsonSettings(dir.FullName);
            var now = DateTimeOffset.UtcNow;
            Preferences Profile(string alias) => new() { Devices = { ["test"] = new(alias) }, AutomaticReading = false };
            byte[] Point(string alias) => LocalRestore.Capture(Profile(alias), now);
            try { ProtectedData.Protect([0], null, DataProtectionScope.CurrentUser); }
            catch (CryptographicException) when (Environment.GetEnvironmentVariable("PERIDOCK_REQUIRE_DPAPI") != "1")
            {
                Assert.Throws<CryptographicException>(() => points.Write(Point("A"), true, true));
                Assert.Empty(dir.GetFiles());
                return;
            }
            store.Save(Profile("A"));
            void Save(byte[] b, bool alternate) => points.Write(b, previous: true, alternate);
            points.Write(Point("legacy"), true);
            await using (var writer = new SettingsWriter(store))
            await using (var monitor = new DeviceMonitor(new NoDevices(), [], store.Load().Value, TimeProvider.System))
            {
                Assert.True(monitor.RestoreLocal(LocalRestore.Preview(Point("B"), monitor.Settings), writer, Save));
                Assert.True(monitor.Settings.AlternateRollback);
                Assert.True(store.Load().Value.AlternateRollback);
                var preview = LocalRestore.Preview(Point(outcome == "duplicate" ? "B" : "C"), monitor.Settings);
                if (outcome == "locked")
                {
                    using var held = File.Open(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    Assert.Throws<IOException>(() => monitor.RestoreLocal(preview, writer, Save));
                }
                else if (outcome == "staged")
                    Assert.Throws<IOException>(() => monitor.RestoreLocal(preview, writer, (b, slot) =>
                    {
                        Save(b, slot);
                        throw new IOException("Interrupted before publishing settings.");
                    }));
                else Assert.True(monitor.RestoreLocal(preview, writer, Save));
            }
            var restarted = new JsonSettings(dir.FullName);
            var loaded = restarted.Load();
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            Assert.Equal(outcome == "success" ? "C" : "B", loaded.Value.For("test").Alias);
            Assert.False(loaded.Value.AutomaticReading);
            Assert.Equal(outcome != "success", loaded.Value.AlternateRollback);
            var bytes = new RestorePointStore(dir.FullName).Read(true, loaded.Value.AlternateRollback!.Value);
            Assert.DoesNotContain("AlternateRollback", Encoding.UTF8.GetString(bytes));
            await using var sink = new SettingsWriter(restarted);
            await using var next = new DeviceMonitor(new NoDevices(), [], loaded.Value, TimeProvider.System);
            Assert.True(next.RestoreLocal(LocalRestore.Preview(bytes, next.Settings), sink, null));
            Assert.Equal(outcome == "success" ? "B" : "A", restarted.Load().Value.For("test").Alias);
            Assert.Equal(loaded.Value.AlternateRollback, restarted.Load().Value.AlternateRollback);
        }
        finally { dir.Delete(true); }
    }
}
