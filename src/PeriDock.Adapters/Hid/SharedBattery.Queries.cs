using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class SharedBattery
{
    private static int sequence;
    private static byte Sum(ReadOnlySpan<byte> frame)
    {
        int sum = 0;
        foreach (byte value in frame) sum += value;
        return unchecked((byte)sum);
    }

    // Only the battery operation. Do not ask for product information, settings,
    // charging state on a second channel, or a separate "wake" before a read.
    internal static StatusRequest Request(HidTarget target)
    {
        if (target.AutomaticRead && (!target.AutoReadCandidate || target.Link != LinkKind.Cable && !target.RespondingToInput))
            throw new DeviceException(Failure.PreviewDisabled);
        var (shape, reports) = Layout(target.Protocol);
        if (target.Protocol == HidProtocol.QuantumUsb) return QuantumStatus.Request();
        if (target.Protocol == HidProtocol.Telink) return TelinkStatus.Request(target);
        if (target.Protocol is HidProtocol.HoltekMouse or HidProtocol.BeiYing or HidProtocol.Eweadn09 or
            HidProtocol.PulsarXs or HidProtocol.VaxeePower or HidProtocol.DeluxInfo) return FeatureRequest(target);
        reports = target.Reports ?? reports;
        if (target.Protocol == HidProtocol.SinoMouse)
            return new(HidExchange.Feature, [5, 0x90, 0, 0, 0, 0, 0, 0], 8,
                r => r.Span is [5, 0x90, 0x11, _, _, _, _, _])
                { FeatureLayout = new(5, 8), FeatureReadIntervalMs = 100 };

        int output = target.Protocol switch
        {
            HidProtocol.NearMouse when target.Collection.OutputLength == 256 => 256,
            HidProtocol.MasterStatus when target.Collection.OutputLength == 65 => 65,
            HidProtocol.EvisionMouse when target.Collection is { Vid: 0x320f, Pid: 0x226f, OutputLength: 32 } => 32,
            HidProtocol.LiftElite when target.Collection.OutputLength == 65 => 65,
            _ => shape.Output!.Value
        };
        var bytes = new byte[output];
        bytes[0] = reports!.Value.Output;
        switch (target.Protocol)
        {
            case HidProtocol.MasterStatus:
                bytes[1] = 0x46;
                bytes[2] = 0x81;
                break;
            case HidProtocol.KoneAir:
                bytes[1] = 0x90;
                bytes[2] = 0x0a;
                break;
            case HidProtocol.PulseStatus:
                bytes[1] = 2;
                break;
            case HidProtocol.CompXPower:
                bytes = CompX.Request(StatusQuery.Battery).Payload;
                break;
            case HidProtocol.RkMouse:
                ((ReadOnlySpan<byte>)[1, 1, 2, 1]).CopyTo(bytes.AsSpan(1));
                break;
            case HidProtocol.AjazzNl:
                bytes[1] = 0x13;
                break;
            case HidProtocol.LiftElite:
                ((ReadOnlySpan<byte>)[0x4e, 2, 0x81, 0, 0xb0]).CopyTo(bytes.AsSpan(output - 64));
                break;
            case HidProtocol.AkkoDash:
                bytes[3] = 0x1a;
                bytes[4] = 3;
                bytes[7] = 0x55;
                bytes[1] = Sum(bytes.AsSpan(3));
                break;
            case HidProtocol.BitMouse:
                bytes[2] = 0x72;
                bytes[3] = 2;
                bytes[5] = target.Link == LinkKind.Cable && target.Collection.Pid != 0x124c ? (byte)0 : (byte)1;
                bytes[6] = 7;
                bytes[7] = 1;
                bytes[1] = Sum(bytes.AsSpan(2, 6));
                break;
            case HidProtocol.Raigor:
                bytes[1] = 5;
                break;
            case HidProtocol.Iqunix:
                bytes[3] = 0x1a;
                break;
            case HidProtocol.HecateCable:
                bytes[1] = 0x35;
                bytes[2] = 0xbb;
                bytes[3] = 1;
                break;
            case HidProtocol.Icarus:
                bytes[1] = 5;
                break;
            case HidProtocol.EvisionKeys:
            case HidProtocol.EvisionHubKeys:
            case HidProtocol.EvisionMouse:
            case HidProtocol.EvisionG3:
                ushort ticket = target.Protocol == HidProtocol.EvisionG3 ? (ushort)0x20 :
                    (ushort)(1 + ((uint)Interlocked.Increment(ref sequence) % ushort.MaxValue));
                BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1), ticket);
                bytes[3] = 0x1a;
                bytes[4] = target.Protocol switch
                {
                    HidProtocol.EvisionMouse => 2, HidProtocol.EvisionKeys => 0, _ => 6
                };
                break;
            case HidProtocol.ScyroxCard:
                bytes[1] = 0x2e;
                bytes[^1] = Sum(bytes);
                break;
            case HidProtocol.YjxKeyboard:
            case HidProtocol.YjxMouse:
                ((ReadOnlySpan<byte>)[0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 1]).CopyTo(bytes.AsSpan(1));
                break;
            case HidProtocol.Crociris:
                bytes[1] = 0xaa;
                bytes[2] = 0x12;
                break;
            case HidProtocol.LauncherMouse:
                bytes[1] = LauncherOp(target);
                bytes[3] = 0x81;
                bytes[4] = 1;
                bytes[^1] = unchecked((byte)(0xa1 - Sum(bytes)));
                break;
            case HidProtocol.NearMouse:
                bytes[1] = 2;
                break;
            case HidProtocol.SemicoKeys:
            case HidProtocol.SemicoMouse:
                ((ReadOnlySpan<byte>)[0xaa, 0x55, 0xcc, 0x33, 0x0e]).CopyTo(bytes.AsSpan(1));
                break;
            default: throw new DeviceException(Failure.Unsupported);
        }

        int size = target.Protocol switch
        {
            HidProtocol.NearMouse => 64,
            HidProtocol.MasterStatus => target.Collection.InputLength,
            _ => output
        };
        var exchange = target.Protocol == HidProtocol.Icarus ? HidExchange.SetOutput : HidExchange.Output;
        return new(exchange, bytes, size, r =>
        {
            var f = r.Span;
            if (f.Length != size || f.SequenceEqual(bytes)) return false;
            if (target.Protocol is HidProtocol.EvisionMouse or HidProtocol.EvisionKeys or
                HidProtocol.EvisionHubKeys or HidProtocol.EvisionG3)
                if (f[1] != bytes[1] || f[2] != bytes[2] || f[8] == 0 && f[9] == 0) return false;
            return Parse(target, f).HasValue;
        }) { ExpectedReport = reports.Value.Input == reports.Value.Output ? reports.Value.Input : null };
    }

    private static byte LauncherOp(HidTarget target) => target.Link == LinkKind.Cable ? (byte)1 : (byte)0x41;
    private readonly record struct Value(byte Percent, ChargeState State = ChargeState.Unknown);
    private static ChargeState Charge(byte flag) => flag == 0 ? ChargeState.NotCharging : ChargeState.Charging;

    // Check framing again at the decoder boundary, independently of the live
    // exchange filter. No battery sample is manufactured from an offline flag.
    private static Value? Parse(HidTarget target, ReadOnlySpan<byte> f)
    {
        var protocol = target.Protocol;
        if (!IsFamily(protocol)) return null;
        var shape = Layout(protocol).Item1;
        int? expected = protocol switch
        {
            HidProtocol.MasterStatus when target.Collection.InputLength == 65 => 65,
            HidProtocol.EvisionMouse when target.Collection is { Vid: 0x320f, Pid: 0x226f, InputLength: 32 } => 32,
            HidProtocol.LiftElite when target.Collection.InputLength == 65 => 65,
            _ => FeatureOnly(protocol) ? shape.Feature : shape.Input
        };
        if (f.Length != expected) return null;
        switch (protocol)
        {
            case HidProtocol.QuantumUsb when QuantumStatus.Matches(f):
                return new((byte)(f[15] & 127), Charge((byte)(f[15] >> 7)));
            case HidProtocol.PulseStatus when f is [0x51, 2, _, _, ..]:
                return new(f[2], f[3] <= 2 ? Charge(f[3]) : ChargeState.Unknown);
            case HidProtocol.KoneAir when f is [0, 0x90, 0x0a, 4, ..]:
                // Some firmware repeats this value later in the frame.
                // The short reply still has the level at byte 5 after ID 00.
                return new(f[6]);
            case HidProtocol.MasterStatus when f is [0, 0x47, 0x81, ..] &&
                (f[13] == 0) == (target.Link == LinkKind.Cable):
                return new(f[11], f[12] <= 1 ? Charge(f[12]) : ChargeState.Unknown);
            case HidProtocol.BeiYing:
            case HidProtocol.DeluxInfo:
            case HidProtocol.Eweadn09:
            case HidProtocol.HoltekMouse:
            case HidProtocol.PulsarXs:
            case HidProtocol.VaxeePower:
                return ParseFeature(target, f);
            case HidProtocol.RkMouse when f is [0, _, _, 2, _, ..] &&
                (f[1] & 31) == 1 && (f[2] & 15) == 1 && (f[4] & 16) != 0 && f[8] == 0:
                return new(f[7], f[11] <= 1 ? Charge(f[11]) : ChargeState.Unknown);
            case HidProtocol.AjazzNl when f is [0x0a or 0x0b, 0x13, >= 18 and <= 124, 0, ..] &&
                f[0] == target.Reports?.Input && f[17] <= 1 && f[20] <= 1:
                return new(f[18], f[20] == 1 ? ChargeState.NotCharging : Charge(f[17]));
            case HidProtocol.LiftElite:
                if (f is [0, ..] && f.Length == 65) f = f[1..];
                return f.Length == 64 && f is [0x4e, 2, 0x97, ..] && f[18] == 0
                    ? new(f[17], Charge((byte)(f[22] & 1))) : null;
            case HidProtocol.AkkoDash when f is [4, _, _, 0x1a, ..]:
                return new(f[8], Charge(f[9]));
            case HidProtocol.Icarus when f is [6, 5, 0x24 or 0x26, ..]:
                return new(f[13]);
            case HidProtocol.Icarus when f is [6, 0xfa, 3, _, _, 3, _, <= 1, ..]:
                return new(f[6], Charge(f[7]));
            case HidProtocol.HecateCable when f is [0xe0, 0x35, 0xbb, 7, 0, <= 1, _, <= 1, ..]:
                return new(f[6], Charge(f[7]));
            case HidProtocol.Iqunix when f is [4, 0, 0, 0x1a, 0, 0, 0, 1, ..]:
                return new(f[8]);
            case HidProtocol.CompXPower when f is [8, 4, 0, 0, 0, <= 10, _, <= 1, ..] && Sum(f) == 0x55:
                if (target.Collection is { Vid: 0x373b, Pid: 0x111a } && f[5] < 2) return null;
                return new(f[6], f[5] == 1 ? ChargeState.Unknown : Charge(f[7]));
            case HidProtocol.BitMouse when f is [8, 0x72, _, _, _, 7, 1, ..]:
                return new(f[2] == 0xff ? (byte)0 : f[7]);
            case HidProtocol.Raigor when f is [0xb5, 5, 0x94, 4, ..] or [0xb5, 0x67, ..]:
                byte value = f[1] == 5 ? f[6] : f[7];
                return new(value == 0x40 ? (byte)0 : value);
            case HidProtocol.SinoMouse when f is [5, 0x90, 0x11, ..]:
                return new(f[3]);
            case HidProtocol.EvisionMouse:
            case HidProtocol.EvisionG3:
            case HidProtocol.EvisionHubKeys:
            case HidProtocol.EvisionKeys:
                if (f is not [4, _, _, 0x1a, _, 0, 0, _, _, <= 2, ..] || (f[1] | f[2]) == 0) return null;
                if (protocol != HidProtocol.EvisionG3) return new(f[8], Charge(f[9]));
                if (f[1] != 0x20 || f[2] != 0) return null;
                bool charging = f[9] == 2 || f[9] == 1 && target.Link == LinkKind.Cable && f[8] < 100;
                return new(f[8], charging ? ChargeState.Charging : ChargeState.NotCharging);
            case HidProtocol.ScyroxCard when f is [8, 0x0e, ..] or [8, 0x2e, _, _, _, _, 1, ..]:
                return f[5] <= 1 ? new(f[4], Charge(f[5])) : null;
            case HidProtocol.YjxMouse or HidProtocol.YjxKeyboard when f is [0, 0xaa, 0x30, ..] && f[10] <= 1:
                return new(f[9], Charge(f[10]));
            case HidProtocol.Crociris when f is [0, 0x55, 0x12, >= 2 and <= 60, _, <= 1, ..]:
                return new(f[6], f[3] >= 3 && f[7] == 1 && f[6] == 100 ? ChargeState.Full : Charge(f[5]));
            case HidProtocol.LauncherMouse when f is [0, _, _, 0x8c or 0x8e, 1, ..] && f[1] == LauncherOp(target):
                if ((f[1] == 0x41 || f[3] == 0x8e) && Sum(f) != 0xa1) return null;
                if (f[3] == 0x8c) return new(f[7], Charge(f[6]));
                return f[6] > 3 ? null : new(f[7], f[6] == 2 ? ChargeState.Full : Charge(f[6]));
            case HidProtocol.NearMouse when f is [0xa1, 2, ..] && f[20] == 2 && f[21] == 0x25:
                return new(f[22]);
            case HidProtocol.SemicoKeys or HidProtocol.SemicoMouse when f is [0, 0xaa, 0x55, 0xcc, 0x33, 0x0e, _, <= 3, ..]:
                return new(f[7] == 0 ? (byte)0 : f[6]);
            default: return null;
        }
    }

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (target.Protocol == HidProtocol.Telink)
            return TelinkStatus.Decode(target, frame, now);
        if (Parse(target, frame) is not { Percent: <= 100 } sample) return Observation.Fault(Failure.InvalidReport);
        // These ADCs can immediately return 100 when plugged in. Only the
        // explicit full state denotes 100%, never store a charging spike.
        if (target.Protocol == HidProtocol.DeluxInfo && sample.State == ChargeState.Charging)
            return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now,
                ChargeState.Charging) { ChargeOnly = true });
        if (sample.Percent == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, sample.Percent, null, Origin.VendorHid, now, now, sample.State));
    }
}
