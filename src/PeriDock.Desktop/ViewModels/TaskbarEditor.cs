using System.ComponentModel;
using System.Windows.Input;
using PeriDock.Application;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.ViewModels;

public sealed record ScreenChoice(string? Name, string Caption)
{
    public override string ToString() => Caption;
}

// Position edits are temporary until saved. Appearance changes apply immediately
// and survive cancel, navigation and window hiding.
public sealed class TaskbarEditor : INotifyPropertyChanged
{
    private TaskbarPreferences saved = new();
    private TaskbarPreferences draft = new();
    private static readonly PropertyChangedEventArgs All = new(string.Empty);
    public event PropertyChangedEventHandler? PropertyChanged;
    internal event Action<TaskbarPreferences, bool>? Preview;
    internal event Action<TaskbarPreferences>? Committed;
    public IReadOnlyList<ScreenChoice> Displays { get; private set; } = [new(null, "跟随主屏")];
    public bool Editing { get; private set; }
    public bool Locked => !Editing;
    public ICommand Begin { get; }
    public ICommand Cancel { get; }
    public ICommand Save { get; }
    public ICommand Align { get; }
    public ICommand Reset { get; }
    public bool BarStyle
    {
        get => saved.Style == TaskbarStyle.Bar;
        set { if (value) SetAppearance(TaskbarStyle.Bar, ShowPercentage); }
    }
    public bool RingStyle
    {
        get => saved.Style == TaskbarStyle.Ring;
        set { if (value) SetAppearance(TaskbarStyle.Ring, ShowPercentage); }
    }
    public bool ShowPercentage
    {
        get => saved.ShowPercentage;
        set => SetAppearance(saved.Style, value);
    }
    public int DisplayIndex
    {
        get
        {
            if (draft.MirrorDisplays) return Displays.Count - 1;
            for (int i = 0; i < Displays.Count; i++)
                if (string.Equals(Displays[i].Name, draft.Display, StringComparison.OrdinalIgnoreCase)) return i;
            return 0;
        }
        set
        {
            if (value < 0 || value >= Displays.Count) return;
            bool mirror = Displays[value] == AllScreens;
            Change(draft with { Display = mirror ? null : Displays[value].Name, MirrorDisplays = mirror });
        }
    }
    private static readonly ScreenChoice AllScreens = new(null, "所有屏幕 · 同步显示");
    internal TaskbarPreferences Draft => draft;
    public bool KeepPosition
    {
        get => !saved.HideDisconnectedImmediately;
        set => SetOptions(saved with { HideDisconnectedImmediately = !value });
    }
    public bool AutoShrink
    {
        get => !saved.KeepNumbers;
        set => SetOptions(saved with { KeepNumbers = !value });
    }
    public int Density
    {
        get => (int)draft.Density;
        set => Change(draft with { Density = (TaskbarDensity)value });
    }
    public int Position
    {
        get => draft.Position;
        set => Change(draft with { Position = value });
    }
    public string PositionLabel => Position switch
    {
        0 => "靠左", 500 => "居中", 1000 => "靠右", _ => $"{Position / 10d:0.#}%"
    };

    public TaskbarEditor()
    {
        Begin = new ActionCommand(_ =>
        {
            if (Editing) return;
            draft = saved;
            Editing = true;
            RefreshDisplays();
        });
        Cancel = new ActionCommand(_ => Finish(false));
        Save = new ActionCommand(_ => Finish(true));
        Align = new ActionCommand(o => Position = o switch { "left" => 0, "center" => 500, "right" => 1000, _ => Position });
        Reset = new ActionCommand(_ => Change(saved with
            { Display = null, MirrorDisplays = false, Position = 1000, Density = TaskbarDensity.Auto }));
    }

    internal void RefreshDisplays()
    {
        if (!Editing) return;
        Displays = [.. ScreenChoices(Forms.Screen.AllScreens.Select(s =>
            (s.DeviceName, s.Primary, s.Bounds.Width, s.Bounds.Height)), draft.Display), AllScreens];
        Publish();
    }

    internal static List<ScreenChoice> ScreenChoices(IEnumerable<(string Name, bool Primary, int Width, int Height)> available,
        string? selected)
    {
        var screens = new List<ScreenChoice> { new(null, "跟随主屏") };
        foreach (var (name, primary, width, height) in available)
        {
            if (!new TaskbarPreferences(name).IsValid) continue;
            var role = primary ? "（主屏）" : "";
            screens.Add(new(name, $"固定屏幕 {name[11..]}{role} · {width} × {height}"));
        }
        if (selected != null && screens.All(s => !string.Equals(s.Name, selected, StringComparison.OrdinalIgnoreCase)))
            screens.Add(new(selected, "已选屏幕暂不可用"));
        return screens;
    }

    internal void Load(TaskbarPreferences settings)
    {
        Editing = false;
        draft = saved = settings;
        Publish();
    }

    public void Finish(bool save)
    {
        if (!Editing) return;
        Editing = false;
        if (save) saved = draft;
        else draft = saved;
        Publish();
        if (save) Committed?.Invoke(saved);
    }

    private void SetAppearance(TaskbarStyle style, bool showPercentage) =>
        SetOptions(saved with { Style = style, ShowPercentage = showPercentage });

    private void SetOptions(TaskbarPreferences options)
    {
        if (saved == options) return;
        saved = options;
        // A pending drag must still be previewed, but never written to disk here.
        draft = draft with { Style = saved.Style, ShowPercentage = saved.ShowPercentage,
            KeepNumbers = saved.KeepNumbers, HideDisconnectedImmediately = saved.HideDisconnectedImmediately };
        Publish();
        Committed?.Invoke(saved);
    }

    private void Change(TaskbarPreferences value)
    {
        if (!Editing || !value.IsValid || value == draft) return;
        draft = value;
        Publish();
    }

    private void Publish()
    {
        PropertyChanged?.Invoke(this, All);
        Preview?.Invoke(draft, Editing);
    }
}
