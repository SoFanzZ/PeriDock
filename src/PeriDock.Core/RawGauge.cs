namespace PeriDock.Core;

public enum GaugeKind { WindowsCapacity, HidStrength, RelativePercent }

// Session metadata for projected gauges. Windows capacity units are not
// consistent across controllers, so preserve both operands without guessing
// an energy unit. A coarse step count is still not a measured percentage.
public sealed record RawGauge(GaugeKind Kind, int Value, int Minimum, int Maximum)
{
    private BatteryScale? Scale(Origin origin) => (Kind, origin) switch
    {
        (GaugeKind.WindowsCapacity, Origin.Windows) when Minimum == 0 =>
            BatteryScale.FromRange(Value, Minimum, Maximum),
        (GaugeKind.HidStrength, Origin.StandardHid) when Maximum <= ushort.MaxValue =>
            BatteryScale.FromHidStrength(Value, Minimum, Maximum),
        (GaugeKind.RelativePercent, Origin.StandardHid) when Minimum == 0 && Maximum == 100 =>
            BatteryScale.FromHidStrength(Value, 0, 100),
        _ => null
    };

    internal bool Describes(Cell cell) => Scale(cell.Source) is { } level &&
        (Kind == GaugeKind.WindowsCapacity ? cell.SampledAt == null : cell.SampledAt != null) &&
        level.Percent == cell.Percent && level.Tier == cell.Tier &&
        cell.Steps == (level.Tier.HasValue ? new BatterySteps(Value - Minimum, Maximum - Minimum) : null);

    // Only comparable values prove change. A new denominator, lost metadata
    // or the first observation after restart cannot extend a cached percentage.
    public bool ChangedCapacity(RawGauge? previous) =>
        Kind == GaugeKind.WindowsCapacity && previous is { Kind: GaugeKind.WindowsCapacity } &&
        previous.Minimum == Minimum && previous.Maximum == Maximum && previous.Value != Value;
}
