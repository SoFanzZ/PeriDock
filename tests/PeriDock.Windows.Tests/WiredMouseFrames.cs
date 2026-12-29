using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Synthetic replies for the full automatic-read path. No OS handles are opened.
internal static class WiredMouseFrames
{
    internal static byte[] Reply(HidTarget target, StatusRequest request)
    {
        Assert.Equal(LinkKind.Cable, target.Link);
        Assert.True(WindowsHid.Fits(target.Collection, request));
        Assert.Null(request.FollowUp);
        Assert.False(request.IsReply(request.Payload));
        byte[] data = new byte[request.ReplyLength];
        switch (target.Protocol)
        {
            case HidProtocol.NinjaPower:
                Assert.Equal(new FeatureReportLayout(6, 16), request.FeatureLayout);
                new byte[] { 6, 0x12, 0, 0, 1, 0, 1, 0, 73 }.CopyTo(data, 0);
                break;
            case HidProtocol.Aurora:
                if (target.AutomaticRead)
                    Assert.Equal(new FeatureReportLayout(0, 65), request.FeatureLayout);
                new byte[] { 0, 0xa1, 0, 2, 2, 0, 0x83, 0, 73 }.CopyTo(data, 0);
                break;
            case HidProtocol.Evision:
                // Use the transaction's own sequence, not a second request.
                request.Payload.AsSpan(0, 4).CopyTo(data);
                data[8] = 73;
                break;
            case HidProtocol.Pulsefire:
                new byte[] { 0, 0x51, 0, 0, 9, 73 }.CopyTo(data, 0);
                break;
            case HidProtocol.Haste2:
                new byte[] { 0x51, 2, 73 }.CopyTo(data, 0);
                break;
            case HidProtocol.VgnKc2:
                data[0] = 0xb4;
                data[1] = 6;
                data[20] = 73;
                break;
            default:
                throw new InvalidOperationException(target.Protocol.ToString());
        }
        Assert.True(request.IsReply(data));
        return data;
    }
}
