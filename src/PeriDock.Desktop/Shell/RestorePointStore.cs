using System.IO;
using System.Security.Cryptography;

namespace PeriDock.Desktop.Shell;

// The upgrade file and both rollback slots are fixed under the local data folder.
// CurrentUser alone can roam with a domain profile. The outer scope binds
// the encrypted payload to this computer as well. No clear-text temp files.
internal sealed class RestorePointStore(string directory)
{
    private static readonly byte[] Purpose = "PeriDock/local-settings/v1"u8.ToArray();
    private const int Limit = 4 * 1024 * 1024;

    internal string Location(bool previous, bool alternate = false) =>
        Path.Combine(directory, !previous ? "upgrade.pdsnap" :
            alternate ? "before-restore-alt.pdsnap" : "before-restore.pdsnap");

    private string CheckedPath(bool previous, bool alternate)
    {
        var path = Location(previous, alternate);
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0 ||
            File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException();
        return path;
    }

    internal void Write(byte[] profile, bool previous, bool alternate = false)
    {
        if (profile.Length is 0 or > Limit) throw new InvalidDataException();
        var user = ProtectedData.Protect(profile, Purpose, DataProtectionScope.CurrentUser);
        var bytes = ProtectedData.Protect(user, Purpose, DataProtectionScope.LocalMachine);
        if (bytes.Length > Limit) throw new InvalidDataException();
        Directory.CreateDirectory(directory);
        var path = CheckedPath(previous, alternate);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        }
    }

    internal byte[] Read(bool previous, bool alternate = false)
    {
        using var file = File.OpenRead(CheckedPath(previous, alternate));
        if (file.Length is 0 or > Limit) throw new InvalidDataException();
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        var user = ProtectedData.Unprotect(bytes, Purpose, DataProtectionScope.LocalMachine);
        return ProtectedData.Unprotect(user, Purpose, DataProtectionScope.CurrentUser);
    }
}
