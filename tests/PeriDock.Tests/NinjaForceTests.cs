using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic status frames and topology only. These do not certify real devices.
public sealed class NinjaForceTests
{
    private static byte[] Status(byte percent, byte charge = 0, byte online = 1, byte full = 0)
    {
        byte[] data = new byte[32];
        data[0] = 5;
        data[1] = 0x15;
        data[4] = 1;
        data[9] = percent;
        data[10] = charge;
        data[11] = full;
        data[12] = online;
        return data;
    }

    private static byte[] Power(byte command, byte value)
    {
        byte[] data = new byte[16];
        data[0] = 6;
        data[1] = command;
        data[4] = 1;
        data[6] = 1;
        data[8] = value;
        return data;
    }

    [Fact]
    public async Task AllKnownLayoutsReadOnlyTheDocumentedStatusCommands()
    {
        int legacy = 0, modern = 0;
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Protocol is HidProtocol.NinjaStatus or HidProtocol.NinjaPower))
        {
            var endpoint = HidReplay.At(profile.Vid, profile.Pid);
            var target = HidCatalog.Match(endpoint)!;
            var receiver = profile.Link == LinkKind.Receiver;
            Assert.Equal(profile.Pid is 0xae11 or 0xae1c or 0xac11 or 0xac12 or 0xac13 or
                0xe010 or 0xe020 or 0xea01, endpoint.AutoReadCandidate);
            Assert.True(target.RequiresPreview);
            foreach (var name in profile.Products)
                Assert.Equal(profile.Protocol, HidCatalog.Match(CatalogTests.Fixture(profile, name.ToUpperInvariant()))?.Protocol);
            Assert.Null(HidCatalog.Match(CatalogTests.Fixture(profile, profile.Products[0] + " firmware")));
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            Assert.Equal(HidExchange.Feature, request.Exchange);
            Assert.False(request.IsReply(request.Payload));
            Assert.Null(request.FollowUp);
            HidReplay replay;
            if (profile.Protocol == HidProtocol.NinjaStatus)
            {
                legacy++;
                Assert.Equal(Status(0, online: 0), request.Payload);
                int max = profile.Pid is 0xae8a or 0xae8c ? 74 : 704;
                Assert.Equal(new FeatureReportLayout(5, 32, 4, max), request.FeatureLayout);
                var status = Status(76, 1, receiver ? (byte)1 : (byte)0);
                Assert.True(request.IsReply(status));
                replay = new(status);
            }
            else
            {
                modern++;
                Assert.Equal(new FeatureReportLayout(6, 16), request.FeatureLayout);
                Assert.Equal(16, request.Payload.Length);
                Assert.Equal(6, request.Payload[0]);
                Assert.Equal(0x12, request.Payload[1]);
                Assert.Equal(1, request.Payload[4]);
                Assert.Equal(0, request.Payload[6]);
                Assert.True(request.IsReply(Power(0x12, 76)));
                Assert.False(request.IsReply(Power(0x11, 1)));
                replay = receiver ? new(Power(0x13, 1), Power(0x12, 76), Power(0x11, 1)) :
                    new(Power(0x12, 76), Power(0x11, 1));
            }
            var reading = Assert.Single((await replay.ReadAsync(endpoint)).Cells);
            Assert.Equal(76, reading.Percent);
            Assert.Equal(ChargeState.Charging, reading.Charge);
            Assert.False(replay.Claimed);
            if (profile.Protocol == HidProtocol.NinjaStatus) Assert.Equal([StatusQuery.Battery], replay.Queries);
            else if (receiver) Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery, StatusQuery.Charging], replay.Queries);
            else Assert.Equal([StatusQuery.Battery, StatusQuery.Charging], replay.Queries);
        }
        Assert.Equal((14, 5), (legacy, modern));
    }

    [Fact]
    public void OnlyTheReviewedRadioDefinitionCanAutomaticallySendTheSingleQuery()
    {
        var receiver = HidCatalog.Profiles.Single(p => p is { Vid: 0x1915, Pid: 0xae1c });
        Assert.True(receiver.AutoReadCandidate);
        Assert.False((receiver with { StatusProduct = 0xae11 }).AutoReadCandidate);
        Assert.False((receiver with { Revision = 0x0300 }).AutoReadCandidate);
        Assert.False((receiver with { Source = "other" }).AutoReadCandidate);
        Assert.False((receiver with { Capabilities = Capability.Percent }).AutoReadCandidate);
        Assert.False((receiver with { Products = receiver.Products.Add("Sora V2 unknown") }).AutoReadCandidate);
        Assert.False((receiver with { Channel = receiver.Channel with { Feature = 74 } }).AutoReadCandidate);
    }

    [Theory]
    [InlineData(0xae1c, "Ninjutso Sora V2 Receiver")]
    [InlineData(0xae8a, "Ninjutso Sora V2")]
    [InlineData(0xae8c, "Sora V2 Dongle")]
    [InlineData(0xae8c, "Ninjutso Sora V2 8K Receiver")]
    [InlineData(0xad8c, "Sprime PM1 8K Receiver")]
    public async Task ReceiverSilenceAndStaleFlagsCannotBecomeFullOrCharging(int product, string name)
    {
        var device = HidReplay.At(0x1915, (ushort)product, name);
        Assert.Equal(product == 0xae1c, device.AutoReadCandidate);
        var stale = await new HidReplay(Status(90, 1, 0)).ReadAsync(device);
        Assert.Equal(LinkState.Offline, stale.State);
        Assert.Empty(stale.Cells);
        var zero = await new HidReplay(Status(0)).ReadAsync(device);
        Assert.Equal(Failure.Pending, zero.Error);
        Assert.Empty(zero.Cells);
        byte[] wrongId = Status(78), wrongCommand = Status(71);
        wrongId[0] = 4;
        wrongCommand[1] = 0x0d;
        byte[] paddedEcho = Status(0, online: 0);
        paddedEcho[^1] = 1;
        foreach (var frame in new[] { wrongId, wrongCommand, Status(70)[..13], Status(0, online: 0), paddedEcho,
            Status(101), Status(10, 2), Status(22, 1, 2), Status(52, full: 2) })
        {
            var replay = new HidReplay(frame);
            var failed = await replay.ReadAsync(device);
            Assert.Equal(Failure.InvalidReport, failed.Error);
            Assert.Empty(failed.Cells);
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.False(replay.Claimed);
        }
    }

    [Fact]
    public async Task FullRequiresAPrimeReportAndARealLevel()
    {
        var result = await new HidReplay(Status(100, full: 1)).ReadAsync(HidReplay.At(0x1915, 0xac1c));
        Assert.Equal(ChargeState.Full, Assert.Single(result.Cells).Charge);
        var unconfirmed = await new HidReplay(Status(0, full: 1)).ReadAsync(HidReplay.At(0x1915, 0xac1c));
        Assert.Empty(unconfirmed.Cells);
        var sora = await new HidReplay(Status(100, full: 1)).ReadAsync(HidReplay.At(0x1915, 0xae1c));
        Assert.Equal(ChargeState.NotCharging, Assert.Single(sora.Cells).Charge);
    }

    [Fact]
    public async Task ModernReceiverStopsOnOfflineWrongCommandEchoOrCancellation()
    {
        var device = HidReplay.At(0x093a, 0xeb02);
        var offline = new HidReplay(Power(0x13, 0));
        Assert.Equal(LinkState.Offline, (await offline.ReadAsync(device)).State);
        Assert.Equal([StatusQuery.ReceiverLink], offline.Queries);
        byte[] echo = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Charging).Payload;
        var online = Power(0x13, 1);
        var level = Power(0x12, 23);
        var idle = await new HidReplay(online, level, Power(0x11, 0)).ReadAsync(device);
        Assert.Equal(ChargeState.NotCharging, Assert.Single(idle.Cells).Charge);
        byte[] incomplete = Power(0x11, 0);
        incomplete[6] = 0;
        incomplete[^1] = 1;
        foreach (var replay in new[] { new HidReplay(Power(0x13, 2)), new HidReplay(online, Power(0x12, 103)),
            new HidReplay(online, Power(0x11, 1)), new HidReplay(online, level, echo),
            new HidReplay(online, level, incomplete),
            new HidReplay(online, level, Power(0x11, 2)), new HidReplay(online, level, Power(0x11, 1)[..9]) })
        {
            var failed = await replay.ReadAsync(device);
            Assert.Empty(failed.Cells);
            Assert.Equal(Failure.InvalidReport, failed.Error);
            Assert.False(replay.Claimed);
        }
        using var stop = new CancellationTokenSource();
        var cancelled = new HidReplay(online) { AfterResponse = stop.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.ReadAsync(device, stop.Token));
        Assert.Equal([StatusQuery.ReceiverLink], cancelled.Queries);
        Assert.False(cancelled.Claimed);
    }
}
