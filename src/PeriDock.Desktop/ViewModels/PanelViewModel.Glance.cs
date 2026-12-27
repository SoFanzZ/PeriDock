using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

public sealed record GlanceChoice(GlanceShortcut Key, bool Custom = false)
{
    public string Label => Key.Label;
    public string PickerLabel => Custom ? "自定义" : Label;
}

public sealed partial class PanelViewModel
{
    private static readonly GlanceChoice[] Presets =
    [
        new(GlanceShortcut.Disabled), new(GlanceShortcut.CtrlAltB), new(GlanceShortcut.CtrlAltP),
        new(GlanceShortcut.CtrlShiftF8), new(GlanceShortcut.CtrlShiftF9), new(GlanceShortcut.CtrlAltF10)
    ];

    public IReadOnlyList<GlanceChoice> GlanceKeys { get; private set; } = Presets;
    internal event Action<GlanceShortcut>? GlanceRequested;
    internal event Action<int>? GlanceSecondsChanged;
    private GlanceShortcut shortcut;
    private bool registered = true;
    private GlanceShortcut? rejected;
    private bool reporting;

    public GlanceShortcut SelectedGlanceKey
    {
        get => shortcut;
        set
        {
            if (!reporting && value.IsValid && (shortcut != value || !registered)) GlanceRequested?.Invoke(value);
        }
    }

    public bool GlanceConflict => !registered || rejected.HasValue;
    public string GlanceEditLabel => GlanceConflict ? "重新录入" : GlanceKeys == Presets ? "自定义" : "修改";
    public string GlanceHint => rejected is { } failed
        ? $"{failed.Label} 未生效。" + (registered && shortcut != GlanceShortcut.Disabled
            ? $"仍可使用 {shortcut.Label}。" : "请换一个组合。")
        : !registered
        ? shortcut == GlanceShortcut.Disabled ? "快捷键已占用或不可用，请换一个。" : $"{shortcut.Label} 未生效，请重新录入。"
        : shortcut == GlanceShortcut.Disabled ? "快捷键已关闭，仍可预览当前电量。"
        : $"按 {shortcut.Label} 查看电量。";

    internal void ReportShortcut(GlanceShortcut choice, bool active, GlanceShortcut? failed = null)
    {
        shortcut = choice;
        registered = active;
        rejected = failed;
        // Replacing ItemsSource can transiently clear the ComboBox selection.
        // Do not interpret a binding refresh as a user's request to unregister.
        reporting = true;
        try
        {
            var custom = !Presets.Any(p => p.Key == choice);
            if (custom || GlanceKeys != Presets)
            {
                GlanceKeys = custom ? [.. Presets, new(choice, Custom: true)] : Presets;
                Raise(nameof(GlanceKeys));
            }
            Raise(nameof(SelectedGlanceKey));
            Raise(nameof(GlanceHint));
            Raise(nameof(GlanceConflict));
            Raise(nameof(GlanceEditLabel));
        }
        finally { reporting = false; }
    }

    public int GlanceSeconds { get; private set; } = GlanceDuration.Default;
    public bool CanShortenGlance => GlanceSeconds > GlanceDuration.Min;
    public bool CanLengthenGlance => GlanceSeconds < GlanceDuration.Max;

    internal void SetGlanceSeconds(int seconds)
    {
        if (!GlanceDuration.IsValid(seconds) || seconds == GlanceSeconds) return;
        GlanceSeconds = seconds;
        Raise(nameof(GlanceSeconds));
        Raise(nameof(CanShortenGlance));
        Raise(nameof(CanLengthenGlance));
        GlanceSecondsChanged?.Invoke(seconds);
    }
}
