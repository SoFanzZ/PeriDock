using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class DeviceRow
{
    // Separate from Value / Parts and the card's summary or sort order.
    private DateTimeOffset? dismissedBroadcast;
    public string NearbyValues { get; private set; } = "";
    public bool HasNearbyEstimate => NearbyValues.Length != 0;
    public string NearbyEstimate => HasNearbyEstimate ? "附近估读（未核实） " + NearbyValues : "";
    public string NearbyDisclaimer => card.Active.NearbyEarbuds?.AppleProduct == null
        ? "附近 Fast Pair 耳机的临时估读，归属未核实。不会写入历史或触发提醒。"
        : "附近同类耳机的临时估读，归属未核实。不会写入历史或触发提醒。";

    internal void UpdateNearbyEstimate(EarbudSignal? candidate)
    {
        string label = "";
        if (candidate != null && !HasReading && CanInspectEarbuds && !Paused && candidate.MayPreview(card.Device) &&
            card.Active is { Discovered: true, Error: Failure.Unavailable, Current.Count: 0 } &&
            candidate.Cells is [{ SampledAt: { } at }, ..] && at <= now && now - at <= TimeSpan.FromMinutes(2) &&
            dismissedBroadcast != at)
        {
            static string Format(Cell cell)
            {
                var part = cell.Position switch
                {
                    BatteryPosition.Left => "左", BatteryPosition.Right => "右",
                    BatteryPosition.Case => "盒", _ => ""
                };
                return $"{part}约{cell.Percent}%";
            }
            var model = EarbudModels.Name(candidate.AppleProduct) ?? "Fast Pair";
            label = $"{model} · " + string.Join("  ", candidate.Cells.Select(Format));
        }
        // A later refresh or another open card must not bring back a dismissed
        // packet. Only a fresh scan may replace it.
        else if (card.Active.NearbyEarbuds?.Cells is [{ SampledAt: { } rejected }, ..])
            dismissedBroadcast = rejected;
        if (label == NearbyValues) return;
        NearbyValues = label;
        PropertyChanged?.Invoke(this, new(nameof(NearbyValues)));
        PropertyChanged?.Invoke(this, new(nameof(NearbyEstimate)));
        PropertyChanged?.Invoke(this, new(nameof(HasNearbyEstimate)));
        PropertyChanged?.Invoke(this, new(nameof(NearbyDisclaimer)));
    }
}
