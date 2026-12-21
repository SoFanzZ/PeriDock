using PeriDock.Core;

namespace PeriDock.Adapters;

public static class BatteryServiceCodec
{
    public static Cell? Parse(ReadOnlySpan<byte> payload, string part, DateTimeOffset readAt)
    {
        if (payload.Length != 1 || payload[0] > 100 || string.IsNullOrWhiteSpace(part)) return null;
        return new Cell(part, payload[0], null, Origin.Gatt, readAt, readAt);
    }
}
