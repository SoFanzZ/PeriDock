using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters;

// Parse only documented clear-text battery fields. No address, account data,
// payload bytes, signal strength or inferred identity are carried by a report.
internal sealed record EarbudBroadcast(ushort? AppleModel, IReadOnlyList<Cell> Cells)
{
    internal EarbudSignal Signal(bool verified) =>
        new(EarbudModels.Name(AppleModel) ?? "Fast Pair 耳机", Cells, verified) { AppleProduct = AppleModel };

    private static Cell Reading(BatteryPosition position, int value, bool charging, DateTimeOffset at) =>
        new(position switch
        {
            BatteryPosition.Left => "left",
            BatteryPosition.Right => "right",
            BatteryPosition.Case => "case",
            _ => Cell.Main
        }, value, null, Origin.BluetoothAdvert, at, at,
            charging ? ChargeState.Charging : ChargeState.NotCharging, Position: position);

    // Input is Apple's manufacturer data after company ID 004C. Ignore
    // pairing-mode and unfamiliar layouts. The sender can be either bud.
    internal static EarbudBroadcast? Apple(ReadOnlySpan<byte> data, DateTimeOffset at)
    {
        ReadOnlySpan<byte> body = default;
        while (!data.IsEmpty)
        {
            if (data.Length < 2 || data[1] > data.Length - 2) return null;
            int size = data[1];
            if (data[0] == 0x07)
            {
                if (size != 25 || !body.IsEmpty) return null;
                body = data.Slice(2, size);
            }
            data = data[(size + 2)..];
        }
        if (body.IsEmpty || body[0] != 1) return null;
        ushort product = BinaryPrimitives.ReadUInt16LittleEndian(body[1..]);
        if (!EarbudModels.IsKnown(product)) return null;
        int first = body[4] & 15;
        int second = body[4] >> 4;
        int power = body[5];
        var cells = new List<Cell>(3);
        if (EarbudModels.IsSingle(product))
        {
            // A companion field on a single-cell headset is often padding.
            // Ambiguous nonzero levels on both sides must not create two cells.
            if (first is > 0 and <= 10 && second is > 0 and <= 10 && first != second) return null;
            bool useSecond = first == 0 && second is > 0 and <= 10;
            Add(BatteryPosition.Main, useSecond ? second : first, useSecond ? 0x20 : 0x10);
        }
        else
        {
            bool leftFirst = (body[3] & 0x20) != 0;
            Add(BatteryPosition.Left, leftFirst ? first : second, leftFirst ? 0x10 : 0x20);
            Add(BatteryPosition.Right, leftFirst ? second : first, leftFirst ? 0x20 : 0x10);
            Add(BatteryPosition.Case, power & 15, 0x40);
        }
        return cells.Count == 0 ? null : new(product, cells);

        void Add(BatteryPosition part, int steps, int mask)
        {
            if (steps <= 10) cells.Add(Reading(part, steps * 10, (power & mask) != 0, at) with { TenPercentSteps = true });
        }
    }

    // Google Fast Pair Battery Notification. The Windows service-data section
    // includes the little-endian 16-bit service UUID. Skip the opaque account
    // filter and salt by their lengths, without retaining or processing them.
    internal static EarbudBroadcast? FastPair(ReadOnlySpan<byte> data, DateTimeOffset at)
    {
        // Exclude the three-byte discoverable model ID. Some controllers
        // deliver just the battery TLV, or omit the case when it is shut.
        if (data.Length is < 6 or > 253 || data is not [0x2c, 0xfe, 0, ..]) return null;
        data = data[3..];
        bool filter = false, salt = false;
        ReadOnlySpan<byte> levels = default;
        while (!data.IsEmpty)
        {
            int size = data[0] >> 4;
            int type = data[0] & 15;
            if (size == 0 || size >= data.Length) return null;
            if (type is 3 or 4)
            {
                // A bare TLV is self-contained. If an account key filter
                // is present its salt must be intact, never guess offsets.
                if (size is not (2 or 3) || !levels.IsEmpty || filter != salt) return null;
                levels = data.Slice(1, size);
            }
            else if (!levels.IsEmpty)
            {
                if (type is 0 or 1 or 2) return null;
            }
            else if (!filter)
            {
                if (type is not (0 or 2)) return null;
                filter = true;
            }
            else if (!salt)
            {
                if (type != 1 || size is not (1 or 2)) return null;
                salt = true;
            }
            else if (type is 0 or 1 or 2) return null;
            data = data[(size + 1)..];
        }
        if (levels.IsEmpty) return null;
        var cells = new List<Cell>(3);
        for (int i = 0; i < levels.Length; i++)
        {
            int level = levels[i] & 127;
            if (level == 127) continue;
            if (level > 100) return null;
            var part = i switch { 0 => BatteryPosition.Left, 1 => BatteryPosition.Right, _ => BatteryPosition.Case };
            cells.Add(Reading(part, level, (levels[i] & 128) != 0, at));
        }
        return cells.Count == 0 ? null : new(null, cells);
    }
}
