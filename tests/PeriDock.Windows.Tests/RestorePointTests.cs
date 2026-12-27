using System.IO;
using System.Security.Cryptography;
using System.Text;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class RestorePointTests
{
    [Fact]
    public void SharedAppDirectoryProtectsBothPointsAndDetectsTampering()
    {
        var temp = Directory.CreateTempSubdirectory("PeriDock-local-");
        try
        {
            var store = new RestorePointStore(temp.FullName);
            var bytes = LocalRestore.Capture(new() { Theme = ColorTheme.Rose,
                Devices = { ["primary"] = new("private-alias-for-restore") } }, DateTimeOffset.UtcNow);
            // Some isolated CI identities have no Windows user profile. Check
            // the native precondition separately and still verify fail-closed I/O.
            try { ProtectedData.Protect([0], null, DataProtectionScope.CurrentUser); }
            catch (CryptographicException) when (Environment.GetEnvironmentVariable("PERIDOCK_REQUIRE_DPAPI") != "1")
            {
                Assert.Throws<CryptographicException>(() => store.Write(bytes, previous: false));
                Assert.Empty(temp.GetFiles());
                return;
            }
            store.Write(bytes, previous: false);
            store.Write("earlier"u8.ToArray(), previous: true);
            var anotherVersion = new RestorePointStore(temp.FullName);
            var location = store.Location(false);
            byte[] content = File.ReadAllBytes(location);
            Assert.DoesNotContain("private-alias-for-restore", Encoding.UTF8.GetString(content));
            Assert.Equal(bytes, anotherVersion.Read(false));
            content[^2] ^= 0x25;
            File.WriteAllBytes(location, content);
            Assert.Throws<CryptographicException>(() => anotherVersion.Read(false));
            Assert.Equal("earlier"u8.ToArray(), anotherVersion.Read(true));
            store.Write(bytes, previous: false);
            Assert.Equal(ColorTheme.Rose, LocalRestore.Preview(anotherVersion.Read(false), new()).Theme);
            Assert.Equal(2, temp.GetFiles().Length);
            using (var file = File.OpenWrite(location)) file.SetLength(4 * 1024 * 1024 + 1);
            Assert.Throws<InvalidDataException>(() => anotherVersion.Read(false));
        }
        finally { temp.Delete(true); }
    }

    [Fact]
    public void PendingStartupSwitchOnlyNamesTheOtherLocalPortableCopy()
    {
        const string old = @"D:\Apps\1.0.0\PeriDock.exe";
        const string current = @"C:\new version\PeriDock.exe";
        var command = WindowsIntegration.StartupCommand(old);
        Assert.Equal(old, WindowsIntegration.OtherStartupPath(command, current));
        Assert.Null(WindowsIntegration.OtherStartupPath(command, old.ToUpperInvariant()));
        Assert.Null(WindowsIntegration.OtherStartupPath(command + " extra", current));
        Assert.Null(WindowsIntegration.OtherStartupPath(WindowsIntegration.StartupCommand(@"\\server\PeriDock.exe"), current));
        Assert.Null(WindowsIntegration.OtherStartupPath(WindowsIntegration.StartupCommand(@"C:\different.exe"), current));
        var model = new PanelViewModel();
        int changes = 0;
        model.Requested += (_, _) => changes++;
        model.ReadStartup(() => false, () => old);
        Assert.Contains(old, model.StartupNote);
        Assert.False(model.Startup);
        model.ReadStartup(() => true, () => old);
        Assert.DoesNotContain(old, model.StartupNote);
        Assert.Equal(0, changes);
    }
}
