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
        int level = 60, short strength = -50, int age = 0)
    {
        var at = clock.GetUtcNow().AddSeconds(-age);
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
