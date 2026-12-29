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
            HidProtocol.CompXPower => [8, 4, 0, 0, 0, 2, level, 0],
            HidProtocol.BitMouse => [8, 0x72, 0, 5, 0, 7, 1, level],
            HidProtocol.Raigor => [0xb5, 5, 0x94, 4, 0, 0, level, 0],
            HidProtocol.SinoMouse => [5, 0x90, 0x11, level],
            HidProtocol.EvisionKeys or HidProtocol.EvisionMouse or HidProtocol.EvisionHubKeys or HidProtocol.EvisionG3 =>
                [4, q[1], q[2], 0x1a, 0, 0, 0, 1, level, 0],
            HidProtocol.ScyroxCard => [8, 0x2e, 0, 0, level, 0, 1],
            HidProtocol.YjxMouse => [0, 0xaa, 0x30, 0, 0, 0, 0, 0, 0, level, 0],
            HidProtocol.Crociris => [0, 0x55, 0x12, 4, 0, 0, level],
            HidProtocol.LauncherMouse => [0, cable ? (byte)1 : (byte)0x41, 0, 0x8c, 1, 0, 0, level],
            HidProtocol.NearMouse => [0xa1, 2, .. new byte[18], 2, 0x25, level],
            HidProtocol.Icarus => [6, 5, 0x24, .. new byte[10], level],
            HidProtocol.HecateCable => [0xe0, 0x35, 0xbb, 7, 0, 1, level, 0],
            HidProtocol.Iqunix => [4, 0, 0, 0x1a, 0, 0, 0, 1, level, 1],
            HidProtocol.SemicoKeys or HidProtocol.SemicoMouse => [0, 0xaa, 0x55, 0xcc, 0x33, 0x0e, level, 1],
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };
        byte[] reply = new byte[request.ReplyLength];
        head.CopyTo(reply, 0);
        if (target.Protocol is HidProtocol.CompXPower or HidProtocol.LauncherMouse)
            reply[^1] = unchecked((byte)((target.Protocol == HidProtocol.CompXPower ? 0x55 : 0xa1) - head.Sum(x => x)));
        return reply;
    }
}
