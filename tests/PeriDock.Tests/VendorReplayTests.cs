using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class VendorReplayTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly HidInterface Lamzu = new("vendor", 0x373e, 0x001e, 1, 2, 0xffff, 0, 0, 0, 65);
    private static readonly HidInterface Wh80 = new("vendor", 0x19f5, 0xa011, 0x116, 1, 1, 0, 65, 65, 0);
    private static readonly HidInterface X1 = new("vendor", 0x373b, 0x108c, 1, 2, 0xffb3, 1, 64, 64, 0);

    private static Endpoint Fixture(string name, params HidInterface[] pipes) => new(
        new("test-only", LinkKind.Usb), name, DeviceKind.Other, LinkState.Unknown, Interfaces: pipes);

    private static byte[] Packet(int size, string prefix)
    {
        var bytes = new byte[size];
        Convert.FromHexString(prefix).CopyTo(bytes, 0);
        return bytes;
    }

    [Theory]
    [InlineData(0x001e, LinkKind.Receiver)]
    [InlineData(0x001c, LinkKind.Cable)]
    public void AuroraUsesFeatureMailboxOnly(ushort product, LinkKind expected)
    {
        var pipe = Lamzu with { Pid = product };
        var target = HidCatalog.Match(Fixture("LAMZU Maya X", pipe));
        Assert.NotNull(target);
        Assert.Equal(expected, target.Link);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Feature, request.Exchange);
        Assert.Equal(Packet(65, "00000002020083"), request.Payload);
        var reply = Packet(65, "00A100020200830136");
        Assert.True(request.IsReply(reply));
        var cell = Assert.Single(Aurora.Decode(reply, Now).Cells);
        Assert.Equal(54, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.False(request.IsReply(request.Payload));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
    }

    [Theory]
    [InlineData("00A40002020083002A", Failure.Disconnected)]
    [InlineData("000200020200830000", Failure.Disconnected)]
    [InlineData("00A1000202008300FF", Failure.InvalidReport)]
    [InlineData("00A100020200830201", Failure.InvalidReport)]
    [InlineData("00A100020201830145", Failure.InvalidReport)]
    [InlineData("00A100020200810145", Failure.InvalidReport)]
    [InlineData("01A100020200830145", Failure.InvalidReport)]
    public void AuroraStaleMailboxAndSleepCannotBecomeABattery(string hex, Failure result)
    {
        var observation = Aurora.Decode(Packet(65, hex), Now);
        Assert.Equal(result, observation.Error);
        Assert.Empty(observation.Cells);
    }

    [Fact]
    public void NuPhyReadsOnlyOffset20AndVerifiesAllPayloadBytes()
    {
        var target = HidCatalog.Match(Fixture("NuPhy WH80", Wh80));
        Assert.NotNull(target);
        Assert.Equal(LinkKind.Cable, target.Link);
        var read = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Packet(65, "005505002101200000"), read.Payload);
        Assert.Equal(HidExchange.Output, read.Exchange);
        var reply = Packet(65, "00AA05000501200000E4");
        var cell = Assert.Single(NuPhyWh80.Decode(reply, Now).Cells);
        Assert.Equal(100, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        for (int i = 0; i < reply.Length; i++)
        {
            var corrupted = (byte[])reply.Clone();
            corrupted[i] ^= 1;
            Assert.Equal(Failure.InvalidReport, NuPhyWh80.Decode(corrupted, Now).Error);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EvisionValidatesSequenceReportAndMode(bool cable)
    {
        var pipe = cable ? X1 with { Page = 0xffb2, Pid = 0x108b } : X1;
        var target = HidCatalog.Match(Fixture("X1", pipe));
        Assert.NotNull(target);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        var frame = request.Payload.ToArray();
        Assert.Equal(cable ? 4 : 5, frame[0]);
        Assert.Equal(0x1a, frame[3]);
        Assert.All(frame[4..], b => Assert.Equal(0, b));
        frame[8] = 67;
        Assert.True(request.IsReply(frame));
        Assert.Equal(67, Assert.Single(Evision.Decode(frame, target.Link, Now).Cells).Percent);
        frame[1] ^= 1;
        Assert.False(request.IsReply(frame));
        frame[8] = 155;
        Assert.Equal(Failure.InvalidReport, Evision.Decode(frame, target.Link, Now).Error);
        frame[8] = 0;
        if (!cable) Assert.Equal(Failure.Pending, Evision.Decode(frame, target.Link, Now).Error);
    }

    [Fact]
    public void CatalogRejectsSameVidOrWrongCollection()
    {
        foreach (var device in new[]
        {
            Fixture("LAMZU MAYA", Lamzu), Fixture("LAMZU MAYA XL", Lamzu), Fixture("LAMZU MAYA M", Lamzu),
            Fixture("NuPhy WH800", Wh80), Fixture("X10", X1), Fixture("ATK X1 Pro", X1),
            Fixture("Other", X1), Fixture("LAMZU", Lamzu), Fixture("Different", Lamzu), Fixture("LAMZU MAYA X", Lamzu with { Interface = 1 }),
            Fixture("LAMZU MAYA X", Lamzu with { Usage = 1 }), Fixture("LAMZU MAYA X", Lamzu, Lamzu),
            Fixture("NuPhy WH80", Wh80 with { Usage = 6 }), Fixture("NuPhy WH80", Wh80 with { Revision = 0x117 }),
            Fixture("NuPhy WH80", Wh80 with { OutputLength = 64 }), Fixture("WH80", Wh80 with { Interface = 2 }),
            Fixture("ATK X1", X1 with { Pid = 0x108d }), Fixture("ATK X1", X1 with { Page = 0xffb2 }),
            Fixture("ATK X1", X1 with { Usage = 2 }), Fixture("ATK X1", X1, X1)
        })
            Assert.Null(HidCatalog.Match(device));
    }

    [Fact]
    public void RandomMalformedReportsAreSafe()
    {
        var random = new Random(1234);
        for (int i = 0; i < 2000; i++)
        {
            byte[] data = new byte[random.Next(0, 80)];
            random.NextBytes(data);
            Assert.Empty(Evision.Decode(data, LinkKind.NearLink, Now).Cells);
            Assert.Empty(CompX.Decode(data, Now).Cells);
            Assert.Empty(Aurora.Decode(data, Now).Cells);
            Assert.Empty(NuPhyWh80.Decode(data, Now).Cells);
        }
    }

    [Fact]
    public void BindingIsOptionalScopedAndRequiresAFullyValidatedPacket()
    {
        var data = Packet(17, "08030000000401112233");
        data[16] = unchecked((byte)(0x55 - data.Sum(x => x)));
        var one = CompX.Binding(data, "A");
        Assert.NotNull(one);
        Assert.Equal(32, one.Length);
        Assert.NotEqual(one, CompX.Binding(data, "B"));
        data[16]++;
        Assert.Null(CompX.Binding(data, "A"));
        Assert.Null(CompX.Binding(Packet(17, "08030000000101"), "A"));
    }
}
