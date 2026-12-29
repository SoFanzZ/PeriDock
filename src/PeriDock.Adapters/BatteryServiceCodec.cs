using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters;

// A Battery Level Status value can report presence without a percentage.
// In particular, absence is a state change and cannot be converted to 0%.
public readonly record struct BatteryLevelStatus(bool Present, int? Percent, ChargeState Charge, PowerSource Power)
{
    public Cell? Apply(Cell? cell) =>
        Present && cell != null && (Percent == null || Percent == cell.Percent)
            ? cell with { Charge = Charge, Power = Power } : null;

    public Cell? Measurement(string part, DateTimeOffset readAt, BatteryPosition position) =>
        Present && Percent is >= 0 and <= 100 && !string.IsNullOrWhiteSpace(part)
            ? new Cell(part, Percent, null, Origin.Gatt, readAt, readAt, Charge, Power) { Position = position }
            : null;
}

public static class BatteryServiceCodec
{
    // Bluetooth Assigned Numbers §2.4.2.1. Zero is unknown, not an identity.
    private const ushort LastAssignedDescription = 0x0110;

    // BAS 1.1 §3.1.2.1. A presentation label is not a stable component identity.
    public static ushort? Description(bool sig, byte format, int exponent, ushort unit, ushort description) =>
        sig && format == 0x04 && exponent == 0 && unit == 0x27ad && description is > 0 and <= LastAssignedDescription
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
            if (description is not ushort id || id is 0 or > LastAssignedDescription ||
                !seen.Add(id) || !result.TryAdd(part, Position(id)) ||
                result.Count > Observation.MaxParts) return new Dictionary<string, BatteryPosition>();
        }
        return result;
    }

    // The SIG has left/right but no universal "charging case" identifier.
    // Accept only unambiguous, whole, explicit component descriptions; never infer
    // the case from "main", "external", a service ordinal or an advertised name.
    public static IReadOnlyDictionary<string, BatteryPosition> HeadsetPositions(
        IEnumerable<(string Part, ushort? Description, string? Label)> parts) =>
        HeadsetRoles(parts.Select(p => (p.Part, p.Description, p.Label, (string?)null)));

    // Resolve only within the already paired service. A user description on
    // the status characteristic can add an explicit role, never override one.
    internal static IReadOnlyDictionary<string, BatteryPosition> HeadsetRoles(
        IEnumerable<(string Part, ushort? Description, string? Label, string? StatusLabel)> parts)
    {
        var result = new Dictionary<string, BatteryPosition>(StringComparer.Ordinal);
        HashSet<ushort> identifiers = [];
        HashSet<BatteryPosition> positions = [];
        foreach (var (part, description, label, statusLabel) in parts)
        {
            var assigned = BatteryPosition.Unspecified;
            if (description is ushort number)
            {
                if (number is 0 or > LastAssignedDescription || !identifiers.Add(number))
                    return new Dictionary<string, BatteryPosition>();
                assigned = Position(number);
            }
            var named = HeadsetLabel(label);
            var status = HeadsetLabel(statusLabel);
            if (named != BatteryPosition.Unspecified && status != BatteryPosition.Unspecified && status != named)
                return new Dictionary<string, BatteryPosition>();
            if (named == BatteryPosition.Unspecified) named = status;
            if (assigned != BatteryPosition.Unspecified && named != BatteryPosition.Unspecified && assigned != named)
                return new Dictionary<string, BatteryPosition>();
            var role = assigned != BatteryPosition.Unspecified ? assigned : named;
            if ((role != BatteryPosition.Unspecified && !positions.Add(role)) ||
                !result.TryAdd(part, role) || result.Count > Observation.MaxParts)
                return new Dictionary<string, BatteryPosition>();
        }
        return result;
    }

    // Only cached characteristic metadata on a known headset is eligible.
    // Normalize common separators, but never use a substring, a single letter,
    // the Bluetooth name, locale heuristics or the order of services.
    private static BatteryPosition HeadsetLabel(string? label)
    {
        if (label is not { Length: > 0 and <= 64 }) return BatteryPosition.Unspecified;
        Span<char> normalized = stackalloc char[label.Length];
        int length = 0;
        bool space = false;
        foreach (char c in label)
        {
            if (c == ' ') { space = length != 0; continue; }
            if (c is '-' or '_')
            {
                if (length == 0) return BatteryPosition.Unspecified;
                space = true;
                continue;
            }
            if (char.IsControl(c)) return BatteryPosition.Unspecified;
            if (space) normalized[length++] = ' ';
            normalized[length++] = char.ToUpperInvariant(c);
            space = false;
        }
        if (label.AsSpan().TrimEnd() is [.., '-' or '_']) return BatteryPosition.Unspecified;
        return ((ReadOnlySpan<char>)normalized[..length]) switch
        {
            // Without a separator, "battery left" usually means remaining charge.
            "BATTERY LEVEL LEFT" or "BATTERY LEFT" when label.AsSpan().TrimEnd()[..^4].TrimEnd() is [.., '-' or '_']
                => BatteryPosition.Left,
            "LEFT" or "LEFT EARBUD" or "LEFT EAR" or "LEFT BUD" or "LEFT EARBUD BATTERY" or
                "LEFT EARPHONE" or "LEFT BATTERY" or "LEFT EARBUD BATTERY LEVEL" or "LEFT BUD BATTERY" or
                "LEFT BATTERY LEVEL" or "LEFT EARPHONE BATTERY LEVEL" or
                "BATTERY (LEFT)" or "BATTERY LEVEL (LEFT)" or "BATTERY LEVEL (LEFT EARBUD)" or
                "LEFT BATTERY LEVEL STATUS" or "LEFT EARBUD BATTERY LEVEL STATUS" or
                "左耳" or "左耳机" or "左耳电量" or "左耳电池" or "左耳機" or "左耳電量" or "左耳電池" or
                "左耳机电量" or "左耳機電量" or "左イヤホン" or "왼쪽 이어버드" => BatteryPosition.Left,
            "RIGHT" or "RIGHT EARBUD" or "RIGHT EAR" or "RIGHT BUD" or "RIGHT EARBUD BATTERY" or
                "RIGHT EARPHONE" or "RIGHT BATTERY" or "RIGHT EARBUD BATTERY LEVEL" or "RIGHT BUD BATTERY" or
                "BATTERY LEVEL RIGHT" or "RIGHT BATTERY LEVEL" or "BATTERY RIGHT" or
                "RIGHT EARPHONE BATTERY LEVEL" or "BATTERY (RIGHT)" or
                "BATTERY LEVEL (RIGHT)" or "BATTERY LEVEL (RIGHT EARBUD)" or
                "RIGHT BATTERY LEVEL STATUS" or "RIGHT EARBUD BATTERY LEVEL STATUS" or
                "右耳" or "右耳机" or "右耳电量" or "右耳电池" or "右耳機" or "右耳電量" or "右耳電池" or
                "右耳机电量" or "右耳機電量" or "右イヤホン" or "오른쪽 이어버드" => BatteryPosition.Right,
            "CASE" or "CHARGING CASE" or "CHARGING CASE BATTERY" or "CASE BATTERY" or "CHARGING BOX" or
                "CHARGING CASE BATTERY LEVEL" or "CASE BATTERY LEVEL" or "BATTERY LEVEL CASE" or
                "BATTERY LEVEL (CHARGING CASE)" or "BATTERY (CASE)" or "BATTERY LEVEL (CASE)" or
                "CHARGING CASE BATTERY LEVEL STATUS" or "CASE BATTERY LEVEL STATUS" or
                "充电盒" or "充电仓" or "充电舱" or "耳机盒" or "充电盒电量" or "充电盒电池" or
                "充電盒" or "充電倉" or "充電艙" or "耳機盒" or "充電盒電量" or "充電盒電池" or
                "充电仓电量" or "充电舱电量" or "充電倉電量" or "充電艙電量" or
                "充電ケース" or "충전 케이스" => BatteryPosition.Case,
            _ => BatteryPosition.Unspecified
        };
    }

    // GATT Specification Supplement §3.31.2. External power and actual charging are separate fields.
    public static BatteryLevelStatus? ReadStatus(ReadOnlySpan<byte> status,
        BatteryPosition position = BatteryPosition.Unspecified, ushort? description = null)
    {
        if (status.Length < 3 || (status[0] & 0xf8) != 0) return null;
        if (description is > LastAssignedDescription) return null;
        if (description is ushort id && position != BatteryPosition.Unspecified)
        {
            var assigned = Position(id);
            if (assigned != BatteryPosition.Unspecified && assigned != position) return null;
        }
        int flags = status[0];
        int offset = 3 + ((flags & 1) != 0 ? 2 : 0);
        bool hasLevel = (flags & 2) != 0;
        int expected = offset + (hasLevel ? 1 : 0) + ((flags & 4) != 0 ? 1 : 0);
        if (status.Length != expected || (hasLevel && status[offset] > 100)) return null;
        if ((flags & 1) != 0)
        {
            ushort identifier = BinaryPrimitives.ReadUInt16LittleEndian(status[3..]);
            if (identifier > LastAssignedDescription || (description.HasValue && description != identifier)) return null;
            if (position != BatteryPosition.Unspecified && description == null &&
                Position(identifier) != position) return null;
        }
        int power = BinaryPrimitives.ReadUInt16LittleEndian(status[1..]);
        int wired = (power >> 1) & 3, wireless = (power >> 3) & 3;
        if ((flags & 4) != 0 && ((status[^1] & 0xf8) != 0 || (status[^1] & 3) == 3)) return null;
        if ((power & 0x8000) != 0 || wired == 3 || wireless == 3 || ((power >> 9) & 7) > 4) return null;
        bool present = (power & 1) != 0;
        // BAS 1.1 §§3.2.1.2.4–6 and 3.2.1.4. An absent battery cannot
        // specify a percentage, charge state, low/critical band or charging type.
        if (!present && (hasLevel || (power & 0x0fe0) != 0)) return null;
        var source = wired == 1 || wireless == 1 ? PowerSource.External :
            wired == 0 && wireless == 0 ? PowerSource.Battery : PowerSource.Unknown;
        var charging = ((power >> 5) & 3) switch
        {
            1 => ChargeState.Charging, 2 => ChargeState.Discharging,
            3 => ChargeState.NotCharging, _ => ChargeState.Unknown
        };
        return new BatteryLevelStatus(present, hasLevel ? status[offset] : null, charging, source);
    }

    // A broken optional percentage or additional-status field need not hide
    // an independent 2A19 on this same BAS instance. Validate the complete
    // fixed header, battery presence and optional identifier first. Never
    // use any charging bits or percentage from the rejected message.
    public static bool AllowsIndependentLevel(ReadOnlySpan<byte> status, BatteryPosition position, ushort? description)
    {
        if (status.Length < 3 || (status[0] & 0xf8) != 0 || (status[0] & 6) == 0) return false;
        int prefix = (status[0] & 1) == 0 ? 3 : 5;
        int expected = prefix + ((status[0] >> 1) & 1) + ((status[0] >> 2) & 1);
        if (status.Length < prefix || status.Length > expected) return false;
        Span<byte> header = stackalloc byte[prefix];
        status[..prefix].CopyTo(header);
        header[0] &= 1;
        return ReadStatus(header, position, description) is { Present: true };
    }

    public static Cell? WithStatus(Cell cell, ReadOnlySpan<byte> status, ushort? description = null) =>
        ReadStatus(status, cell.Position, description)?.Apply(cell);

    // BAS 1.1 §3.2: a status indication can omit Battery Level entirely. Never
    // give an older percentage a new timestamp just because power changed.
    public static Cell? ParseStatus(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt,
        BatteryPosition position = BatteryPosition.Unspecified, ushort? description = null) =>
        ReadStatus(payload, position, description)?.Measurement(part, readAt, position);

    public static Observation? StatusNotification(ReadOnlySpan<byte> payload, string part, DateTimeOffset timestamp,
        DateTimeOffset now, BatteryPosition position = BatteryPosition.Unspecified, ushort? description = null)
    {
        if (timestamp > now || timestamp == default || string.IsNullOrWhiteSpace(part) ||
            ReadStatus(payload, position, description) is not { } update) return null;
        if (!update.Present)
            return new Observation(LinkState.Online, []) { Absent = [new(part, timestamp)] };
        if (update.Measurement(part, now, position) is { } cell)
            return Observation.Report(cell with { SampledAt = timestamp });
        return new Observation(LinkState.Online, []) { Status = new(part, timestamp, update.Charge, update.Power) };
    }

    public static Cell? Parse(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt)
    {
        if (payload.Length != 1 || payload[0] > 100 || string.IsNullOrWhiteSpace(part)) return null;
        return new Cell(part, payload[0], null, Origin.Gatt, readAt, readAt);
    }
}
