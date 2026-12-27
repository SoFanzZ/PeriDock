using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class RazerFeatureTests
{
    private sealed class Mailbox : IStatusTransport, IRazerTransport, IRazerMailbox
    {
        public HidReplay Lease { get; } = new();
        public List<byte[]> Queries { get; } = [];
        public int Closed;
        public byte Level = 156;
        public byte Charge = 1;
        public byte PrimaryStatus = 2;
        public byte OptionalStatus = 2;
        public Action? AfterLevel;
        public IDisposable Claim(Endpoint endpoint) => Lease.Claim(endpoint);
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token) =>
            throw new InvalidOperationException("No input or generic output access");
        public IRazerMailbox OpenRazer(Endpoint device) => this;
        public void Dispose() => Closed++;

        public Task<ReadOnlyMemory<byte>> ReadAsync(RazerStatus.Request request, CancellationToken token)
        {
            Assert.True(Lease.Claimed && Closed == 0);
            byte[] report = request.Create();
            Queries.Add(report.ToArray());
            bool level = report[8] == 0x80;
            report[1] = level ? PrimaryStatus : OptionalStatus;
            report[10] = level ? Level : Charge;
            report[89] ^= report[10];
            if (level) AfterLevel?.Invoke();
            return Task.FromResult<ReadOnlyMemory<byte>>(report);
        }
        public async Task<Observation> Read(ushort pid, CancellationToken token = default)
        {
            await using var adapter = new HidBatteryAdapter(this, new Clock());
            try { return await adapter.ReadAsync(HidReplay.At(0x1532, pid), token); }
            finally { Assert.Equal(1, Closed); Assert.False(Lease.Claimed); }
        }
    }

    [Fact]
    public async Task EveryEligibleModelUsesOnlyItsNarrowMailboxAndSupportedGetters()
    {
        var profiles = HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RazerFeature).ToArray();
        Assert.NotEmpty(profiles);
        foreach (var profile in profiles)
        {
            var device = HidReplay.At(profile.Vid, profile.Pid);
            var target = HidCatalog.Match(device)!;
            Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Battery));
            Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
            var port = target.Collection;
            Assert.Equal(91, port.FeatureLength);
            Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { FeatureLength = 90 }] }));
            Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { Interface = 1 }] }));
            Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { OutputLength = 64 }] }));
            var transport = new Mailbox();
            var reading = Assert.Single((await transport.Read(profile.Pid)).Cells);
            Assert.Equal(61, reading.Percent);
            Assert.All(transport.Queries, p =>
            {
                Assert.Equal(91, p.Length);
                Assert.Equal(0, p[0]);
                Assert.Equal(7, p[7]);
                Assert.True(p[8] is 0x80 or 0x84);
                Assert.False(p.AsSpan(9, 80).ContainsAnyExcept((byte)0));
            });
            Assert.Equal(0x80, transport.Queries[0][8]);
            Assert.Equal(0x85, transport.Queries[0][89]);
            if (profile.Capabilities.HasFlag(Capability.Charging))
            {
                Assert.Equal(2, transport.Queries.Count);
                Assert.Equal(0x84, transport.Queries[1][8]);
                Assert.Equal(0x81, transport.Queries[1][89]);
                Assert.Equal(ChargeState.Charging, reading.Charge);
            }
            else
            {
                Assert.Single(transport.Queries);
                Assert.Throws<DeviceException>(() => new RazerStatus.Request(profile.Pid, true));
                Assert.Equal(ChargeState.Unknown, reading.Charge);
            }
        }
    }

    [Fact]
    public void TransactionResponseAndIntegrityAreCheckedBeforeUsingTheValue()
    {
        var q = new RazerStatus.Request(0x00df, false);
        Assert.Equal(60, q.DelayMs);
        Assert.Equal(400, new RazerStatus.Request(0x0094, false).DelayMs);
        Assert.Equal(0xff, new RazerStatus.Request(0x007b, false).Create()[2]);
        Assert.Equal(0x3f, new RazerStatus.Request(0x007c, false).Create()[2]);
        var report = q.Create();
        Assert.Throws<DeviceException>(() => q.Extract(report));
        report[1] = 2;
        report[10] = 0x9c;
        report[89] = 0x19;
        Assert.Equal(156, q.Extract(report));
        for (int i = 0; i < report.Length; i++)
        {
            var changed = report.ToArray();
            changed[i] ^= 1;
            Assert.Throws<DeviceException>(() => q.Extract(changed));
        }
        Assert.Throws<DeviceException>(() => q.Extract(report.AsSpan(0, 90)));
        Assert.Throws<DeviceException>(() => new RazerStatus.Request(0x00df, true).Extract(report));
        Assert.Throws<DeviceException>(() => new RazerStatus.Request(0xffee, false));
    }

    [Theory]
    [InlineData(1, Failure.Busy)]
    [InlineData(4, Failure.Disconnected)]
    [InlineData(5, Failure.Unsupported)]
    [InlineData(3, Failure.InvalidReport)]
    public async Task ErrorNeverRunsTheChargeGetterOrPublishesStaleBytes(int status, Failure error)
    {
        var io = new Mailbox { PrimaryStatus = (byte)status };
        var report = await io.Read(0x00c1);
        Assert.Equal(error, report.Error);
        Assert.Empty(report.Cells);
        Assert.Single(io.Queries);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(55, 22)]
    [InlineData(254, 99)]
    [InlineData(255, 100)]
    public async Task LevelScalingAndUnknownChargingStayIndependent(int raw, int expected)
    {
        var report = await new Mailbox { Level = (byte)raw, OptionalStatus = 5 }.Read(0x00a6);
        var value = Assert.Single(report.Cells);
        Assert.Equal(expected, value.Percent);
        Assert.Equal(ChargeState.Unknown, value.Charge);
        var nonBoolean = await new Mailbox { Level = (byte)raw, Charge = 2 }.Read(0x00a6);
        Assert.Equal(ChargeState.Unknown, Assert.Single(nonBoolean.Cells).Charge);
    }

    [Fact]
    public async Task CancellationAndZeroPlaceholdersCannotContinueToTheSecondCommand()
    {
        var empty = new Mailbox { Level = 0 };
        Assert.Equal(Failure.Pending, (await empty.Read(0x00c1)).Error);
        Assert.Single(empty.Queries);
        using var cancel = new CancellationTokenSource();
        var io = new Mailbox { AfterLevel = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => io.Read(0x00c1, cancel.Token));
        Assert.Single(io.Queries);
    }
}
