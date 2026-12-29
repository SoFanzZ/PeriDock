using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class SharedBattery
{
    private static int infoSequence;
    private static byte BeiYingSequence(ushort pid) => pid is 0x1019 or 0x102a or 0x101f or 0x1020 or 0x104f
        ? (byte)2 : (byte)0;

    private static StatusRequest FeatureRequest(HidTarget target)
    {
        var shape = Layout(target.Protocol).Item1;
        var request = new byte[shape.Feature!.Value];
        var exchange = HidExchange.Feature;
        int delay = 60;
        switch (target.Protocol)
        {
            case HidProtocol.DeluxInfo:
                request[0] = 0x0c;
                request[1] = 1;
                request[2] = 0x20;
                request[4] = unchecked((byte)Interlocked.Increment(ref infoSequence));
                delay = 30;
                break;
            case HidProtocol.HoltekMouse:
                // Feature 00 asks for status. The answer is on the vendor
                // input stream, not GET_FEATURE or a mouse input collection.
                request[1] = 0x82;
                exchange = HidExchange.FeatureInput;
                break;
            case HidProtocol.PulsarXs:
                request[2] = 8;
                request[3] = 0x81;
                request[4] = 1;
                request[63] = Sum(request.AsSpan(1, 62));
                break;
            case HidProtocol.VaxeePower:
                ((ReadOnlySpan<byte>)[0x0e, 0xa5, 0x0b, 1, 1]).CopyTo(request);
                delay = 100;
                break;
            case HidProtocol.BeiYing:
                request[0] = 3;
                request[2] = 0x50;
                request[4] = BeiYingSequence(target.Collection.Pid);
                request[5] = 0x4f;
                request[6] = 0x81;
                request[1] = Sum(request.AsSpan(2));
                delay = request[4] == 2 ? 200 : 100;
                break;
            case HidProtocol.Eweadn09:
                ((ReadOnlySpan<byte>)[9, 0x0c, 9, 1, 1, 0, 1, 0]).CopyTo(request);
                break;
            default: throw new DeviceException(Failure.Unsupported);
        }
        int size = exchange == HidExchange.FeatureInput ? shape.Input!.Value : request.Length;
        return new(exchange, request, size, packet => packet.Length == size &&
            !packet.Span.SequenceEqual(request) && ParseFeature(target, packet.Span) is { Percent: <= 100 })
        {
            FeatureLayout = new(request[0], request.Length),
            FeatureReadIntervalMs = delay,
            ExpectedReport = exchange == HidExchange.FeatureInput ? (byte)0 : null,
            ExchangeLimit = 1
        };
    }

    private static Value? ParseFeature(HidTarget target, ReadOnlySpan<byte> f)
    {
        switch (target.Protocol)
        {
            case HidProtocol.DeluxInfo when f is [0x0c, 1, 0x20, 0, _, _, > 0, ..] && f[18] <= 100:
                return f[19] switch
                {
                    0 => new(f[18], ChargeState.NotCharging),
                    1 => new(0, ChargeState.Charging),
                    2 => new(100, ChargeState.Full),
                    _ => null
                };
            case HidProtocol.HoltekMouse when f is [0, 0x82, ..] && f[10] <= 1:
                return f[10] == 0 ? new(0) : new((byte)(f[9] & 0x7f), Charge((byte)(f[9] >> 7)));
            case HidProtocol.PulsarXs when f is [0, 1, 8, 0x81, 1, ..]:
                return new(f[7]);
            case HidProtocol.VaxeePower when f is [0x0e, 0xa5, 0x0b, 1, 1, <= 20, ..]:
                // The protocol defines the returned unit as five percent.
                return new((byte)(f[5] * 5));
            case HidProtocol.BeiYing when f is [3, _, 0, >= 1 and <= 58, _, _, _, ..] &&
                f[4] == BeiYingSequence(target.Collection.Pid) && (f[4] != 2 || f[5] == 1):
                return new((byte)(f[6] & 0x7f), Charge((byte)(f[6] >> 7)));
            case HidProtocol.Eweadn09 when f is [9, 0x0c, 9, 1, 1, 0, 1, 0, > 0, ..]:
                return new(f[8]);
            default: return null;
        }
    }
}
