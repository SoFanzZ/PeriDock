using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic traffic. No measurements, device identifiers or live HID handles.
public sealed class DriverCoreTests
{
    private static byte[] Packet(string hex)
    {
        byte[] packet = new byte[65];
        Convert.FromHexString(hex).CopyTo(packet, 0);
        return packet;
    }

    [Theory]
    [InlineData(0x0084, "TYPE33ES", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0084, "LunaFury TYPE 33-ES 8K Receiver", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0054, "LunaFury TYPE 33 ES", LinkKind.Cable, "00000000020083")]
    [InlineData(0x0054, "TYPE33ES", LinkKind.Cable, "00000000020083")]
    [InlineData(0x0084, "type33ep", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0054, "TYPE33EL", LinkKind.Cable, "00000000020083")]
    [InlineData(0x0033, "Luna33-B", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0032, "LUNA33", LinkKind.Cable, "00000000020083")]
    [InlineData(0x0066, "Vancer Akitsu Mouse", LinkKind.Cable, "00000002020083")]
    [InlineData(0x0067, "Vancer Akitsu Mouse", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x000a, "Vancer Akitsu Mouse", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0022, "R6 Mouse 2.4G", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0047, "R5 Ultra Mouse 2.4G", LinkKind.Receiver, "00000002020083")]
    [InlineData(0x0046, "R5 Ultra Mouse", LinkKind.Cable, "00000002020083")]
    [InlineData(0x006b, "CRDRAKO KO-ONE 8K RECEIVER", LinkKind.Receiver, "00000002020083")]
    public async Task AddressComesFromTheProductAndMode(ushort pid, string name, LinkKind link, string hex)
    {
        var profile = DriverCore.Profiles.Single(p => p.Vid == 0x373e && p.Pid == pid);
        var raw = CatalogTests.ApprovedFixture(profile) with { Name = name };
        var device = HidCatalog.Classify(raw) with { AutomaticRead = true };
        Assert.True(device.AutoReadCandidate);
        Assert.Equal(link, device.Link);
        if (name.StartsWith("LunaFury ", StringComparison.Ordinal)) Assert.Equal("LunaFury TYPE33ES", device.Label);
        if (link == LinkKind.Receiver)
        {
            var denied = new HidReplay();
            Assert.Equal(Failure.Unsupported, (await denied.ReadAsync(device)).Error);
            Assert.Empty(denied.Queries);
            Assert.Throws<DeviceException>(() => HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery));
            device = device with { RespondingToInput = true };
        }
        var target = HidCatalog.Match(device)!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Packet(hex), request.Payload);
        Assert.False(request.IsReply(request.Payload));
        Assert.Equal(200, request.FeatureReadIntervalMs);
        Assert.Null(request.FollowUp);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
        foreach (var (header, level, state) in new[]
        {
            ("00A100020200830064", 100, ChargeState.NotCharging),
            ("00A100000200830129", 41, ChargeState.Charging),
            ("00A100000202830001", 1, ChargeState.NotCharging)
        })
        {
            var frame = Packet(header);
            Assert.True(request.IsReply(frame));
            var replay = new HidReplay(frame);
            var cell = Assert.Single((await replay.ReadAsync(device)).Cells);
            Assert.Equal(level, cell.Percent);
            Assert.Equal(state, cell.Charge);
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.False(replay.Claimed);
        }
    }

    [Theory]
    [InlineData("00A000020200830044", Failure.Disconnected)]
    [InlineData("00A30002020083004B", Failure.Busy)]
    [InlineData("00A40002020083004B", Failure.Disconnected)]
    [InlineData("00A100020200830000", Failure.Pending)]
    [InlineData("00A100020200830100", Failure.Pending)]
    [InlineData("00A100020200830065", Failure.InvalidReport)]
    [InlineData("00A10002020083FF44", Failure.InvalidReport)]
    [InlineData("00A200020200830044", Failure.InvalidReport)]
    [InlineData("00A100020200840044", Failure.InvalidReport)]
    [InlineData("00A100020100830044", Failure.InvalidReport)]
    [InlineData("01A100020200830044", Failure.InvalidReport)]
    public void StaleOfflineOrMalformedReportsNeverSupplyAPercentage(string hex, Failure error)
    {
        var frame = Packet(hex);
        var result = DriverCore.Decode(frame, DateTimeOffset.UnixEpoch);
        Assert.Equal(error, result.Error);
        Assert.Empty(result.Cells);
        Assert.Empty(DriverCore.Decode(frame.AsSpan(1), DateTimeOffset.UnixEpoch).Cells);
    }

    [Fact]
    public void ASharedVendorNameOrMailboxDoesNotGrantAccess()
    {
        var raw = CatalogTests.ApprovedFixture(DriverCore.Profiles.Single(p => p.Vid == 0x373e && p.Pid == 0x0084));
        var port = raw.Interfaces![0];
        var pointer = raw.Interfaces[1];
        foreach (ushort pid in new ushort[] { 0xb054, 0xb084, 0xb032, 0xb033, 0x0099, 0x001e })
            Assert.Null(HidCatalog.Match(raw with { Interfaces = [port with { Pid = pid }, pointer with { Pid = pid }] }));
        foreach (var name in new[] { "TYPE33ES DFU", "TYPE33ES+Boot", "Wireless Mouse", "LAMZU MAYA X" })
            Assert.Null(HidCatalog.Match(raw with { Name = name }));
        foreach (var other in new[] { port with { Interface = 1 }, port with { FeatureLength = 64 },
            port with { Usage = 1 }, port with { InputLength = 1 }, port with { OutputLength = 1 } })
            Assert.Null(HidCatalog.Match(raw with { Interfaces = [other, pointer] }));
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [port, pointer, pointer with { HandleKey = "other" }] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [port, pointer, pointer with { Usage = 5 }] }).AutoReadCandidate);
    }
}
