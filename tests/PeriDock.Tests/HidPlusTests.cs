using System.Buffers.Binary;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HidPlusTests
{
    // Synthetic state machine, no physical device access or captured unique identifiers.
    private sealed class Script : IStatusTransport, IHidPlusTransport, IHidPlusSession
    {
        internal readonly HidReplay Lease = new();
        internal List<byte[]> Packets { get; } = [];
        internal List<ushort> Searches { get; } = [];
        internal Dictionary<ushort, byte> Map { get; } = new() { [3] = 1, [5] = 2, [0x1004] = 3 };
        internal bool Opened, Closed;
        internal byte Unit = 42;
        internal bool ChangeOwner;
        internal bool StallInfo;
        internal byte ReceiverCapacity = 1;
        internal byte PairedKind = 2;
        internal byte ReportedType = 3;
        internal readonly Clock Clock = new();
        internal bool Percent = true;
        internal byte Levels = 15;
        internal byte[] Status = [53, 4, 1];
        internal Action<byte[]>? Mutate;
        private int identities;

        public IDisposable Claim(Endpoint endpoint) => Lease.Claim(endpoint);
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token) =>
            throw new InvalidOperationException();
        public IHidPlusSession OpenHidPlus(Endpoint endpoint) { Opened = true; return this; }
        public Task<ReadOnlyMemory<byte>> ExchangeAsync(HidPlus.Request request, CancellationToken token)
        {
            Assert.True(Lease.Claimed && !Closed);
            var p = request.Data.ToArray();
            Packets.Add(p);
            var data = new byte[20];
            p.AsSpan(0, 4).CopyTo(data);
            data[0] = 0x11;
            if (request.IsReceiverCheck)
            {
                data[4] = p[4];
                if (p[4] == 3) data[10] = ReceiverCapacity;
                else { data[7] = 0x42; data[8] = 5; data[11] = PairedKind; }
            }
            else if (request.IsPing) { data[4] = 4; data[6] = p[6]; }
            else if (p[2] == 0)
            {
                var id = BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(4));
                Searches.Add(id);
                data[4] = Map.GetValueOrDefault(id);
            }
            else if (p[2] == 1)
            {
                if (StallInfo) return WaitForCancellation(token);
                data[4] = 1;
                data[5] = ChangeOwner && identities++ > 0 ? (byte)99 : Unit;
                data[11] = 3;
            }
            else if (p[2] == 2) data[4] = ReportedType;
            else if (p[2] == 3 && p[3] < 16 || p[2] == 4 && p[3] >= 16)
            {
                data[4] = Levels;
                data[5] = Percent ? (byte)2 : (byte)0;
            }
            else Status.CopyTo(data, 4);
            Mutate?.Invoke(data);
            return Task.FromResult<ReadOnlyMemory<byte>>(data);
        }
        private static async Task<ReadOnlyMemory<byte>> WaitForCancellation(CancellationToken token)
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }
        public ValueTask DisposeAsync() { Closed = true; return ValueTask.CompletedTask; }
        internal async Task<Observation> Run(Endpoint endpoint, CancellationToken token = default)
        {
            await using var adapter = new HidBatteryAdapter(this, Clock);
            try { return await adapter.ReadAsync(endpoint, token); }
            finally { Assert.True(Closed == Opened && !Lease.Claimed); }
        }
    }

    private static Endpoint Bolt(int slot) => HidReplay.At(0x046d, 0xc548) with
        { Key = new("bus", LinkKind.Receiver, slot) };

    private static Endpoint Automatic(ushort pid)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x046d && p.Pid == pid);
        return HidCatalog.Classify(CatalogTests.ApprovedFixture(profile)) with
            { AutomaticRead = true, RespondingToInput = profile.Link == LinkKind.Receiver };
    }

    [Fact]
    public async Task AutomaticReadsAreRestrictedToReviewedLinksAndBothReportIds()
    {
        var approved = HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.HidPlus && p.AutoReadCandidate).ToArray();
        Assert.Equal(13, approved.Count(p => p.Link == LinkKind.Cable));
        Assert.Equal(10, approved.Count(p => p.Link == LinkKind.Receiver));
        foreach (var p in approved)
        {
            var device = Automatic(p.Pid);
            Assert.True(device.AutoReadCandidate);
            Assert.False((p with { Products = ["Generic"] }).AutoReadCandidate);
            Assert.False((p with { Pid = 0x8888 }).AutoReadCandidate);
            Assert.False((p with { Slots = 2 }).AutoReadCandidate);
            Assert.False((p with { Companion = null }).AutoReadCandidate);
            var first = new Script();
            var result = await first.Run(device);
            Assert.Equal(53, Assert.Single(result.Cells).Percent);
            if (p.Link == LinkKind.Cable)
            {
                Assert.All(first.Packets, packet =>
                {
                    Assert.Equal(20, packet.Length);
                    Assert.Equal(0xff, packet[1]);
                    Assert.NotEqual(0x83, packet[2]);
                });
            }
            else
            {
                Assert.Equal(AutomaticReadTrigger.Activity, device.AutomaticTrigger);
                Assert.Equal(DeviceKind.Mouse, result.ReportedKind);
                Assert.NotNull(result.BindingToken);
                Assert.NotNull(result.PhysicalIdentity);
                int checks = p.Pid == 0xc54f ? 0 : 2;
                if (checks == 2)
                {
                    Assert.Equal(new byte[] { 0x10, 0xff, 0x83, 0xb5, 3, 0, 0 }, first.Packets[0]);
                    Assert.Equal(new byte[] { 0x10, 0xff, 0x83, 0xb5, 0x20, 0, 0 }, first.Packets[1]);
                }
                Assert.Equal(9 + checks, first.Packets.Count);
                Assert.All(first.Packets.Skip(checks), packet => Assert.Equal(1, packet[1]));
                var idle = new Script();
                Assert.Empty((await idle.Run(device with { RespondingToInput = false })).Cells);
                Assert.False(idle.Opened);
                Assert.Empty(idle.Packets);
            }
            foreach (var index in new[] { 0, 1 })
            {
                var ports = device.Interfaces!.ToArray();
                ports[index] = ports[index] with { DedicatedReport = null };
                var invalid = new Script();
                var skipped = await invalid.Run(device with { Interfaces = ports });
                Assert.Empty(skipped.Cells);
                Assert.False(invalid.Opened);
                Assert.Empty(invalid.Packets);
            }
        }
    }

    [Fact]
    public async Task MultipleSlotsWrongChildAndAmbiguousDescriptorsNeverGainPermission()
    {
        var multi = new Script();
        Assert.Empty((await multi.Run(Bolt(1) with
            { AutomaticRead = true, AutoReadCandidate = true, RespondingToInput = true })).Cells);
        Assert.False(multi.Opened);
        Assert.Empty(multi.Packets);
        var exact = Automatic(0xc54f);
        var missing = new Script();
        Assert.Empty((await missing.Run(exact with { Interfaces = exact.Interfaces!.Take(4).ToArray() })).Cells);
        Assert.False(missing.Opened);
        Assert.Empty(missing.Packets);
        var mismatch = new Script();
        Assert.Empty((await mismatch.Run(exact with { Key = new("usb", LinkKind.Receiver, 2) })).Cells);
        Assert.Empty(mismatch.Packets);
        var old = new Script();
        var original = await old.Run(exact);
        var assigned = exact with { Key = exact.Key with { Child = original.BindingToken } };
        var denied = new Script { Unit = 45 };
        var rejected = await denied.Run(assigned);
        Assert.Equal(Failure.InvalidReport, rejected.Error);
        Assert.Empty(rejected.Cells);
        Assert.Null(rejected.BindingToken);
        Assert.Equal([3], denied.Searches.Select(i => (int)i));
        var replacement = new Script { Unit = 45 };
        var changed = await replacement.Run(assigned with { AutomaticRead = false, RespondingToInput = false });
        Assert.NotNull(changed.BindingToken);
        Assert.NotEqual(original.BindingToken, changed.BindingToken);
        Assert.NotEqual(original.PhysicalIdentity, changed.PhysicalIdentity);
    }

    [Theory]
    [InlineData(0, 2, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(6, 2, 1)]
    [InlineData(1, 1, 2)]
    [InlineData(1, 0xff, 2)]
    public async Task GenericRadioStopsAtTheReceiverIfItCannotProveASingleMouse(int capacity, int kind, int count)
    {
        var script = new Script { ReceiverCapacity = (byte)capacity, PairedKind = (byte)kind };
        Assert.Equal(Failure.Unsupported, (await script.Run(Automatic(0xc547))).Error);
        Assert.Equal(count, script.Packets.Count);
        Assert.All(script.Packets, p => Assert.Equal(0xff, p[1]));
        Assert.Empty(script.Searches);
    }

    [Fact]
    public async Task ReceiverGuardRejectsMissingPairingDataDelayedActivityAndNonmatchingReplies()
    {
        var device = Automatic(0xc539);
        var empty = new Script { Mutate = p => { if (p[4] == 0x20) p[7] = p[8] = 0; } };
        Assert.Equal(Failure.Unsupported, (await empty.Run(device)).Error);
        Assert.Equal(2, empty.Packets.Count);
        var stale = new Script();
        stale.Mutate = p => { if (p[4] == 0x20) stale.Clock.AdvanceSeconds(1); };
        Assert.Equal(Failure.Timeout, (await stale.Run(device)).Error);
        Assert.Equal(2, stale.Packets.Count);
        var unrelated = new Script { Mutate = p => p[4]++ };
        Assert.Equal(Failure.InvalidReport, (await unrelated.Run(device)).Error);
        Assert.Single(unrelated.Packets);
        var unsupported = new Script { Mutate = p => { p[2] = 0x8f; p[3] = 0x83; p[4] = 0xb5; p[5] = 2; } };
        Assert.Equal(Failure.Unsupported, (await unsupported.Run(device)).Error);
        Assert.Single(unsupported.Packets);
    }

    [Theory]
    [InlineData(0xc539)]
    [InlineData(0xc54f)]
    public async Task ActivityCannotReplaceDeviceIdentityAndMouseTypeChecks(int pid)
    {
        var d = Automatic((ushort)pid);
        var absent = new Script { Unit = 0 };
        Assert.Empty((await absent.Run(d)).Cells);
        Assert.Equal([3], absent.Searches.Select(i => (int)i));
        var keyboard = new Script { ReportedType = 0 };
        Assert.Empty((await keyboard.Run(d)).Cells);
        Assert.Equal([3, 5], keyboard.Searches.Select(i => (int)i));
        var unknown = new Script();
        unknown.Map.Remove(5);
        Assert.Empty((await unknown.Run(d)).Cells);
        Assert.Equal([3, 5], unknown.Searches.Select(i => (int)i));
        var changed = await new Script { ChangeOwner = true }.Run(d);
        Assert.Equal(Failure.Disconnected, changed.Error);
        Assert.Empty(changed.Cells);
        Assert.Null(changed.BindingToken);
        Assert.Null(changed.PhysicalIdentity);
    }

    private static Script VoltageOnly(byte index = 5)
    {
        var script = new Script { Status = [0x0f, 0xa0, 0x81] };
        script.Map.Remove(HidPlus.Unified);
        script.Map[HidPlus.Voltage] = index;
        return script;
    }

    [Fact]
    public async Task SessionRemembersOnlyTheFeatureNameAndAlwaysDiscoversItsLiveIndex()
    {
        var cable = HidReplay.At(0x046d, 0xc09b) with { ReadSessionHint = new(), SkipPhysicalIdentityProbe = true };
        var first = VoltageOnly();
        Assert.Equal(4m, Assert.Single((await first.Run(cable)).Cells).Volts);
        Assert.Equal([0x1004, 0x1000, 0x1001], first.Searches.Select(i => (int)i));
        var next = VoltageOnly(6);
        next.Status = [0x0e, 0x74, 0];
        Assert.Equal(3.7m, Assert.Single((await next.Run(cable)).Cells).Volts);
        Assert.Equal([0x1001], next.Searches.Select(i => (int)i));
        Assert.Equal([0, 0, 6], next.Packets.Select(p => (int)p[2]));

        var missing = new Script();
        Assert.Equal(Failure.Unavailable, (await missing.Run(cable)).Error);
        Assert.Equal([0x1001], missing.Searches.Select(i => (int)i));
        Assert.All(missing.Packets, p => Assert.Equal(0, p[2]));
        var reset = new Script();
        Assert.Equal(53, Assert.Single((await reset.Run(cable)).Cells).Percent);
        Assert.Equal([0x1004], reset.Searches.Select(i => (int)i));
    }

    [Fact]
    public async Task CapabilityHintsNeverSkipFreshPrecisionChecksOrOutliveATimeout()
    {
        var cable = HidReplay.At(0x046d, 0xc343) with { ReadSessionHint = new(), SkipPhysicalIdentityProbe = true };
        static Script Standard()
        {
            var s = new Script();
            s.Map.Remove(HidPlus.Unified);
            s.Map[HidPlus.Standard] = 4;
            return s;
        }
        Assert.Equal(53, Assert.Single((await Standard().Run(cable)).Cells).Percent);
        var next = Standard();
        next.Levels = 4;
        var tier = Assert.Single((await next.Run(cable)).Cells);
        Assert.Null(tier.Percent);
        Assert.Equal(BatteryTier.Medium, tier.Tier);
        Assert.Equal([0x1000], next.Searches.Select(i => (int)i));
        var timeout = Standard();
        timeout.Mutate = p => { if (p[2] == 4) throw new DeviceException(Failure.Timeout); };
        Assert.Equal(Failure.Timeout, (await timeout.Run(cable)).Error);
        Assert.Equal(3, timeout.Packets.Count);
        var retry = Standard();
        await retry.Run(cable);
        Assert.Equal([0x1004, 0x1000], retry.Searches.Select(i => (int)i));
    }

    [Fact]
    public async Task SingleSlotOptimizationChecksBothIdentitiesAndCannotFollowAReplacement()
    {
        var device = HidReplay.At(0x046d, 0xc539) with { ReadSessionHint = new() };
        var token = (await VoltageOnly().Run(device)).BindingToken;
        Assert.NotNull(token);
        var known = device with { Key = device.Key with { Child = token } };
        var repeat = VoltageOnly();
        await repeat.Run(known);
        Assert.Equal([3, 5, 0x1001], repeat.Searches.Select(i => (int)i));
        Assert.Equal(2, repeat.Packets.Count(p => p[2] == 1));
        var different = VoltageOnly();
        different.Unit++;
        var changed = await different.Run(known);
        Assert.NotEqual(token, changed.BindingToken);
        Assert.Equal([3, 5, 0x1004, 0x1000, 0x1001], different.Searches.Select(i => (int)i));

        var shared = Bolt(1) with { ReadSessionHint = new() };
        var first = await VoltageOnly().Run(shared);
        var slot = VoltageOnly();
        await slot.Run(shared with { Key = shared.Key with { Child = first.BindingToken } });
        Assert.Equal([3, 5, 0x1004, 0x1000, 0x1001], slot.Searches.Select(i => (int)i));
    }

    [Fact]
    public async Task SlotCountCannotBeAlteredToChangeTheSessionScope()
    {
        var script = new Script();
        Assert.Equal(Failure.Unsupported, (await script.Run(Bolt(1) with { ReceiverSlots = 1 })).Error);
        Assert.Empty(script.Packets);
    }

    [Theory]
    [InlineData(0xc548, 20, 6)]
    [InlineData(0xc52b, 7, 3)]
    [InlineData(0xc54d, 20, 1)]
    [InlineData(0xc534, 7, 2)]
    [InlineData(0xc54f, 20, 1)]
    public async Task ExactSelectedAddressUsesOnlyReadGettersAndTwoIdentityChecks(int id, int size, int slot)
    {
        var script = new Script();
        var endpoint = HidReplay.At(0x046d, (ushort)id) with { Key = new("bus", LinkKind.Receiver, slot) };
        var result = await script.Run(endpoint);
        Assert.Equal(Failure.None, result.Error);
        Assert.Equal(DeviceKind.Mouse, result.ReportedKind);
        var cell = Assert.Single(result.Cells);
        Assert.Equal(53, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal("41FFADF64796ACEC087D8400679CC7F4", result.BindingToken);
        Assert.Equal("5A2A5BB137AD03D020E793722D29356E", result.PhysicalIdentity);
        Assert.Equal([3, 5, 0x1004], script.Searches.Select(i => (int)i));
        Assert.Equal(["0:1","0:0","1:0","0:0","2:2","0:0","3:0","3:1","1:0"],
            script.Packets.Select(p => $"{p[2]}:{p[3] >> 4}"));
        Assert.All(script.Packets, p =>
        {
            Assert.Equal(size, p.Length);
            Assert.Equal(slot, p[1]);
            Assert.NotEqual(0, p[3] & 15);
            Assert.False(p.AsSpan(7).ContainsAnyExcept((byte)0));
        });
    }

    [Theory]
    [InlineData(0xc09b)]
    [InlineData(0xc091)]
    [InlineData(0xc0a4)]
    [InlineData(0xc0a9)]
    [InlineData(0xc343)]
    [InlineData(0xc352)]
    public async Task WiredChecksAdvertisedLocalIdentityOnlyAfterBatteryAndOnlyOnFirstRead(int pid)
    {
        var script = new Script();
        script.Map.Remove(0x1004);
        script.Map[0x1000] = 4;
        var endpoint = HidReplay.At(0x046d, (ushort)pid);
        var result = await script.Run(endpoint);
        Assert.Null(result.BindingToken);
        Assert.Equal("5A2A5BB137AD03D020E793722D29356E", result.PhysicalIdentity);
        Assert.Equal(53, Assert.Single(result.Cells).Percent);
        Assert.Equal([0x1004, 0x1000, 3], script.Searches.Select(i => (int)i));
        Assert.Equal([0, 0, 0, 4, 4, 0, 1], script.Packets.Select(p => (int)p[2]));
        Assert.All(script.Packets, p => Assert.Equal(255, p[1]));

        var next = new Script();
        var refreshed = await next.Run(endpoint with { SkipPhysicalIdentityProbe = true });
        Assert.Null(refreshed.PhysicalIdentity);
        Assert.Equal(53, Assert.Single(refreshed.Cells).Percent);
        Assert.Equal([0x1004], next.Searches.Select(i => (int)i));
    }

    [Fact]
    public async Task UnitAndModelMatchAcrossTransportsButSlotOwnershipStaysBusScoped()
    {
        var first = await new Script().Run(Bolt(1));
        var other = await new Script().Run(Bolt(3) with
            { Key = new("anotherBus", LinkKind.Receiver, 3), SkipPhysicalIdentityProbe = true });
        var cable = HidReplay.At(0x046d, 0xc09b);
        var direct = await new Script { Mutate = p => { if (p[2] == 1) p[10] = 2; } }.Run(cable);
        Assert.NotNull(first.PhysicalIdentity);
        Assert.Equal(first.PhysicalIdentity, other.PhysicalIdentity);
        Assert.Equal(first.PhysicalIdentity, direct.PhysicalIdentity);
        Assert.NotEqual(first.BindingToken, other.BindingToken);
        Assert.NotEqual(first.PhysicalIdentity, first.BindingToken);
        foreach (var offset in new[] { 8, 16 })
        {
            var different = await new Script { Mutate = p => { if (p[2] == 1) p[offset]++; } }.Run(cable);
            Assert.NotNull(different.PhysicalIdentity);
            Assert.NotEqual(first.PhysicalIdentity, different.PhysicalIdentity);
        }
    }

    [Theory]
    [InlineData(4, 1, 0)]
    [InlineData(4, 1, 255)]
    [InlineData(5, 4, 0)]
    [InlineData(5, 4, 255)]
    [InlineData(11, 6, 0)]
    [InlineData(11, 6, 255)]
    public async Task InvalidHardwareIdentityIsNeverUsedForBinding(int offset, int length, int value)
    {
        Script Invalid() => new() { Mutate = p => { if (p[2] == 1) p.AsSpan(offset, length).Fill((byte)value); } };
        var cable = await Invalid().Run(HidReplay.At(0x046d, 0xc09b));
        Assert.Equal(53, Assert.Single(cable.Cells).Percent);
        Assert.Null(cable.PhysicalIdentity);
        var receiver = await Invalid().Run(Bolt(2));
        Assert.Equal(Failure.Unavailable, receiver.Error);
        Assert.Null(receiver.BindingToken);
        Assert.Null(receiver.PhysicalIdentity);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(128)]
    public async Task MissingAliasedOrOutOfRangeFeatureCannotTriggerAnotherGetter(int index)
    {
        var script = new Script();
        script.Map[3] = (byte)index;
        var report = await script.Run(HidReplay.At(0x046d, 0xc09b));
        Assert.Equal(53, Assert.Single(report.Cells).Percent);
        Assert.Null(report.PhysicalIdentity);
        Assert.Equal([0, 0, 3, 3, 0], script.Packets.Select(p => (int)p[2]));
    }

    [Theory]
    [InlineData(Failure.Timeout)]
    [InlineData(Failure.Unsupported)]
    [InlineData(Failure.Busy)]
    [InlineData(Failure.InvalidReport)]
    [InlineData(Failure.Disconnected)]
    [InlineData(Failure.PreviewDisabled)]
    public async Task OptionalWiredIdentityCannotHideBatteryOrMaskDeviceRemoval(Failure failure)
    {
        var script = new Script { Mutate = p => { if (p[2] == 1) throw new DeviceException(failure); } };
        var report = await script.Run(HidReplay.At(0x046d, 0xc09b));
        Assert.Null(report.PhysicalIdentity);
        if (failure is Failure.Disconnected or Failure.PreviewDisabled)
        {
            Assert.Equal(failure, report.Error);
            Assert.Empty(report.Cells);
        }
        else
        {
            Assert.Equal(Failure.None, report.Error);
            Assert.Equal(53, Assert.Single(report.Cells).Percent);
        }
    }

    [Fact]
    public async Task SlowIdentityUsesItsOwnDeadlineAndReleasesTheSession()
    {
        using var session = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var script = new Script { StallInfo = true };
        var report = await script.Run(HidReplay.At(0x046d, 0xc09b), session.Token);
        Assert.False(session.IsCancellationRequested);
        Assert.Equal(53, Assert.Single(report.Cells).Percent);
        Assert.Null(report.PhysicalIdentity);
        Assert.Equal([0, 0, 3, 3, 0, 1], script.Packets.Select(p => (int)p[2]));
    }

    [Fact]
    public async Task OptionalWiredIdentityHonorsCancellationAndNeverRunsAfterBadBattery()
    {
        var cable = HidReplay.At(0x046d, 0xc09b);
        using var stop = new CancellationTokenSource();
        var cancelled = new Script { Mutate = p => { if (p[2] == 1) stop.Cancel(); } };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Run(cable, stop.Token));
        var bad = new Script { Status = [101, 4, 1] };
        Assert.Equal(Failure.InvalidReport, (await bad.Run(cable)).Error);
        Assert.DoesNotContain((ushort)3, bad.Searches);
    }

    [Theory]
    [InlineData(0x0aaa, 1, ChargeState.Discharging)]
    [InlineData(0x0aba, 3, ChargeState.Charging)]
    [InlineData(0x0aba, 7, ChargeState.Full)]
    [InlineData(0x0afe, 3, ChargeState.Charging)]
    public async Task HeadsetUsesLongLocalReportsAndKeepsOnlyTheVoltage(int pid, int flags, ChargeState charge)
    {
        var script = new Script { Status = [0x0f, 0xa0, (byte)flags] };
        script.Map.Remove(0x1004);
        script.Map[0x1f20] = 5;
        var endpoint = HidReplay.At(0x046d, (ushort)pid);
        var result = await script.Run(endpoint);
        Assert.Equal(DeviceKind.Headset, endpoint.Kind);
        Assert.Equal(0, endpoint.ReceiverSlots);
        Assert.Null(result.BindingToken);
        Assert.Null(result.PhysicalIdentity);
        var cell = Assert.Single(result.Cells);
        Assert.Null(cell.Percent);
        Assert.Equal(4m, cell.Volts);
        Assert.Equal(charge, cell.Charge);
        Assert.Equal([0x1004, 0x1000, 0x1001, 0x1f20], script.Searches.Select(i => (int)i));
        Assert.All(script.Packets, p => { Assert.Equal(20, p.Length); Assert.Equal(255, p[1]); });
        var wrong = new Script();
        Assert.Equal(Failure.Unsupported, (await wrong.Run(endpoint with
            { Key = new("bus", LinkKind.Receiver, 2) })).Error);
        Assert.Empty(wrong.Packets);
    }

    [Fact]
    public async Task AdcStatusRequiresKnownFlagsAndAnAudioProfile()
    {
        Assert.Equal(Failure.Disconnected, HidPlus.Decode(HidPlus.Adc, [15, 160, 0], true, DateTimeOffset.Now).Error);
        Assert.Equal(Failure.InvalidReport, HidPlus.Decode(HidPlus.Adc, [15, 160, 2], true, DateTimeOffset.Now).Error);
        var script = new Script();
        script.Map.Remove(0x1004);
        script.Map[HidPlus.Adc] = 5;
        Assert.Empty((await script.Run(Bolt(1))).Cells);
        Assert.DoesNotContain(HidPlus.Adc, script.Searches);
    }

    [Fact]
    public async Task ProX2UsesDedicatedAudioStatusAndRejectsUnrelatedResponses()
    {
        var endpoint = HidReplay.At(0x046d, 0x0af7);
        var frame = new byte[64];
        frame[0] = 0x51;
        frame[1] = 11;
        frame[3] = 3;
        frame[4] = 0x10;
        frame[6] = 6;
        frame[8] = 4;
        frame[9] = 0x0a;
        frame[10] = 73;
        frame[12] = 2;
        var io = new HidReplay(frame);
        var cell = Assert.Single((await io.ReadAsync(endpoint)).Cells);
        Assert.Equal(73, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Single(io.Queries);
        frame[10] = 0;
        Assert.Equal(Failure.Pending, (await new HidReplay(frame).ReadAsync(endpoint)).Error);
        frame[10] = 101;
        Assert.Empty((await new HidReplay(frame).ReadAsync(endpoint)).Cells);
        frame[10] = 88;
        frame[8] = 3;
        Assert.Empty((await new HidReplay(frame).ReadAsync(endpoint)).Cells);
    }

    [Fact]
    public async Task VoltageAndTierDoNotInventAPercent()
    {
        var script = new Script { Status = [0x0f, 0xa0, 0x81] };
        script.Map.Remove(0x1004);
        script.Map[0x1001] = 5;
        var volts = Assert.Single((await script.Run(Bolt(1))).Cells);
        Assert.Null(volts.Percent);
        Assert.Equal(4m, volts.Volts);
        Assert.Equal(ChargeState.Full, volts.Charge);
        var tier = Assert.Single((await new Script { Percent = false }.Run(Bolt(3))).Cells);
        Assert.Equal(BatteryTier.High, tier.Tier);
        Assert.Null(tier.Percent);
    }

    [Theory]
    [InlineData(4, true, 10, BatteryTier.Low)]
    [InlineData(4, true, 30, BatteryTier.Medium)]
    [InlineData(9, true, 80, BatteryTier.Medium)]
    [InlineData(100, false, 90, BatteryTier.High)]
    [InlineData(10, true, 75, null)]
    public async Task StandardChecksPrecisionBeforeDisplayingANumber(int levels, bool mileage, int value, BatteryTier? tier)
    {
        var script = new Script { Levels = (byte)levels, Percent = mileage, Status = [(byte)value, 5, 0] };
        script.Map.Remove(HidPlus.Unified);
        script.Map[HidPlus.Standard] = 4;
        var cell = Assert.Single((await script.Run(Bolt(2))).Cells);
        Assert.Equal(tier, cell.Tier);
        Assert.Equal(tier.HasValue ? (int?)null : value, cell.Percent);
        Assert.Equal([1, 0], script.Packets.Where(p => p[2] == 4).Select(p => p[3] >> 4));
        Assert.All(script.Packets, p => Assert.Equal(2, p[1]));
    }

    [Fact]
    public async Task RejectsUnsupportedLevelsAndUnknownStatesWithoutFallback()
    {
        var script = new Script { Levels = 3, Percent = false };
        Assert.Equal(Failure.InvalidReport, (await script.Run(Bolt(2))).Error);
        Assert.DoesNotContain(HidPlus.Standard, script.Searches);
        Assert.Throws<DeviceException>(() => HidPlus.Request.Get(20, 1, 4, HidPlus.Voltage, true));
        Assert.Equal(Failure.InvalidReport, HidPlus.Decode(HidPlus.Standard, [85, 50, 6], true, DateTimeOffset.Now).Error);
        Assert.Equal(Failure.InvalidReport, HidPlus.Decode(HidPlus.Unified, [85, 4, 4], true, DateTimeOffset.Now).Error);
    }

    [Theory]
    [InlineData(0x1000, 4)]
    [InlineData(0x1004, 1)]
    [InlineData(0x1000, 3)]
    [InlineData(0x1004, 3)]
    public void ChargingWithoutGaugeNeverBecomesZeroOrOneHundred(int feature, int state)
    {
        var cell = Assert.Single(HidPlus.Decode((ushort)feature, [0, 0, (byte)state], true, DateTimeOffset.Now).Cells);
        Assert.True(cell.IsValid);
        Assert.Null(cell.Percent);
        Assert.Equal(state != 3, cell.ChargeOnly);
        Assert.Equal(state == 3 ? BatteryTier.Full : (BatteryTier?)null, cell.Tier);
    }

    [Fact]
    public async Task MissingIdentityOrMidReadReplacementNeverProducesLevel()
    {
        var first = await new Script().Run(Bolt(2));
        var second = await new Script { Unit = 43 }.Run(Bolt(2));
        Assert.NotEqual(first.BindingToken, second.BindingToken);
        var empty = new Script { Unit = 0 };
        Assert.Equal(Failure.Unavailable, (await empty.Run(Bolt(2))).Error);
        Assert.Single(empty.Searches);
        var changed = await new Script { ChangeOwner = true }.Run(Bolt(2));
        Assert.Empty(changed.Cells);
        Assert.Null(changed.PhysicalIdentity);
        Assert.Equal(Failure.Disconnected, changed.Error);
        var incompatible = new Script();
        incompatible.Map[0x1004] = 2;
        Assert.Equal(Failure.InvalidReport, (await incompatible.Run(Bolt(2))).Error);
    }

    [Fact]
    public async Task RequestAndReplyAreCorrelatedAndEveryFailureReleasesBus()
    {
        var request = HidPlus.Request.Ping(20, 1);
        var frame = request.Data.ToArray();
        Assert.False(request.Matches(frame));
        frame[4] = 4;
        Assert.True(request.Matches(frame));
        Assert.False(request.Matches(frame.AsSpan(0, 7)));
        foreach (var offset in new[] { 0, 1, 2, 3, 6 })
        {
            var invalid = frame.ToArray();
            invalid[offset]++;
            Assert.False(request.Matches(invalid));
        }
        var discover = HidPlus.Request.Discover(7, 2, 0x1004);
        Assert.False(discover.Matches(discover.Data.Span));
        Assert.Throws<DeviceException>(() => HidPlus.Request.Discover(7, 2, 0x1234));
        Assert.Throws<DeviceException>(() => HidPlus.Request.Get(7, 2, 1, 0x2000));
        var busy = new Script { Mutate = p => { p[4] = p[3]; p[3] = p[2]; p[2] = 0xff; p[5] = 8; } };
        Assert.Equal(Failure.Busy, (await busy.Run(Bolt(1))).Error);
        Assert.Single(busy.Packets);
        var wrong = new Script { Mutate = p => p[1] = 2 };
        Assert.Equal(Failure.InvalidReport, (await wrong.Run(Bolt(1))).Error);
        Assert.Single(wrong.Packets);
        using var stop = new CancellationTokenSource();
        var cancelled = new Script { Mutate = _ => stop.Cancel() };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Run(Bolt(1), stop.Token));
        Assert.Single(cancelled.Packets);
    }

    [Fact]
    public async Task InvalidAddressOrAbsentBatteryFeatureNeverTriggersOtherSlots()
    {
        var bad = new Script();
        Assert.Equal(Failure.Unsupported, (await bad.Run(Bolt(7))).Error);
        Assert.Empty(bad.Packets);
        var none = new Script();
        none.Map.Remove(0x1004);
        Assert.Equal(Failure.Unsupported, (await none.Run(Bolt(3))).Error);
        Assert.All(none.Packets, p => Assert.Equal(3, p[1]));
    }

    [Theory]
    [InlineData(0x1000, 101, 0, true, Failure.InvalidReport)]
    [InlineData(0x1004, 0, 0, true, Failure.Pending)]
    [InlineData(0x1004, 0, 3, false, Failure.InvalidReport)]
    [InlineData(0x1001, 0xff, 0xff, false, Failure.InvalidReport)]
    public void MalformedDataCannotCreateAReading(int feature, int first, int second, bool percent, Failure error)
    {
        var report = HidPlus.Decode((ushort)feature, [(byte)first, (byte)second, 0], percent, DateTimeOffset.UtcNow);
        Assert.Equal(error, report.Error);
        Assert.Empty(report.Cells);
    }
}
