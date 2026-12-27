using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic transcripts. The same transport must never turn a looped-back
// battery request into a new measurement, even if its header is also a reply.
public sealed class StatusReplyEvidenceTests
{
    [Fact]
    public async Task MatchingRequestEchoCannotCreateBatteryOrPairingEvidence()
    {
        int exercised = 0;
        foreach (var p in HidCatalog.Profiles)
        {
            var endpoint = HidCatalog.Classify(CatalogTests.Fixture(p));
            var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
            if (p.Protocol is HidProtocol.HidPlus or HidProtocol.HidPlusAudio or HidProtocol.RazerFeature) continue;
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            if (request.Payload.Length == 0 || !request.IsReply(request.Payload)) continue;
            exercised++;
            var bus = new HidReplay(request.Payload.ToArray());
            var result = await bus.ReadAsync(endpoint);
            Assert.False(bus.Claimed);
            Assert.True(result.Cells.Count == 0, $"Request echo created a measurement in {p.Model} / {p.Link}");
            Assert.Null(result.BindingToken);
        }
        Assert.True(exercised > 0);
    }

    [Theory]
    [InlineData(LinkKind.Cable)]
    [InlineData(LinkKind.NearLink)]
    public async Task X1EchoIsAmbiguousButARealZeroWithChargingEvidenceIsValid(LinkKind link)
    {
        var request = Evision.Request(link);
        var echo = request.Payload.ToArray();
        Assert.False(request.IsReply(echo));
        var decoded = Evision.Decode(echo, link, DateTimeOffset.UnixEpoch);
        Assert.Empty(decoded.Cells);
        Assert.Equal(Failure.Pending, decoded.Error);
        var endpoint = HidReplay.At(0x373b, (ushort)(link == LinkKind.Cable ? 0x108b : 0x108c));
        var bus = new HidReplay(echo);
        Assert.Empty((await bus.ReadAsync(endpoint)).Cells);
        Assert.False(bus.Claimed);

        var charging = echo.ToArray();
        charging[9] = 1;
        Assert.True(request.IsReply(charging));
        var cell = Assert.Single(Evision.Decode(charging, link, DateTimeOffset.UnixEpoch).Cells);
        Assert.Equal(0, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        charging[8] = 100;
        charging[9] = 0;
        Assert.True(request.IsReply(charging));
        Assert.Equal(100, Assert.Single(Evision.Decode(charging, link, DateTimeOffset.UnixEpoch).Cells).Percent);
    }
}
