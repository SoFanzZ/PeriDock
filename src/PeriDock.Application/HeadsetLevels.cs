using PeriDock.Core;

namespace PeriDock.Application;

public readonly record struct HeadsetLevel(BatteryPosition Position, int Percent, ChargeState Charge,
    bool Low, bool Critical);

// Value equality keeps repeated taskbar snapshots cheap. Only independently
// identified, live batteries take part, never an aggregate or a missing sample.
public sealed record HeadsetLevels(HeadsetLevel? Left, HeadsetLevel? Right, HeadsetLevel? Case)
{
    // The most depleted cell can be charging while another ear still needs attention.
    public bool HasWarning => LowestWarning != null;
    public HeadsetLevel? LowestWarning
    {
        get
        {
            HeadsetLevel? result = null;
            void Consider(HeadsetLevel? part)
            {
                if (part is { Low: true, Charge: not (ChargeState.Charging or ChargeState.Full) } candidate &&
                    (result == null || candidate.Percent < result.Value.Percent))
                    result = candidate;
            }
            Consider(Left);
            Consider(Right);
            Consider(Case);
            return result;
        }
    }

    public BatteryPosition PositionOf(Cell? cell) => cell?.Position switch
    {
        BatteryPosition.Left when Left != null => BatteryPosition.Left,
        BatteryPosition.Right when Right != null => BatteryPosition.Right,
        BatteryPosition.Case when Case != null => BatteryPosition.Case,
        _ => BatteryPosition.Unspecified
    };

    public static HeadsetLevels? From(DeviceCard card)
    {
        if (card.Device.Kind != DeviceKind.Headset || card.Paused || !card.Active.CanUseReadings) return null;
        HeadsetLevel? left = null, right = null, box = null;
        foreach (var reading in card.Active.Current)
        {
            if (reading.EvidenceAt is null || reading.Value is not
                { IsValid: true, Percent: int percent, Source: not Origin.Windows } cell) continue;
            var value = new HeadsetLevel(cell.Position, percent, cell.Charge,
                percent <= card.Options.Low, percent <= card.Options.Critical);
            switch (cell.Position)
            {
                case BatteryPosition.Left when left == null: left = value; break;
                case BatteryPosition.Right when right == null: right = value; break;
                case BatteryPosition.Case when box == null: box = value; break;
                case BatteryPosition.Left or BatteryPosition.Right or BatteryPosition.Case: return null;
            }
        }
        return left == null && right == null && box == null ? null : new(left, right, box);
    }
}
