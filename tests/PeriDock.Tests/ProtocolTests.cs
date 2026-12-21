using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ProtocolTests
{
    private static readonly HidInterface Pipe = new("pipe", 0x373B, 0x1303, 0x120, 1, 0xff02, 2, 17, 17, 0);
    private static readonly HidInterface Tag = Pipe with { HandleKey = "tag", Page = 0xff04, InputLength = 0, OutputLength = 0, FeatureLength = 8 };
    private static readonly Endpoint Receiver = new(new("usb-1", LinkKind.Usb), "Wireless mouse 8k dongle-M",
        DeviceKind.Receiver, LinkState.Unknown, Interfaces: [Pipe, Tag]);

    private sealed class Bus(params byte[][] replies) : IStatusTransport
    {
        public List<StatusQuery> Calls { get; } = [];
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls.Add(query);
            return Task.FromResult<ReadOnlyMemory<byte>>(replies[Calls.Count - 1]);
        }
    }

    // Synthetic packets. This is not a hardware capture.
    private static byte[] Frame(byte command, params byte[] data)
    {
        var bytes = new byte[17];
        bytes[0] = 8;
        bytes[1] = command;
        bytes[5] = (byte)data.Length;
        data.CopyTo(bytes, 6);
        bytes[16] = unchecked((byte)(0x55 - bytes.Sum(b => b)));
        return bytes;
    }

    [Fact]
    public async Task UnknownOrAmbiguousTargetsNeverTransmit()
    {
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        foreach (var device in new[]
        {
            Receiver with { Interfaces = [Pipe] }, Receiver with { Interfaces = [Pipe, Pipe, Tag] },
            Receiver with { Name = "Keyboard" }, Receiver with { Interfaces = [Pipe with { Interface = 0 }, Tag] },
            Receiver with { Interfaces = [Pipe with { Page = 1 }, Tag] },
            Receiver with { Interfaces = [Pipe with { OutputLength = 18 }, Tag] },
            Receiver with { Interfaces = [Pipe with { Pid = 0x1304 }, Tag with { Pid = 0x1304 }] },
            Receiver with { Interfaces = [Pipe with { Revision = 0x121 }, Tag with { Revision = 0x121 }] }
        })
        {
            Assert.False(adapter.Matches(device));
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(device, default)).Error);
        }
        Assert.Empty(bus.Calls);
    }

    [Fact]
    public void RequestsHaveOnlyLinkAndBatteryCommands()
    {
        Assert.Equal("080300000000000000000000000000004A", Convert.ToHexString(CompX.Request(StatusQuery.ReceiverLink).Payload));
        Assert.Equal("0804000000000000000000000000000049", Convert.ToHexString(CompX.Request(StatusQuery.Battery).Payload));
        Assert.Throws<DeviceException>(() => CompX.Request((StatusQuery)13));
    }

    [Theory]
    [InlineData(0, Failure.Disconnected)]
    [InlineData(3, Failure.InvalidReport)]
    public async Task DonglePresenceIsNotMousePresence(byte status, Failure expected)
    {
        var bus = new Bus(Frame(3, status));
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        var report = await adapter.ReadAsync(HidCatalog.Classify(Receiver), default);
        Assert.Equal(expected, report.Error);
        Assert.Empty(report.Cells);
        Assert.Equal([StatusQuery.ReceiverLink], bus.Calls);
    }

    [Theory]
    [InlineData(0, 1, Failure.None)]
    [InlineData(0, 0, Failure.Pending)]
    [InlineData(57, 1, Failure.None)]
    [InlineData(100, 0, Failure.None)]
    [InlineData(101, 0, Failure.InvalidReport)]
    [InlineData(50, 2, Failure.InvalidReport)]
    public async Task ChecksBothResponses(byte percent, byte charging, Failure expected)
    {
        var bus = new Bus(Frame(3, 1), Frame(4, percent, charging));
        await using var adapter = new HidBatteryAdapter(bus, TimeProvider.System);
        var report = await adapter.ReadAsync(HidCatalog.Classify(Receiver), default);
        Assert.Equal(expected, report.Error);
        Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], bus.Calls);
        if (expected == Failure.None) Assert.Equal(percent, Assert.Single(report.Cells).Percent);
        else Assert.Empty(report.Cells);
    }

    [Fact]
    public void RejectsCorruptionAndTruncation()
    {
        var data = Frame(4, 78, 1);
        for (var i = 0; i < data.Length; i++)
        {
            var broken = (byte[])data.Clone();
            broken[i] ^= 1;
            Assert.Equal(Failure.InvalidReport, CompX.Decode(broken, default).Error);
            Assert.Equal(Failure.InvalidReport, CompX.Decode(data.AsSpan(0, i), default).Error);
        }
    }

    [Theory]
    [InlineData(LinkState.Offline)]
    [InlineData(LinkState.Unknown)]
    public async Task DoesNotRefreshWindowsCacheWhenDisconnected(LinkState state)
    {
        var endpoint = new Endpoint(new("bt", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard, state, SystemPercent: 60);
        await using var adapter = new BluetoothAdapter(TimeProvider.System);
        Assert.Empty((await adapter.ReadAsync(endpoint, default)).Cells);
    }

    [Fact]
    public async Task TrueZeroIsNotUnknown()
    {
        var peer = new Endpoint(new("bt", LinkKind.Bluetooth), "耳机", DeviceKind.Headset, LinkState.Online, SystemPercent: 0);
        await using var adapter = new BluetoothAdapter(TimeProvider.System);
        var value = Assert.Single((await adapter.ReadAsync(peer, default)).Cells);
        Assert.Equal(0, value.Percent);
        Assert.Null(value.SampledAt);
    }
}
