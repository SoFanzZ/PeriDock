using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    [Theory]
    [InlineData(0x206b)]
    [InlineData(0x2115)]
    [InlineData(0x205c)]
    [InlineData(0x2069)]
    public void QuantumLegacyUsesOnlyTwoGetsOnOneReceiver(ushort pid)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x0ecb && p.Pid == pid);
        var endpoint = Discovered(profile);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        var port = target.Collection with { FeatureLength = 64 };
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.ReadFeatures, request.Exchange);
        Assert.False(endpoint.AutoReadCandidate);
        Assert.True(WindowsHid.Fits(port, request));
        Assert.False(WindowsHid.Fits(port with { Interface = 1 }, request));
        Assert.False(WindowsHid.Fits(port with { Usage = 6, Page = 1 }, request));
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [port, port with { HandleKey = "other" }] }));
        var ids = new List<byte>();
        var frame = WindowsHid.ReadQuantumFeatures(port, request, data =>
        {
            Assert.Equal(64, data.Length);
            ids.Add(data[0]);
            data[1] = data[0] == 0x68 ? (byte)1 : (byte)27;
        }, () => { }, default);
        Assert.Equal<byte>([0x68, 0x49], ids);
        var cell = Assert.Single(RadioHeadsets.Decode(target, frame, DateTimeOffset.UnixEpoch).Cells);
        Assert.Equal(27, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);

        ids.Clear();
        var offline = Assert.Throws<DeviceException>(() => WindowsHid.ReadQuantumFeatures(port, request,
            data => { ids.Add(data[0]); data[1] = 0; }, () => { }, default));
        Assert.Equal(Failure.Disconnected, offline.Reason);
        Assert.Equal<byte>([0x68], ids);
        foreach (byte level in new byte[] { 101, 0xff })
            Assert.Equal(Failure.InvalidReport, Assert.Throws<DeviceException>(() =>
                WindowsHid.ReadQuantumFeatures(port, request, data => data[1] = data[0] == 0x68 ? (byte)1 : level,
                    () => { }, default)).Reason);
        using var cancellation = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => WindowsHid.ReadQuantumFeatures(port, request, data =>
        {
            Assert.Equal(0x68, data[0]);
            data[1] = 1;
            cancellation.Cancel();
        }, () => { }, cancellation.Token));
    }

    [Theory]
    [InlineData(0x0951, 0x16c4)]
    [InlineData(0x0951, 0x1723)]
    [InlineData(0x0951, 0x1749)]
    [InlineData(0x03f0, 0x0e90)]
    [InlineData(0x0951, 0x1743)]
    [InlineData(0x0951, 0x1765)]
    [InlineData(0x03f0, 0x08be)]
    public void HyperXRadioReportMustBelongToTheSelectedFamily(ushort vid, ushort pid)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        var device = Discovered(profile);
        var t = Assert.IsType<HidTarget>(HidCatalog.Match(device));
        Assert.False(device.AutoReadCandidate);
        Assert.True(device.PollSensitive);
        var request = HidCatalog.Request(t, StatusQuery.Battery);
        Assert.True(WindowsHid.Fits(t.Collection, request));
        var now = DateTimeOffset.UnixEpoch;
        if (t.Protocol == HidProtocol.CloudAlpha)
        {
            var link = request.Payload.ToArray();
            link[3] = 1;
            Assert.Equal(Failure.Disconnected, Assert.Throws<DeviceException>(() => request.FollowUp!(link)).Reason);
            link[3] = 0;
            var battery = request.FollowUp!(link);
            Assert.False(battery.IsReply(battery.Payload));
            Assert.Empty(HyperX.Decode(t.Protocol, battery.Payload, now).Cells);
            var data = battery.Payload.ToArray();
            data[3] = 45;
            Assert.Equal(45, Assert.Single(HyperX.Decode(t.Protocol, data, now).Cells).Percent);
            return;
        }
        Assert.False(request.IsReply(request.Payload));
        var frame = new byte[request.ReplyLength];
        if (t.Protocol == HidProtocol.CloudAlpha2)
        {
            Convert.FromHexString("61024700000080").CopyTo(frame, 0);
            Assert.False(request.IsReply(frame));
            frame[0] = 0x51;
            Assert.Equal(ChargeState.Unknown, Assert.Single(RadioHeadsets.Decode(t, frame, now).Cells).Charge);
            frame[3] = 1;
            var cell = Assert.Single(RadioHeadsets.Decode(t, frame, now).Cells);
            Assert.Equal(71, cell.Percent);
            Assert.Equal(ChargeState.Charging, cell.Charge);
            frame[2] = 101;
        }
        else
        {
            Convert.FromHexString("21FF050ED8").CopyTo(frame, 0);
            var other = t.Collection with { Page = (ushort)(t.Collection.Page == 0xff90 ? 0xff53 : 0xff90), HandleKey = "other" };
            Assert.Null(HidCatalog.Match(device with { Interfaces = [t.Collection, other] }));
            Assert.Null(HidCatalog.Match(device with { Interfaces = [t.Collection with { FeatureLength = 20 }] }));
            var cell = Assert.Single(RadioHeadsets.Decode(t, frame, now).Cells);
            Assert.Null(cell.Percent);
            Assert.Equal(3.800m, cell.Volts);
            frame[3] = 0xff;
        }
        Assert.Empty(RadioHeadsets.Decode(t, frame, now).Cells);
    }
}
