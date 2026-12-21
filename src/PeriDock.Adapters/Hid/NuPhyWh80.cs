using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static class NuPhyWh80
{
    // Read one byte at offset 0x20. Byte 0 is the Windows unnumbered-report prefix.
    public static StatusRequest Request()
    {
        var payload = new byte[65];
        payload[1] = 0x55;
        payload[2] = 5;
        payload[5] = 1;
        payload[6] = 0x20;
        payload[4] = Checksum(payload);
        return new(HidExchange.Output, payload, payload.Length, packet => Recognize(packet.Span));
    }

    private static bool Recognize(ReadOnlySpan<byte> data) =>
        data.Length == 65 && data[0] == 0 && data[1] == 0xAA && data[2] == 5 && data[3] == 0 &&
        data[5] == 1 && data[6] == 0x20 && data[7] == 0 && data[8] == 0;

    private static byte Checksum(ReadOnlySpan<byte> data)
    {
        int sum = 0;
        foreach (var value in data[5..]) sum += value;
        return (byte)(sum & 0xff);
    }

    public static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Recognize(data) || data[4] != Checksum(data)) return Observation.Fault(Failure.InvalidReport);
        int level = data[9] & 0x7f;
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        var charge = (data[9] & 0x80) == 0 ? ChargeState.NotCharging : ChargeState.Charging;
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
