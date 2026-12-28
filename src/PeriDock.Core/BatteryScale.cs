namespace PeriDock.Core;

// A gauge step is an ordinal. Keep the device's scale for display, without
// turning a coarse indicator into a measured percentage or an alert threshold.
public readonly record struct BatterySteps(int Value, int Maximum)
{
    public bool IsValid => Maximum is >= 1 and <= 99 && Value >= 0 && Value <= Maximum;
    public override string ToString() => $"{Value}/{Maximum}";
}

// Windows controllers and HID Battery Strength can expose either capacities or
// discrete steps. Only exact endpoints may produce 0% and 100%.
public readonly record struct BatteryScale(int? Percent, BatteryTier? Tier)
{
    public static BatteryScale? FromRange(int value, int minimum, int maximum) =>
        Decode(value, minimum, maximum, 4);

    // A generic HID descriptor with only a handful of positions cannot
    // establish whole-percent precision. Preserve its original step count.
    public static BatteryScale? FromHidStrength(int value, int minimum, int maximum) =>
        Decode(value, minimum, maximum, 99);

    private static BatteryScale? Decode(int value, int minimum, int maximum, int lastDiscrete)
    {
        if (minimum < 0 || maximum <= minimum || value < minimum || value > maximum) return null;
        int left = value - minimum, full = maximum - minimum;
        if (full <= lastDiscrete)
            return new(null, left == 0 ? BatteryTier.Empty : 3 * left <= full ? BatteryTier.Low :
                3 * left <= 2 * full ? BatteryTier.Medium : BatteryTier.High);
        int percent = left == 0 ? 0 : left == full ? 100 :
            Math.Clamp((int)((100L * left + full / 2) / full), 1, 99);
        return new(percent, null);
    }
}
