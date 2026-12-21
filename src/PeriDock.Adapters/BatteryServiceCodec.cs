using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters;

public static class BatteryServiceCodec
{
    // GATT Specification Supplement §3.31.2. External power and actual charging are separate fields.
    public static Cell? WithStatus(Cell cell, ReadOnlySpan<byte> status)
    {
        if (status.Length < 3 || (status[0] & 0xf8) != 0) return null;
        int flags = status[0];
        int offset = 3 + ((flags & 1) != 0 ? 2 : 0);
        bool hasLevel = (flags & 2) != 0;
        int expected = offset + (hasLevel ? 1 : 0) + ((flags & 4) != 0 ? 1 : 0);
        if (status.Length != expected || (hasLevel && status[offset] != cell.Percent)) return null;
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

    public static Cell? Parse(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt)
    {
        if (payload.Length != 1 || payload[0] > 100 || string.IsNullOrWhiteSpace(part)) return null;
        return new Cell(part, payload[0], null, Origin.Gatt, readAt, readAt);
    }
}
