using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic status replies. Fixtures are not firmware captures.
internal static class SharedBatteryFrames
{
    internal static byte[] Reply(HidTarget target, StatusRequest request, byte level = 61)
    {
        var q = request.Payload;
        bool cable = target.Link == LinkKind.Cable;
        byte[] head = target.Protocol switch
        {
            HidProtocol.DriverCore when q[3] == 0x8f => [0, 0xa1, 2, 0x8f, 0, 0, level],
            HidProtocol.DriverCore => [0, 0xa1, 0, 2, 2, 0, 0x83, 0, level],
            HidProtocol.CompXPower or HidProtocol.CompX or HidProtocol.CompXControl or HidProtocol.CompXSingle =>
                [8, 4, 0, 0, 0, 2, level, 0],
            HidProtocol.NinjaPower => [6, 0x12, 0, 0, 0, 0, 1, 0, level],
            HidProtocol.NinjaStatus => [5, 0x15, .. new byte[7], level, 0, 0, 1],
            HidProtocol.SonixPage => [0, 0x55, 0x10, .. new byte[23], level],
            HidProtocol.VgnBoard or HidProtocol.CounterBoard => [4, q[1], q[2], 0x1a, q[4], 0, 0, 0, level, 0],
            HidProtocol.HoltekMouse => [0, 0x82, 0, 0, 0, 0, 0, 0, 0, level, 1],
            HidProtocol.BeiYing => [3, 0x50, 0, 1, q[4], 1, level],
            HidProtocol.Eweadn09 => [9, 0x0c, 9, 1, 1, 0, 1, 0, level],
            HidProtocol.PulsarXs => [0, 1, 8, 0x81, 1, 0, 0, level],
            HidProtocol.VaxeePower => [14, 0xa5, 11, 1, 1, level > 100 ? (byte)21 : (byte)((level + 2) / 5)],
            HidProtocol.RkMouse => [0, 1, 1, 2, 0x10, 0, 0, level, 0, 0, 0, 0],
            HidProtocol.LiftElite when q.Length == 65 => [0, 0x4e, 2, 0x97, .. new byte[14], level],
            HidProtocol.LiftElite => [0x4e, 2, 0x97, .. new byte[14], level],
            HidProtocol.AjazzNl => [target.Reports!.Value.Input, 0x13, 18, .. new byte[15], level, 0, 1],
            HidProtocol.AkkoDash => [4, 0, 0, 0x1a, 3, 0, 0, 0, level, 0],
            HidProtocol.BitMouse => [8, 0x72, 0, 5, 0, 7, 1, level],
            HidProtocol.Raigor => [0xb5, 5, 0x94, 4, 0, 0, level, 0],
            HidProtocol.SinoMouse => [5, 0x90, 0x11, level],
            HidProtocol.EvisionKeys or HidProtocol.EvisionMouse or HidProtocol.EvisionHubKeys or HidProtocol.EvisionG3 =>
                [4, q[1], q[2], 0x1a, 0, 0, 0, 1, level, 0],
            HidProtocol.ScyroxCard => [8, 0x2e, 0, 0, level, 0, 1],
            HidProtocol.YjxMouse or HidProtocol.YjxKeyboard => [0, 0xaa, 0x30, 0, 0, 0, 0, 0, 0, level, 0],
            HidProtocol.Crociris => [0, 0x55, 0x12, 4, 0, 0, level],
            HidProtocol.LauncherMouse => [0, cable ? (byte)1 : (byte)0x41, 0, 0x8c, 1, 0, 0, level],
            HidProtocol.NearMouse => [0xa1, 2, .. new byte[18], 2, 0x25, level],
            HidProtocol.Icarus => [6, 5, 0x24, .. new byte[10], level],
            HidProtocol.HecateCable => [0xe0, 0x35, 0xbb, 7, 0, 1, level, 0],
            HidProtocol.QuantumUsb => [0x86, 0, 0xdd, 1, 0, 1, 0, 7, 0, 0, 0, 13, 0, 1, 0, level],
            HidProtocol.KoneAir => [0, 0x90, 10, 4, 0, 0, level],
            HidProtocol.DeluxInfo => [12, 1, 32, 0, q[4], 0, 12, .. new byte[11], level, 0],
            HidProtocol.MasterStatus => [0, 0x47, 0x81, 0x50, .. new byte[7], level, 0, cable ? (byte)0 : (byte)1],
            HidProtocol.PulseStatus => [0x51, 2, level, 0],
            HidProtocol.Telink => [0x51, 6, 1, 0, 0x8a, 0x24, 0x4e, 0xff, 5, 1, cable ? (byte)0 : (byte)9, level, 0],
            HidProtocol.Iqunix => [4, 0, 0, 0x1a, 0, 0, 0, 1, level, 1],
            HidProtocol.SemicoKeys or HidProtocol.SemicoMouse => [0, 0xaa, 0x55, 0xcc, 0x33, 0x0e, level, 1],
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        byte[] reply = new byte[request.ReplyLength];
        head.CopyTo(reply, 0);
        if (target.Protocol is HidProtocol.CompXPower or HidProtocol.CompX or HidProtocol.CompXControl or
            HidProtocol.CompXSingle or HidProtocol.LauncherMouse)
            reply[^1] = unchecked((byte)((target.Protocol == HidProtocol.LauncherMouse ? 0xa1 : 0x55) - head.Sum(x => x)));
        return reply;
    }
}
