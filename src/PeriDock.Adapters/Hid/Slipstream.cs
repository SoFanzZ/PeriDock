using System.Buffers.Binary;
using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Dedicated, unnumbered Bragi HID channel. iCUE must be closed: a GET
// reply identifies its sender and opcode, but not the requested property.
internal static class Slipstream
{
    internal static HidProfile[] Profiles() =>
    [
        Create(0x2b07, ["K65 PLUS Wireless Receiver", "CORSAIR K65 PLUS Wireless Receiver"],
            "CORSAIR K65 PLUS Wireless", DeviceKind.Keyboard, 668),
        Create(0x2b11, ["CORSAIR K65 PLUS WIRELESS Keyboard"],
            "CORSAIR K65 PLUS Wireless", DeviceKind.Keyboard, 3920),
        Create(0x1b65, ["CORSAIR HARPOON RGB WIRELESS Gaming Dongle"],
            "CORSAIR HARPOON RGB Wireless", DeviceKind.Mouse, 1692)
    ];

    private static HidProfile Create(ushort pid, ImmutableArray<string> names,
        string label, DeviceKind kind, int issue) => new(0x1b1c, pid, null, names, label, kind,
        pid == 0x2b11 ? LinkKind.Cable : LinkKind.Receiver, HidProtocol.Slipstream,
        new(0xff42, 1, 65, 65, 0, 1, DedicatedReport: 0), $"wdm-{issue}",
        new(0xff42, 2, 65, 0, 0, 2), Capabilities: Capability.Percent);

    private static byte Slot(ushort pid) => pid switch
    {
        0x2b11 => 0,
        0x2b07 or 0x1b65 => 1,
        _ => throw new DeviceException(Failure.Unsupported)
    };

    private static bool KnownDevice(ushort receiver, uint product) => receiver switch
    {
        0x2b07 => product is 0x2b10 or 0x2b11 or 0x2b23,
        0x1b65 => product == 0x1b5e,
        _ => false
    };

    private static bool HasHeader(ReadOnlySpan<byte> frame, byte slot) =>
        frame.Length == 65 && frame[0] == 0 && frame[1] == slot && frame[2] == 2;

    private static uint Value(ReadOnlySpan<byte> frame) => BinaryPrimitives.ReadUInt32LittleEndian(frame[4..]);

    internal static StatusRequest Request(ushort pid)
    {
        byte slot = Slot(pid);

        StatusRequest Build(bool identify, uint? previous = null)
        {
            var payload = new byte[65];
            payload[1] = (byte)(8 + slot);
            payload[2] = 2;
            payload[3] = identify ? (byte)0x12 : (byte)0x0f;

            bool Accept(ReadOnlyMemory<byte> reply)
            {
                var frame = reply.Span;
                if (!HasHeader(frame, slot)) return false;
                if (frame[3] != 0) throw new DeviceException(frame[3] == 5 ? Failure.Unsupported : Failure.Unavailable);
                var value = Value(frame);
                if (identify)
                {
                    if (!KnownDevice(pid, value)) throw new DeviceException(Failure.Unsupported);
                }
                else
                {
                    // Values below 1% can be a competing program's power-state reply.
                    if (value < 10) throw new DeviceException(Failure.Pending);
                    if (value > 1000 || previous is uint first && value != first)
                        throw new DeviceException(Failure.InvalidReport);
                }
                return true;
            }

            StatusRequest Advance(ReadOnlyMemory<byte> reply)
            {
                if (!Accept(reply)) throw new DeviceException(Failure.InvalidReport);
                return Build(false, identify ? null : Value(reply.Span));
            }
            return new(HidExchange.Output, payload, 65, Accept)
            {
                ExchangeLimit = identify ? 3 : 2, FollowUp = previous.HasValue ? null : Advance, ExpectedReport = 0
            };
        }
        // The dedicated cable is local. A receiver must prove the paired model
        // on its known slot before either of the two agreeing battery reads.
        return Build(slot != 0);
    }

    internal static Observation Decode(ushort pid, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!HasHeader(frame, Slot(pid)) || frame[3] != 0 || Value(frame) is < 10 or > 1000)
            return Observation.Fault(Failure.InvalidReport);
        int percent = (int)(Value(frame) / 10);
        return Observation.Report(new Cell(Cell.Main, percent, null, Origin.VendorHid, now, null));
    }
}
