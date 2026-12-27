using System.Runtime.InteropServices;
using PeriDock.Application;

namespace PeriDock.Windows.Shell;

public static partial class GlanceKeys
{
    private const int Id = 0x5044;
    private const uint NoRepeat = 0x4000;

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial int UnregisterHotKey(nint window, int id);

    internal static (uint Modifiers, uint Key) Combination(GlanceShortcut shortcut) =>
        shortcut.IsValid ? (shortcut.Modifiers, shortcut.Key) : default;

    public static bool Register(nint handle, GlanceShortcut shortcut)
    {
        var (modifiers, key) = Combination(shortcut);
        return handle != 0 && key != 0 && RegisterHotKey(handle, Id, modifiers | NoRepeat, key) != 0;
    }

    public static bool Matches(int message, nint id, nint data, GlanceShortcut shortcut)
    {
        const int wmHotKey = 0x312;
        if (message != wmHotKey || id != Id) return false;
        var (modifiers, key) = Combination(shortcut);
        return key != 0 && ((uint)data & ~NoRepeat) == (key << 16 | modifiers);
    }

    public static void Release(nint handle)
    {
        if (handle != 0) _ = UnregisterHotKey(handle, Id);
    }
}
