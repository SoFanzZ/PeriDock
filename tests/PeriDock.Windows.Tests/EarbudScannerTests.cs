using PeriDock.Adapters;
using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Only injected producers, never a real Windows watcher or radio.
public sealed class EarbudScannerTests
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(ticks);
        public void Advance(int seconds) => ticks += seconds * TimeSpan.TicksPerSecond;
    }

    private readonly Clock clock = new();
    private static readonly Endpoint Headset = new Endpoint(new("paired", LinkKind.Bluetooth),
        "改过名", DeviceKind.Headset, LinkState.Online) { RadioHint = new string('A', 32), AppleModel = 0x2014 };

    private EarbudPacket Signal(bool isPublic = true, char sender = 'A', ushort? model = 0x2014,
        int level = 60, short strength = -50, int age = 0, TimeProvider? source = null)
    {
        var at = (source ?? clock).GetUtcNow().AddSeconds(-age);
        return new(new string(sender, 32), isPublic, strength,
            new EarbudBroadcast(model, [new Cell("left", level, null, Origin.BluetoothAdvert, at, at,
                Position: BatteryPosition.Left) { TenPercentSteps = model.HasValue }]));
    }

    private EarbudScanner Replay(params EarbudPacket[] packets) => new(clock, (post, _) =>
    {
        foreach (var packet in packets) post(packet);
        return Task.CompletedTask;
    });

    [Fact]
    public async Task PublicAddressAndCompatibleProductAreRequiredForAutomaticAttribution()
    {
        var scanner = Replay(Signal(false), Signal(sender: 'B', strength: -15), Signal(age: 1), Signal(age: -1));
        Assert.Null(await scanner.ReadAsync(Headset, default));
        var nearby = await scanner.InspectAsync(Headset, default);
        Assert.Equal(2, nearby.Count);
        Assert.All(nearby, signal => Assert.False(signal.Verified));
        Assert.Null(await Replay(Signal(model: 0x2024)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(), Signal(model: 0x2024)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(model: null), Signal()).ReadAsync(Headset with { AppleModel = null }, default));
        var exact = Replay(Signal(sender: 'B', level: 10), Signal(strength: -87, level: 70));
        var verified = Assert.Single(await exact.InspectAsync(Headset, default));
        Assert.True(verified.Verified);
        Assert.Equal(70, Assert.Single(verified.Cells).Percent);
    }

    [Fact]
    public async Task StrongAirPodsProFamilyHintIsAPreviewOnlyAndCannotSelectBetweenTwoRadios()
    {
        var target = Headset with { AppleModel = null, Name = "AirPods Pro" };
        var packet = Signal(false, 'B', strength: -54);
        var left = packet.Report.Cells.Single();
        var right = left with { Part = "right", Position = BatteryPosition.Right };
        var pair = packet with { Report = new(0x2014, [left, right]) };
        await using var adapter = new BluetoothAdapter(clock, null, Replay(pair));
        var sample = await adapter.ReadAsync(target, default);
        Assert.Empty(sample.Cells);
        Assert.True(sample.NearbyEarbuds is { Verified: false, Cells.Count: 2 });
        Assert.Null(await Replay(packet).ReadAsync(target, default));
        Assert.Null(await Replay(pair with { Strength = -62 }).ReadAsync(target, default));
        Assert.Null(await Replay(pair with { Report = new(0x2013, [left, right]) }).ReadAsync(target, default));
        Assert.Null(await Replay(pair, pair with { Sender = new string('C', 32) }).ReadAsync(target, default));
        Assert.Null(await Replay(pair).ReadAsync(target with { Name = "AirPods" }, default));
        Assert.Null(await Replay(pair).ReadAsync(target with { Connection = LinkState.Offline }, default));
    }

    [Fact]
    public async Task ACloseRotatingAddressCanOnlySupplyATemporaryPreview()
    {
        var sender = 'B';
        var scanner = new EarbudScanner(clock, (post, _) =>
        {
            post(Signal(false, sender));
            return Task.CompletedTask;
        });
        await using var adapter = new BluetoothAdapter(clock, null, scanner);
        foreach (char current in new[] { 'B', 'C' })
        {
            sender = current;
            var sample = await adapter.ReadAsync(Headset, default);
            Assert.Equal(Failure.Unavailable, sample.Error);
            Assert.Empty(sample.Cells);
            Assert.False(sample.NearbyEarbuds!.Verified);
            Assert.Equal(60, Assert.Single(sample.NearbyEarbuds.Cells).Percent);
            Assert.Equal("AirPods Pro 2", sample.NearbyEarbuds.Model);
            clock.Advance(50);
        }
        Assert.Null(await Replay(Signal(false, 'B', strength: -73)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(false, 'B'), Signal(false, 'C', strength: -66)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(false, 'B'), Signal(true, 'C')).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(false, 'B', model: 0x2024)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(false, 'B'), Signal(model: 0x2024)).ReadAsync(Headset, default));
        Assert.Null(await Replay(Signal(false, 'B')).ReadAsync(Headset with { AppleModel = null }, default));
        var exact = await Replay(Signal(false, 'B'), Signal(level: 80)).ReadAsync(Headset, default);
        Assert.True(exact!.Verified);
        Assert.Equal(80, Assert.Single(exact.Cells).Percent);
    }

    [Theory]
    [InlineData(null, "无线耳机", null)]
    [InlineData(null, "AirPods", 0x2014)]
    [InlineData(0x2012, "耳塞", 0x2012)]
    public async Task AWeakOrUnidentifiedModelRequiresConsistentSeparateNearbyFrames(int? model, string name, int? product)
    {
        var target = Headset with { AppleModel = (ushort?)model, Name = name };
        EarbudPacket Packet(int level) => Signal(false, 'C', model: (ushort?)product, level: level, strength: -65);
        var frame = Packet(60);
        Assert.Null(await Replay(frame).ReadAsync(target, default));
        Assert.Null(await Replay(frame, frame).ReadAsync(target, default));
        EarbudScanner Sequence(int value) => new(clock, (publish, _) =>
        {
            publish(Packet(60));
            clock.Advance(1);
            publish(Packet(value));
            return Task.CompletedTask;
        });
        Assert.Null(await Sequence(30).ReadAsync(target, default));
        var estimate = await Sequence(60).ReadAsync(target, default);
        Assert.False(estimate!.Verified);
        Assert.True(estimate.MayPreview(target));
        Assert.Equal(clock.GetUtcNow(), Assert.Single(estimate.Cells).SampledAt);
    }

    [Theory]
    [InlineData("AirPods Pro", 0x2013, false)]
    [InlineData("AirPods Pro", 0x2002, false)]
    [InlineData("AirPods Pro", 0x200a, false)]
    [InlineData("AirPods Pro", 0x2012, false)]
    [InlineData("小李的 AirPods Pro", 0x2014, true)]
    [InlineData("小李的 AirPods Pro 2", 0x2024, true)]
    [InlineData("AirPods-Pro2", 0x200e, false)]
    [InlineData("AirPods Max", 0x2014, false)]
    [InlineData("AirPods Max", 0x201f, true)]
    [InlineData("AirPods 4", 0x2014, false)]
    [InlineData("AirPods 4", 0x201b, true)]
    [InlineData("AirPods", 0x200b, false)]
    [InlineData("Powerbeats Pro", 0x2014, false)]
    public async Task RepeatedNearbyPacketsCannotOverrideConflictingProductFamilies(string name, int product, bool show)
    {
        var target = Headset with { AppleModel = null, Name = name };
        EarbudPacket Packet() => Signal(false, 'B', (ushort)product, strength: -65);
        var scanner = new EarbudScanner(clock, (publish, _) =>
        {
            publish(Packet());
            clock.Advance(1);
            publish(Packet());
            return Task.CompletedTask;
        });
        var estimate = await scanner.ReadAsync(target, default);
        Assert.Equal(show, estimate is { Verified: false });
        Assert.Equal(show, Packet().Report.Signal(false).MayPreview(target));
    }

    [Fact]
    public async Task AnUnrelatedLatestCellCannotBorrowConfirmationFromTwoEarlierFrames()
    {
        var target = Headset with { AppleModel = null };
        var scanner = new EarbudScanner(clock, (post, _) =>
        {
            post(Signal(false, 'B', model: null));
            clock.Advance(1);
            post(Signal(false, 'B', model: null));
            clock.Advance(1);
            var packet = Signal(false, 'B', model: null);
            var other = packet.Report.Cells[0] with { Part = "right", Position = BatteryPosition.Right };
            post(packet with { Report = new EarbudBroadcast(null, [other]) });
            return Task.CompletedTask;
        });
        Assert.Null(await scanner.ReadAsync(target, default));
    }

    [Fact]
    public async Task ManualInspectionCanShowUnverifiedCandidatesForARenamedOrUnknownHeadset()
    {
        var target = Headset with { RadioHint = null, AppleModel = null };
        var scanner = Replay(Signal(false), Signal(false, level: 20), Signal(sender: 'B', model: null),
            Signal(sender: 'C', strength: -80));
        var signals = await scanner.InspectAsync(target, default);
        Assert.Equal(2, signals.Count);
        Assert.All(signals, s => Assert.False(s.Verified));
        Assert.Equal(20, Assert.Single(Assert.Single(signals, s => s.Approximate).Cells).Percent);
        Assert.Single(signals, s => !s.Approximate);
        Assert.Empty(await Replay(Signal(false, model: 0x200e)).InspectAsync(Headset, default));
        var many = Replay(Enumerable.Range(0, 12).Select(i => Signal(false, (char)('A' + i))).ToArray());
        Assert.Equal(8, (await many.InspectAsync(target, default)).Count);
    }

    [Fact]
    public async Task DirectlyMatchedFastPairReportOnlyEntersTelemetryForConnectedHeadsetsWithoutSystemBattery()
    {
        int starts = 0;
        var scanner = new EarbudScanner(clock, (post, _) =>
        {
            starts++;
            post(Signal(model: null));
            return Task.CompletedTask;
        });
        var target = Headset with { AppleModel = null };
        foreach (var d in new[] { target with { Kind = DeviceKind.Mouse }, target with { Connection = LinkState.Offline },
            target with { PollSensitive = true }, target with { SystemPercent = 0 }, target with { RadioHint = null },
            target with { DiscoveryError = Failure.InvalidReport } })
            Assert.Null(await scanner.ReadAsync(d, default));
        Assert.Empty(await scanner.InspectAsync(target with { Connection = LinkState.Offline }, default));
        Assert.Equal(0, starts);
        await using var adapter = new BluetoothAdapter(clock, null, scanner);
        var result = await adapter.ReadAsync(target, default);
        Assert.True(result.IsSnapshot);
        Assert.Equal(Origin.BluetoothAdvert, Assert.Single(result.Cells).Source);
        Assert.Equal(Failure.Pending, (await adapter.ReadAsync(target, default)).Error);
        Assert.Equal(1, starts);
        Assert.Single(await scanner.InspectAsync(target, default));
        var error = await Assert.ThrowsAsync<DeviceException>(() => scanner.InspectAsync(target, default));
        Assert.Equal(Failure.Busy, error.Reason);
        clock.Advance(4);
        Assert.Single(await scanner.InspectAsync(target, default));
        clock.Advance(40);
        Assert.Equal(Failure.Pending, (await adapter.ReadAsync(target, default)).Error);
        clock.Advance(1);
        Assert.NotNull(await scanner.ReadAsync(target, default));
        Assert.Equal(4, starts);
    }

    [Fact]
    public async Task ConcurrentReadersShareWatcherButNotPreviousPacketsOrCancellation()
    {
        int starts = 0;
        var ready = new TaskCompletionSource<Action<EarbudPacket>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scanner = new EarbudScanner(clock, async (post, token) =>
        {
            Interlocked.Increment(ref starts);
            ready.TrySetResult(post);
            await finish.Task.WaitAsync(token);
        });
        using var stop = new CancellationTokenSource();
        var first = scanner.ReadAsync(Headset, stop.Token);
        var publish = await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        publish(Signal());
        clock.Advance(1);
        var second = scanner.InspectAsync(Headset, default);
        var other = scanner.ReadAsync(Headset with { RadioHint = new string('B', 32) }, default);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        publish(Signal(sender: 'B', level: 30));
        finish.SetResult();
        Assert.False(Assert.Single(await second).Verified);
        Assert.True((await other)!.Verified);
        Assert.Equal(1, starts);
    }

    [Fact]
    public async Task LateInspectionHasItsOwnThreeSecondsWithoutKeepingAutomaticReadersOrOldPackets()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var ready = new TaskCompletionSource<Action<EarbudPacket>>(TaskCreationOptions.RunContinuationsAsynchronously);
        int starts = 0, stops = 0;
        var scanner = new EarbudScanner(time, async (post, token) =>
        {
            Interlocked.Increment(ref starts);
            ready.TrySetResult(post);
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { Interlocked.Increment(ref stops); }
        });
        var automatic = scanner.ReadAsync(Headset, default);
        var publish = await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        publish(Signal(level: 90, source: time));
        time.Advance(TimeSpan.FromMilliseconds(2800));
        var manual = scanner.InspectAsync(Headset, default);
        time.Advance(TimeSpan.FromMilliseconds(200));
        publish(Signal(false, 'B', level: 20, source: time));
        var exact = await automatic.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(90, Assert.Single(exact!.Cells).Percent);
        Assert.False(manual.IsCompleted);
        Assert.Equal(0, stops);
        Assert.Equal(Failure.Busy, (await Assert.ThrowsAsync<DeviceException>(() =>
            scanner.InspectAsync(Headset, default))).Reason);
        Assert.Equal(Failure.Pending, (await Assert.ThrowsAsync<DeviceException>(() =>
            scanner.ReadAsync(Headset, default))).Reason);

        time.Advance(TimeSpan.FromMilliseconds(2799));
        publish(Signal(false, 'B', level: 40, source: time));
        Assert.False(manual.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(1));
        var nearby = Assert.Single(await manual.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(nearby.Verified);
        Assert.Equal(40, Assert.Single(nearby.Cells).Percent);
        Assert.Equal(1, starts);
        Assert.Equal(1, stops);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellingInspectionPreservesAutomaticDeadlineAndBothCooldowns(bool duringTail)
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool released = false;
        var scanner = new EarbudScanner(time, async (_, token) =>
        {
            ready.SetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { released = true; }
        });
        var automatic = scanner.ReadAsync(Headset, default);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        time.Advance(TimeSpan.FromMilliseconds(2950));
        using var cancel = new CancellationTokenSource();
        var manual = scanner.InspectAsync(Headset, cancel.Token);
        if (duringTail)
        {
            time.Advance(TimeSpan.FromMilliseconds(50));
            Assert.Null(await automatic.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.False(released);
        }
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manual);
        if (!duringTail)
        {
            Assert.False(released);
            time.Advance(TimeSpan.FromMilliseconds(50));
            Assert.Null(await automatic.WaitAsync(TimeSpan.FromSeconds(3)));
        }
        Assert.True(released);
        Assert.Equal(Failure.Busy, (await Assert.ThrowsAsync<DeviceException>(() =>
            scanner.InspectAsync(Headset, default))).Reason);
        Assert.Equal(Failure.Pending, (await Assert.ThrowsAsync<DeviceException>(() =>
            scanner.ReadAsync(Headset, default))).Reason);
    }

    [Fact]
    public async Task LastCallerCancellationReleasesWatcherAndLateOrFaultedScansCannotPublish()
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool released = false;
        var scanner = new EarbudScanner(clock, async (post, token) =>
        {
            post(Signal());
            ready.TrySetResult();
            try { await Task.Delay(Timeout.Infinite, token); }
            finally { released = true; }
        });
        using var stop = new CancellationTokenSource();
        var active = scanner.ReadAsync(Headset, stop.Token);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => active);
        Assert.True(released);
        var delayed = new EarbudScanner(clock, (post, _) =>
        {
            post(Signal());
            clock.Advance(5);
            return Task.CompletedTask;
        });
        Assert.Empty(await delayed.InspectAsync(Headset, default));
        var denied = new EarbudScanner(clock, (post, _) =>
        {
            post(Signal());
            throw new DeviceException(Failure.AccessDenied);
        });
        var fault = await Assert.ThrowsAsync<DeviceException>(() => denied.ReadAsync(Headset, default));
        Assert.Equal(Failure.AccessDenied, fault.Reason);
    }
}
