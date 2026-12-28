using System.Windows;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public sealed class GlanceRow(TaskbarDevice tile)
{
    internal TaskbarDevice Device => tile;
    public string Glyph => DeviceRow.GlyphFor(tile.DisplayIcon);
    public string Title => tile.Title;
    public string Value => DeviceRow.FormatValue(tile);
    public bool IsCritical => tile.CriticalWarning || tile.OtherWarning is { Critical: true };
    public bool IsLow => tile.Warning || tile.OtherWarning != null;
    public bool OtherWarning => tile.OtherWarning != null;
    public bool Full => tile.Full;
    public bool Charging => tile.Charging;
    public bool HasReading => HasBar || tile.Tier.HasValue || tile.Volts.HasValue || tile.ChargeOnly;
    public bool HasBar => tile.Percent.HasValue;
    public int Bar => tile.Percent ?? 0;
    public IReadOnlyList<BatteryTile> Parts { get; } = BatteryTile.Create(tile.Parts);
    public bool Multi => Parts.Count > 1 && tile.Position != BatteryPosition.Unspecified;
    public bool ShowDetail => !Multi;
    public bool ShowGauge => HasBar && !Multi;
    public SolidColorBrush? BadgeInk { get; private set; }
    public SolidColorBrush? BadgeFill { get; private set; }
    internal void SetColors(ResourceDictionary resources, bool highContrast)
    {
        var tone = IsCritical ? "CriticalSoft" : IsLow ? "WarningSoft" :
            Charging || Full ? "NeutralSoft" : "AccentSoft";
        (BadgeInk, BadgeFill) = TaskbarInk.Badge(tile.TaskbarColor,
            (SolidColorBrush)resources[TaskbarDetail.LevelColor(tile)], (SolidColorBrush)resources[tone],
            ((SolidColorBrush)resources["Surface"]).Color, highContrast);
    }

    public string Detail => DeviceRow.LinkName(tile.Link) + "  ·  " + TaskbarDetail.CompactStatus(tile);
    public string Description => $"{Title}，{Value}，{DeviceRow.LinkName(tile.Link)}，{TaskbarDetail.Status(tile)}" + (Multi ? "，" +
        string.Join("，", Parts.Select(p => $"{p.Name} {p.Value} {p.Charge}")) : "");
}

public sealed class GlanceBoard
{
    public IReadOnlyList<GlanceRow> Rows { get; }
    public string Summary { get; }
    public bool HasHiddenCritical { get; }
    public int Height => 72 + Rows.Count * 58;

    internal bool SameDisplay(GlanceBoard other)
    {
        if (Summary != other.Summary || Rows.Count != other.Rows.Count) return false;
        for (int i = 0; i < Rows.Count; i++)
            if (Rows[i].Device != other.Rows[i].Device) return false;
        return true;
    }

    internal GlanceBoard(IReadOnlyList<TaskbarDevice> devices, int limit)
    {
        int capacity = Math.Clamp(limit, 1, 6);
        // Keep the actual minimum first. At the limit, prefer low controller tiers
        // and other actionable warnings over additional healthy percentages.
        var visible = devices.Count <= capacity ? devices.AsEnumerable() :
            devices.Take(1).Concat(devices.Skip(1).OrderByDescending(x => x.CriticalWarning || x.Parts?.LowestWarning is { Critical: true })
                .ThenByDescending(x => x.Warning || x.Parts?.HasWarning == true).Take(capacity - 1));
        Rows = visible.Select(x => new GlanceRow(x)).ToArray();
        if (devices.Count == 0) Summary = "暂无可用读数";
        else
        {
            Summary = devices[0].Percent is int p ? $"最低 {p}%" : $"{devices.Count} 台外设";
            if (devices.Count > Rows.Count)
            {
                int hidden = devices.Count - Rows.Count;
                // The first row always shows the minimum. Use the limited
                // header space for alerts that did not fit in the rows.
                int urgent = devices.Count(x => x.CriticalWarning || x.OtherWarning is { Critical: true })
                    - Rows.Count(row => row.IsCritical);
                HasHiddenCritical = urgent > 0;
                Summary = urgent == 0 ? $"{Summary}  ·  另有 {hidden} 台" :
                    urgent == hidden ? $"另有 {urgent} 台电量紧急" : $"另有 {hidden} 台 · {urgent} 台紧急";
            }
        }
    }
}

public partial class GlanceView : System.Windows.Controls.UserControl
{
    private ThemePalette? palette;
    private bool contrast;
    private TaskbarDevice[]? previous;
    private int capacity;

    public GlanceView() => InitializeComponent();

    private bool SameTheme(ThemePalette theme) =>
        palette == theme && contrast == (theme.HighContrast || SystemParameters.HighContrast);

    internal void Display(IReadOnlyList<TaskbarDevice> devices, int limit, ThemePalette theme)
    {
        // Equality covers the charging state, part values, warning thresholds,
        // icon, name and order, but deliberately excludes polling timestamps.
        if (previous != null && capacity == limit && SameTheme(theme) && DataContext is GlanceBoard &&
            devices.SequenceEqual(previous)) return;
        Display(new GlanceBoard(devices, limit), theme);
        previous = devices.ToArray();
        capacity = limit;
    }

    internal void Display(GlanceBoard data, ThemePalette theme)
    {
        previous = null;
        if (SameTheme(theme) && DataContext is GlanceBoard current && current.SameDisplay(data)) return;
        if (ReferenceEquals(DataContext, data)) DataContext = null;
        if (!SameTheme(theme))
        {
            Resources = theme.CreateResources();
            palette = theme;
            contrast = theme.HighContrast || SystemParameters.HighContrast;
        }
        foreach (var row in data.Rows) row.SetColors(Resources, contrast);
        DataContext = data;
    }
}
