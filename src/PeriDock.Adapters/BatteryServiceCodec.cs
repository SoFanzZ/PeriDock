using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters;

public static class BatteryServiceCodec
{
    // BAS 1.1 §3.1.2.1. A presentation label is not a stable component identity.
    public static ushort? Description(bool sig, byte format, int exponent, ushort unit, ushort description) =>
        sig && format == 0x04 && exponent == 0 && unit == 0x27ad && description is > 0 and <= 0x0110
            ? description : null;

    private static BatteryPosition Position(ushort description) => description switch
    {
        0x0106 => BatteryPosition.Main,
        0x010d => BatteryPosition.Left,
        0x010e => BatteryPosition.Right,
        _ => BatteryPosition.Unspecified
    };

    public static IReadOnlyDictionary<string, BatteryPosition> Positions(
        IEnumerable<(string Part, ushort? Description)> parts)
    {
        Dictionary<string, BatteryPosition> result = [];
        HashSet<ushort> seen = [];
        foreach (var (part, description) in parts)
        {
            if (description is not ushort id || !seen.Add(id) || !result.TryAdd(part, Position(id)) ||
                result.Count > Observation.MaxParts) return new Dictionary<string, BatteryPosition>();
        }
        return result;
    }

    // The SIG has left/right but no universal "charging case" identifier.
    // Accept only unambiguous, whole, explicit component descriptions; never infer
    // the case from "main", "external", a service ordinal or an advertised name.
    public static IReadOnlyDictionary<string, BatteryPosition> HeadsetPositions(
        IEnumerable<(string Part, ushort? Description, string? Label)> parts)
    {
        var result = new Dictionary<string, BatteryPosition>(StringComparer.Ordinal);
        HashSet<ushort> identifiers = [];
        HashSet<BatteryPosition> positions = [];
        foreach (var (part, description, label) in parts)
        {
            var assigned = BatteryPosition.Unspecified;
            if (description is ushort number)
            {
                if (!identifiers.Add(number)) return new Dictionary<string, BatteryPosition>();
                assigned = Position(number);
            }
            var named = label is { Length: > 0 and <= 64 } ? label.Trim().ToUpperInvariant() switch
            {
                "LEFT" or "LEFT EARBUD" or "LEFT EAR" or "LEFT BUD" or "LEFT EARBUD BATTERY" or
                    "LEFT BATTERY" or "左耳" or "左耳机" or "左耳电量" => BatteryPosition.Left,
                "RIGHT" or "RIGHT EARBUD" or "RIGHT EAR" or "RIGHT BUD" or "RIGHT EARBUD BATTERY" or
                    "RIGHT BATTERY" or "右耳" or "右耳机" or "右耳电量" => BatteryPosition.Right,
                "CASE" or "CHARGING CASE" or "CHARGING CASE BATTERY" or "CASE BATTERY" or
                    "充电盒" or "充电仓" or "耳机盒" or "充电盒电量" => BatteryPosition.Case,
                _ => BatteryPosition.Unspecified
            } : BatteryPosition.Unspecified;
            if (assigned != BatteryPosition.Unspecified && named != BatteryPosition.Unspecified && assigned != named)
                return new Dictionary<string, BatteryPosition>();
            var role = assigned != BatteryPosition.Unspecified ? assigned : named;
            if ((role != BatteryPosition.Unspecified && !positions.Add(role)) ||
                !result.TryAdd(part, role) || result.Count > Observation.MaxParts)
                return new Dictionary<string, BatteryPosition>();
        }
        return result;
    }

    // GATT Specification Supplement §3.31.2. External power and actual charging are separate fields.
    public static Cell? WithStatus(Cell cell, ReadOnlySpan<byte> status, ushort? description = null)
    {
        if (status.Length < 3 || (status[0] & 0xf8) != 0) return null;
        int flags = status[0];
        int offset = 3 + ((flags & 1) != 0 ? 2 : 0);
        bool hasLevel = (flags & 2) != 0;
        int expected = offset + (hasLevel ? 1 : 0) + ((flags & 4) != 0 ? 1 : 0);
        if (status.Length != expected || (hasLevel && status[offset] != cell.Percent)) return null;
        if ((flags & 1) != 0)
        {
            ushort identifier = BinaryPrimitives.ReadUInt16LittleEndian(status[3..]);
            if (description.HasValue && description != identifier) return null;
            if (cell.Position != BatteryPosition.Unspecified && description == null &&
                Position(identifier) != cell.Position) return null;
        }
        int power = BinaryPrimitives.ReadUInt16LittleEndian(status[1..]);
        int wired = (power >> 1) & 3, wireless = (power >> 3) & 3;
        if ((flags & 4) != 0 && ((status[^1] & 0xf8) != 0 || (status[^1] & 3) == 3)) return null;
        if ((power & 0x8001) != 1 || wired == 3 || wireless == 3 || ((power >> 9) & 7) > 4) return null;
        var source = wired == 1 || wireless == 1 ? PowerSource.External :
            wired == 0 && wireless == 0 ? PowerSource.Battery : PowerSource.Unknown;
        var charging = ((power >> 5) & 3) switch
        {
            1 => ChargeState.Charging, 2 => ChargeState.Discharging,
            3 => ChargeState.NotCharging, _ => ChargeState.Unknown
        };
        return cell with { Charge = charging, Power = source };
    }

    // BAS 1.1 §3.2: a status indication can omit Battery Level entirely. Never
    // give an older percentage a new timestamp just because power changed.
    public static Cell? ParseStatus(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt,
        BatteryPosition position = BatteryPosition.Unspecified, ushort? description = null)
    {
        if (payload.Length is < 4 or > 7 || (payload[0] & 2) == 0) return null;
        int offset = (payload[0] & 1) == 0 ? 3 : 5;
        if (payload.Length <= offset || Parse(payload.Slice(offset, 1), part, readAt) is not { } level) return null;
        return WithStatus(level with { Position = position }, payload, description);
    }

    public static Cell? Parse(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt)
    {
        if (payload.Length != 1 || payload[0] > 100 || string.IsNullOrWhiteSpace(part)) return null;
        return new Cell(part, payload[0], null, Origin.Gatt, readAt, readAt);
    }
}
