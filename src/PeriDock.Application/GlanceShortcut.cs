namespace PeriDock.Application;

// Persist the combination itself so changing the UI presets cannot reassign a user's hotkey.
public readonly record struct GlanceShortcut(uint Modifiers, uint Key)
{
    // Windows RegisterHotKey modifier and virtual-key values, not WPF Key values.
    public const uint Alt = 1, Ctrl = 2, Shift = 4;
    private const uint NumPad0 = 0x60, F1 = 0x70;
    public static GlanceShortcut Disabled => default;
    public static GlanceShortcut CtrlAltB => new(Ctrl | Alt, 'B');
    public static GlanceShortcut CtrlAltP => new(Ctrl | Alt, 'P');
    public static GlanceShortcut CtrlShiftF8 => new(Ctrl | Shift, F1 + 7);
    public static GlanceShortcut CtrlShiftF9 => new(Ctrl | Shift, F1 + 8);
    public static GlanceShortcut CtrlAltF10 => new(Ctrl | Alt, F1 + 9);

    public bool IsValid => this == Disabled ||
        (Modifiers & (Ctrl | Alt)) != 0 && (Modifiers & ~(Ctrl | Alt | Shift)) == 0 &&
        !(Modifiers == Alt && Key == F1 + 3) &&
        Key is >= 'A' and <= 'Z' or >= '0' and <= '9' or >= NumPad0 and <= 0x69 or >= F1 and <= 0x7A;

    public string Label
    {
        get
        {
            if (this == Disabled || !IsValid) return "关闭";
            var name = Key switch
            {
                >= F1 => FormattableString.Invariant($"F{Key - F1 + 1}"),
                >= NumPad0 => FormattableString.Invariant($"Num {Key - NumPad0}"),
                _ => ((char)Key).ToString()
            };
            return ((Modifiers & Ctrl) != 0 ? "Ctrl + " : "") +
                ((Modifiers & Alt) != 0 ? "Alt + " : "") +
                ((Modifiers & Shift) != 0 ? "Shift + " : "") + name;
        }
    }
}

public static class GlanceDuration
{
    public const int Min = 1, Max = 60, Default = 4;
    public static bool IsValid(int seconds) => seconds is >= Min and <= Max;
}

public sealed partial class DeviceMonitor
{
    public void SetGlanceKey(GlanceShortcut shortcut)
    {
        if (!shortcut.IsValid) throw new ArgumentOutOfRangeException(nameof(shortcut));
        lock (sync)
        {
            if (disposed || preferences.GlanceKey == shortcut) return;
            preferences = preferences with { GlanceKey = shortcut };
            Save();
        }
    }

    public void SetGlanceSeconds(int seconds)
    {
        if (!GlanceDuration.IsValid(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        lock (sync)
        {
            if (disposed || preferences.GlanceSeconds == seconds) return;
            preferences = preferences with { GlanceSeconds = seconds };
            Save();
        }
    }
}
