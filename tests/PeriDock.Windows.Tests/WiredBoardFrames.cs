using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Tests;

// Synthetic 73% test vectors for the catalogue contract. Reuse only the
// request counter of the live test operation, never generate a second one.
internal static class WiredBoardFrames
{
    internal static byte[] Reply(HidTarget target, StatusRequest request)
    {
        Assert.Equal(LinkKind.Cable, target.Link);
        Assert.Equal(HidExchange.Output, request.Exchange);
        Assert.Null(request.FollowUp);
        var reply = new byte[request.ReplyLength];
        switch (target.Protocol)
        {
            case HidProtocol.CounterBoard:
            case HidProtocol.VgnBoard:
                reply[0] = 4;
                if (target.Protocol == HidProtocol.CounterBoard)
                    request.Payload.AsSpan(1, 2).CopyTo(reply.AsSpan(1));
                else reply[4] = 6;
                reply[3] = 0x1a;
                reply[8] = 73;
                break;
            case HidProtocol.ByV4:
                new byte[] { 9, 0x87, 0, 0, 1, 0, 2, 73 }.CopyTo(reply, 0);
                reply[^1] = 35;
                break;
            case HidProtocol.Keychron8K:
                reply[0] = 0xb4;
                reply[1] = 6;
                reply[20] = 73;
                break;
            case HidProtocol.NuPhy:
                new byte[] { 0, 0xaa, 5, 0, 106, 1, 0x20, 0, 0, 73 }.CopyTo(reply, 0);
                break;
            default: throw new InvalidOperationException(target.Protocol.ToString());
        }
        return reply;
    }
}
