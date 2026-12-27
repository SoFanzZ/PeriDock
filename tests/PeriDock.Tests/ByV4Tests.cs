using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ByV4Tests
{
    [Theory]
    [InlineData(0x2a03, LinkKind.Receiver, 3)]
    [InlineData(0x2a04, LinkKind.Receiver, 1)]
    [InlineData(0x200b, LinkKind.Cable, 3)]
    public async Task ExactModelReportAndLengthAreRequired(int id, LinkKind link, int mi)
    {
        var endpoint = HidReplay.At(0x391d, (ushort)id);
        var target = HidCatalog.Match(endpoint)!;
        Assert.Equal(link, target.Link);
        Assert.Equal(mi, target.Collection.Interface);
        Assert.Equal(Capability.Percent, target.Capabilities);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal((byte)9, request.ExpectedReport);
        Assert.Equal(0x6e, request.Payload[^1]);
        Assert.Equal(255, request.Payload.Sum(b => b));
        Assert.Null(request.FollowUp);
        Assert.False(request.IsReply(request.Payload));
        var report = request.Payload.ToArray();
        report[6] = 2;
        report[7] = 30;
        report[63] = 0x4e;
        Assert.True(request.IsReply(report));
        var sample = Assert.Single((await new HidReplay(report).ReadAsync(endpoint)).Cells);
        Assert.Equal(30, sample.Percent);
        Assert.Null(sample.SampledAt);
        Assert.Equal(ChargeState.Unknown, sample.Charge);
        for (int i = 0; i < report.Length; i++)
        {
            report[i] ^= 1;
            Assert.Equal(Failure.InvalidReport, ByV4.Decode(report, DateTimeOffset.UtcNow).Error);
            report[i] ^= 1;
        }
        Assert.Null(HidCatalog.Match(endpoint with
        {
            Interfaces = [target.Collection with { InputLength = 20, OutputLength = 20 }]
        }));
    }

    [Theory]
    [InlineData(0, 2, Failure.Pending)]
    [InlineData(101, 2, Failure.InvalidReport)]
    [InlineData(55, 0, Failure.InvalidReport)]
    [InlineData(66, 55, Failure.InvalidReport)]
    public void RejectsInvalidPayloadEvenWhenSumIsValid(byte level, byte length, Failure failure)
    {
        var packet = ByV4.Request().Payload;
        packet[6] = length;
        packet[7] = level;
        packet[63] = unchecked((byte)(packet[63] - level - length));
        Assert.Equal(failure, ByV4.Decode(packet, DateTimeOffset.UtcNow).Error);
    }
}
