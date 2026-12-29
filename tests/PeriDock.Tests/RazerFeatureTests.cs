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
        public bool ForeignCharge;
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
            if (!level && ForeignCharge) report[2]++;
            if (level) AfterLevel?.Invoke();
            return Task.FromResult<ReadOnlyMemory<byte>>(report);
        }
        public async Task<Observation> Read(ushort pid, BatterySessionHint? session = null,
            Clock? clock = null, CancellationToken token = default)
        {
            await using var adapter = new HidBatteryAdapter(this, clock ?? new Clock());
            try { return await adapter.ReadAsync(HidReplay.At(0x1532, pid) with { ReadSessionHint = session }, token); }
            finally { Assert.Equal(1, Closed); Assert.False(Lease.Claimed); }
        }
    }

    [Fact]
    public async Task EveryAutomaticProfileIsLimitedToOneLevelWithoutChargeOrSlotQueries()
    {
        var profiles = RazerStatus.Profiles().ToArray();
        Assert.Equal(25, profiles.Count(p => p.Link == LinkKind.Cable));
        Assert.Equal(33, profiles.Count(p => p.Link == LinkKind.Receiver));
        foreach (var p in profiles)
        {
            var device = HidCatalog.Classify(CatalogTests.ApprovedFixture(p));
            bool radio = p.Link == LinkKind.Receiver;
            Assert.True(device.AutoReadCandidate);
            Assert.Equal(radio ? AutomaticReadTrigger.Activity : AutomaticReadTrigger.Poll, device.AutomaticTrigger);
            var active = device with { AutomaticRead = true, RespondingToInput = radio };
            var bus = new Mailbox();
            await using var adapter = new HidBatteryAdapter(bus, new Clock());
            Assert.Equal(Capability.Percent, adapter.Capabilities(active));
            Assert.Equal(p.Capabilities, adapter.Capabilities(device));
            var level = Assert.Single((await adapter.ReadAsync(active, default)).Cells);
            Assert.Equal(61, level.Percent);
            Assert.Equal(ChargeState.Unknown, level.Charge);
            var request = Assert.Single(bus.Queries);
            Assert.Equal(0x80, request[8]);
            Assert.Equal(0x85, request[89]);
            Assert.DoesNotContain((byte)0x9f, request);
            Assert.Equal(1, bus.Closed);
            Assert.False(bus.Lease.Claimed);
            Assert.False(RazerStatus.ReviewedLayout(p with { Products = ["Receiver"] }));
            Assert.False(RazerStatus.ReviewedLayout(p with { Link = radio ? LinkKind.Cable : LinkKind.Receiver }));
        }
    }

    [Theory]
    [InlineData(0x00c1)]
    [InlineData(0x00e6)]
    [InlineData(0x00a8)]
    public async Task MissingFreshPointerOrInvalidatedLayoutNeverFallsBackToManual(int product)
    {
        var profile = RazerStatus.Profiles().Single(p => p.Pid == product);
        var active = HidCatalog.Classify(CatalogTests.ApprovedFixture(profile)) with
            { AutomaticRead = true, RespondingToInput = true };
        var ports = active.Interfaces!.ToArray();
        ports[0] = ports[0] with { UnnumberedFeature = false };
        foreach (var rejected in new[] { active with { RespondingToInput = false },
                     active with { Interfaces = ports }, active with { AutoReadCandidate = false },
                     active with { AutomaticTrigger = AutomaticReadTrigger.Poll } })
        {
            var bus = new Mailbox();
            await using var adapter = new HidBatteryAdapter(bus, new Clock());
            var result = await adapter.ReadAsync(rejected, default);
            Assert.Empty(result.Cells);
            Assert.Empty(bus.Queries);
            Assert.False(bus.Lease.Claimed);
        }
    }

    [Fact]
    public void BluetoothOrochiAndGenericDocksCannotUseTheUsbMailbox()
    {
        foreach (ushort pid in new ushort[] { 0x0095, 0x00a4, 0x00b3 })
        {
            Assert.DoesNotContain(RazerStatus.Profiles(), p => p.Pid == pid);
            Assert.Throws<DeviceException>(() => new RazerStatus.Request(pid, false));
        }
    }

    [Theory]
    [InlineData(0x00c0)]
    [InlineData(0x00c1)]
    public async Task UnsupportedChargingIsBoundToOneLivePortAndDoesNotCacheTheLevel(int product)
    {
        var session = new BatterySessionHint();
        var clock = new Clock();
        var first = new Mailbox { OptionalStatus = 5 };
        var level = Assert.Single((await first.Read((ushort)product, session: session, clock: clock)).Cells);
        Assert.Equal(2, first.Queries.Count);
        Assert.Equal(ChargeState.Unknown, level.Charge);
        clock.AdjustClock(90);
        clock.Advance(14);
        var next = new Mailbox { Level = 255 };
        var changed = Assert.Single((await next.Read((ushort)product, session: session, clock: clock)).Cells);
        Assert.Equal(100, changed.Percent);
        Assert.Equal(ChargeState.Unknown, changed.Charge);
        Assert.Equal(0x80, Assert.Single(next.Queries)[8]);
        clock.Advance();
        var retry = new Mailbox();
        Assert.Equal(ChargeState.Charging,
            Assert.Single((await retry.Read((ushort)product, session: session, clock: clock)).Cells).Charge);
        Assert.Equal(2, retry.Queries.Count);
    }

    [Fact]
    public async Task UnrelatedChargeErrorCannotDisableAGetterOrCrossSessions()
    {
        var session = new BatterySessionHint();
        var corrupt = new Mailbox { OptionalStatus = 5, ForeignCharge = true };
        Assert.Equal(Failure.InvalidReport, (await corrupt.Read(0x00c1, session: session)).Error);
        var afterError = new Mailbox { OptionalStatus = 5 };
        await afterError.Read(0x00c1, session: session);
        Assert.Equal(2, afterError.Queries.Count);
        var newSession = new Mailbox();
        await newSession.Read(0x00c1, session: new());
        Assert.Equal(2, newSession.Queries.Count);
        var other = new Mailbox();
        await other.Read(0x00c0, session: session);
        Assert.Equal(2, other.Queries.Count);
    }

    [Fact]
    public async Task RadioLossClearsOptionalGetterHint()
    {
        var session = new BatterySessionHint();
        await new Mailbox { OptionalStatus = 5 }.Read(0x00c1, session: session);
        var asleep = new Mailbox { PrimaryStatus = 4 };
        Assert.Equal(Failure.Disconnected, (await asleep.Read(0x00c1, session: session)).Error);
        Assert.Single(asleep.Queries);
        var awake = new Mailbox();
        await awake.Read(0x00c1, session: session);
        Assert.Equal(2, awake.Queries.Count);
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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => io.Read(0x00c1, token: cancel.Token));
        Assert.Single(io.Queries);
    }
}
