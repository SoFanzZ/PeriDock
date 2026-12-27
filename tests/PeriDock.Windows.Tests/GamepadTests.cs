using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;
using Windows.Devices.Enumeration;
using Windows.System.Power;

namespace PeriDock.Windows.Tests;

// All controllers and reports here are synthetic. No native input calls or real watchers.
public sealed class GamepadTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;
    private static readonly GamepadPower Good = new(BatteryStatus.Discharging, 1200, 1600);

    [Fact]
    public void AFixedControllerPlaceholderCanNeverMaskTheRawReport()
    {
        var stuck = new GamepadPower(BatteryStatus.Discharging, 1000, 1000);
        GamepadPower? Filtered() => GamepadInventory.WithoutPlaceholder(stuck, 0x37d7, 0x2401, null);
        Assert.Null(Filtered());
        Assert.Equal(Good, GamepadInventory.ReadPower(Filtered, () => Good, default));
        Assert.Empty(GamepadInventory.Interpret(GamepadInventory.ReadPower(Filtered, Filtered, default), Now).Cells);
        Assert.Equal(stuck, GamepadInventory.WithoutPlaceholder(stuck, 0x37d7, 0x2501, null));
        Assert.Equal(stuck, GamepadInventory.WithoutPlaceholder(stuck, 1, 0x2401, null));
        Assert.Equal(stuck, GamepadInventory.WithoutPlaceholder(stuck, 0x37d7, 0x2401, -112));
        Assert.NotNull(GamepadInventory.WithoutPlaceholder(stuck with { Remaining = 990 }, 0x37d7, 0x2401, null));
        Assert.NotNull(GamepadInventory.WithoutPlaceholder(stuck with { Status = BatteryStatus.Charging }, 0x37d7, 0x2401, null));
    }
    private static readonly Endpoint Other = new(new("other", LinkKind.Usb), "mouse", DeviceKind.Mouse, LinkState.Online);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(4);
    private sealed class Watch : IDeviceWatch
    {
        public DeviceWatcherStatus Status => DeviceWatcherStatus.EnumerationCompleted;
        public void Start() { }
        public void Dispose() { }
    }
    private sealed class Detach(Action release) : IDisposable
    {
        public void Dispose() => release();
    }
    private static WindowsDiscovery Discovery(GamepadInventory pads, params Endpoint[] usb) => new(new()
    {
        Levels = _ => Task.FromResult<IReadOnlyList<BluetoothInventory.Node>>([]),
        Hid = (_, _) => Task.FromResult<IReadOnlyList<Endpoint>>(usb),
        Bluetooth = (_, _, _, _) => Task.FromResult<IReadOnlyList<Endpoint>>([]),
        Gamepads = pads
    }, Timeout, Timeout, createWatch: _ => new Watch());

    [Fact]
    public void AdditionalControllersUseOnlyAnAvailableBatteryProperty()
    {
        int rawReads = 0;
        GamepadPower? Raw() { rawReads++; return Good; }
        Assert.Equal(Good, GamepadInventory.ReadPower(() => Good, Raw, default));
        Assert.Equal(0, rawReads);
        Assert.Equal(Good, GamepadInventory.ReadPower(null, Raw, default));
        Assert.Equal(Good, GamepadInventory.ReadPower(() => null, Raw, default));
        Assert.Equal(Good, GamepadInventory.ReadPower(() => throw new NotSupportedException(), Raw, default));
        Assert.Equal(3, rawReads);
        Assert.Null(GamepadInventory.ReadPower(null, () => null, default));
        var absent = Good with { Status = BatteryStatus.NotPresent };
        Assert.Equal(absent, GamepadInventory.ReadPower(() => absent, Raw, default));
        Assert.Equal(3, rawReads);
    }

    [Fact]
    public void IncompleteProjectionUsesOneEntireRawReportFromThatController()
    {
        var raw = new GamepadPower(BatteryStatus.Discharging, 70, 100);
        foreach (var partial in new[]
        {
            new GamepadPower(BatteryStatus.Discharging, 70, null),
            new GamepadPower(BatteryStatus.Idle, null, 1600),
            new GamepadPower(BatteryStatus.Charging, null, null)
        })
        {
            int reads = 0;
            var power = GamepadInventory.ReadPower(() => partial, () => { reads++; return raw; }, default);
            Assert.Equal(1, reads);
            Assert.Equal(raw, power);
            var cell = Assert.Single(GamepadInventory.Interpret(power, Now).Cells);
            Assert.Equal(70, cell.Percent);
            Assert.Equal(ChargeState.Discharging, cell.Charge);
            var incomplete = GamepadInventory.ReadPower(() => partial, () => raw with { Remaining = null }, default);
            Assert.Empty(GamepadInventory.Interpret(incomplete, Now).Cells);
        }
    }

    [Fact]
    public void AbsentOrMalformedControllerReportsDoNotAuthorizeAnotherRead()
    {
        foreach (var invalid in new[]
        {
            new GamepadPower(BatteryStatus.NotPresent, null, null),
            new GamepadPower((BatteryStatus)77, null, 100),
            new GamepadPower(BatteryStatus.Discharging, -1, null),
            new GamepadPower(BatteryStatus.Charging, null, 0),
            new GamepadPower(BatteryStatus.Discharging, 101, 100)
        })
        {
            var power = GamepadInventory.ReadPower(() => invalid, () => throw new InvalidOperationException(), default);
            Assert.Equal(invalid, power);
            Assert.Empty(GamepadInventory.Interpret(power, Now).Cells);
        }
    }

    [Fact]
    public void LostOrCancelledProjectionCannotCauseAnAdditionalRead()
    {
        using var stop = new CancellationTokenSource();
        using var partial = new CancellationTokenSource();
        int rawReads = 0;
        GamepadPower? Raw() { rawReads++; return Good; }
        Assert.Throws<DeviceException>(() => GamepadInventory.ReadPower(
            () => throw new DeviceException(Failure.Disconnected), Raw, stop.Token));
        Assert.Throws<OperationCanceledException>(() => GamepadInventory.ReadPower(
            () => { stop.Cancel(); return null; }, Raw, stop.Token));
        Assert.Throws<OperationCanceledException>(() => GamepadInventory.ReadPower(null, Raw, stop.Token));
        Assert.Throws<OperationCanceledException>(() => GamepadInventory.ReadPower(
            () => { partial.Cancel(); return Good with { Full = null }; }, Raw, partial.Token));
        Assert.Equal(0, rawReads);
    }

    [Theory]
    [InlineData(0, 1800, 0)]
    [InlineData(1, 1800, 1)]
    [InlineData(333, 1000, 33)]
    [InlineData(2, 6, 33)]
    [InlineData(399, 400, 99)]
    [InlineData(42, 42, 100)]
    [InlineData(1073741824, int.MaxValue, 50)]
    public void PercentIsRoundedWithoutInventingEmptyOrFull(int left, int full, int expected)
    {
        var report = GamepadInventory.Interpret(new(BatteryStatus.Charging, left, full), Now);
        var cell = Assert.Single(report.Cells);
        Assert.True(cell.IsValid);
        Assert.Equal(expected, cell.Percent);
        Assert.Null(cell.Tier);
        Assert.Equal(Origin.Windows, cell.Source);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal(PowerSource.External, cell.Power);
        Assert.Null(cell.SampledAt);
    }

    [Theory]
    [InlineData(0, BatteryTier.Empty, "耗尽")]
    [InlineData(1, BatteryTier.Low, "低")]
    [InlineData(2, BatteryTier.Medium, "中")]
    [InlineData(3, BatteryTier.High, "高")]
    public async Task ADiscreteLevelNeverBecomesAPercentageOrAFullSignal(int remaining, BatteryTier tier, string label)
    {
        var entry = GamepadEntry.Create("opaque", "", true, () => new(BatteryStatus.Idle, remaining, 3))!;
        var source = Discovery(new() { Enumerate = _ => [entry] });
        await using var monitor = new DeviceMonitor(source, [new GamepadBatteryAdapter(source, TimeProvider.System)],
            new() { GamepadsEnabled = true }, TimeProvider.System);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Null(card.Percent);
        Assert.Null(card.ConfirmedBattery);
        var cell = Assert.Single(card.Active.Current).Value;
        Assert.Equal(ChargeState.NotCharging, cell.Charge);
        Assert.Equal(tier, cell.Tier);
        var row = new DeviceRow(card, DateTimeOffset.UtcNow);
        Assert.Equal($"{remaining}/3", row.Value);
        Assert.Equal(label, DeviceRow.FormatValue(cell with { Steps = null }));
        Assert.Equal("无线", row.Link);
        Assert.False(row.ShowProgress);
    }

    [Theory]
    [InlineData(BatteryStatus.NotPresent, 0, 100, Failure.Unsupported)]
    [InlineData(BatteryStatus.Idle, null, 100, Failure.Unsupported)]
    [InlineData(BatteryStatus.Charging, 11, null, Failure.Unsupported)]
    [InlineData(BatteryStatus.Charging, -1, 35, Failure.InvalidReport)]
    [InlineData(BatteryStatus.Discharging, 0, 0, Failure.InvalidReport)]
    [InlineData(BatteryStatus.Discharging, 37, 36, Failure.InvalidReport)]
    [InlineData((BatteryStatus)77, 37, 120, Failure.InvalidReport)]
    public void InvalidReportsDoNotProduceCells(BatteryStatus status, int? remaining, int? full, Failure reason)
    {
        var observation = GamepadInventory.Interpret(new(status, remaining, full), Now);
        Assert.Equal(reason, observation.Error);
        Assert.Empty(observation.Cells);
    }

    [Fact]
    public async Task EnumerationIsOptInOpaqueAndIndependentOfReading()
    {
        int enumerations = 0, requests = 0;
        var a = GamepadEntry.Create("secret-id", "Model\r\n", true, () => { requests++; return Good; })!;
        var b = GamepadEntry.Create("SECRET-id", "Model", true, () => null)!;
        Assert.Null(GamepadEntry.Create(" ", "name", true, () => Good));
        await using var source = Discovery(new() { Enumerate = _ => { enumerations++; return [a, b]; } });
        await using var adapter = new GamepadBatteryAdapter(source, TimeProvider.System);
        Assert.Empty((await source.ScanAsync(default)).Endpoints);
        Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(a.Device, default)).Error);
        Assert.Equal(0, enumerations);
        source.GamepadsEnabled = true;
        var scan = await source.ScanAsync(default);
        Assert.True(scan.Complete);
        Assert.Equal(2, scan.Endpoints.Count);
        Assert.NotEqual(a.Device.Id, b.Device.Id);
        Assert.DoesNotContain("secret", a.Device.ToString());
        Assert.Equal("Model", a.Device.Name);
        Assert.True(ChannelKey.TryParse(a.Device.Id, out _));
        Assert.False(adapter.Matches(a.Device with { Key = new("hid", LinkKind.Usb) }));
        Assert.Equal(0, requests);
        var cell = Assert.Single((await adapter.ReadAsync(a.Device, default)).Cells);
        Assert.Equal(75, cell.Percent);
        Assert.Equal(ChargeState.Discharging, cell.Charge);
        Assert.Equal(PowerSource.Battery, cell.Power);
        Assert.Equal(1, requests);
        Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(b.Device, default)).Error);
    }

    [Fact]
    public async Task NoBatteryReportShowsAConnectedControllerAndAllowsManualRetry()
    {
        GamepadPower? power = null;
        var entry = GamepadEntry.Create("opaque", null, false, () => power)!;
        var source = Discovery(new() { Enumerate = _ => [entry] });
        await using var monitor = new DeviceMonitor(source, [new GamepadBatteryAdapter(source, TimeProvider.System)],
            new() { GamepadsEnabled = true }, TimeProvider.System);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(PanelGroup.Connected, card.PanelGroup);
        var row = new DeviceRow(card, DateTimeOffset.UtcNow);
        Assert.Equal("有线", row.Link);
        Assert.Equal("电量不可用", row.Status);
        Assert.Empty(row.Value);
        Assert.False(row.ShowProgress);
        power = Good;
        await monitor.RefreshAsync(true, card.Id);
        Assert.Equal(75, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AnAmbiguousIdOrChangedTransportCannotReadAnUnrelatedController()
    {
        var a = GamepadEntry.Create("key", "A", true, () => throw new InvalidOperationException())!;
        var b = GamepadEntry.Create("key", "B", false, () => throw new InvalidOperationException())!;
        GamepadEntry[] current = [a, b];
        await using var source = Discovery(new() { Enumerate = _ => current });
        await using var adapter = new GamepadBatteryAdapter(source, TimeProvider.System);
        source.GamepadsEnabled = true;
        Assert.Empty((await source.ScanAsync(default)).Endpoints);
        Assert.Equal(Failure.Disconnected, (await adapter.ReadAsync(a.Device, default)).Error);
        current = [b];
        Assert.Equal(Failure.Disconnected, (await adapter.ReadAsync(a.Device, default)).Error);
        current = [];
        Assert.Equal(Failure.Disconnected, (await adapter.ReadAsync(a.Device, default)).Error);
    }

    [Fact]
    public async Task UsbAndBluetoothRemainAvailableWhenTheOptionalSourceFails()
    {
        await using var source = Discovery(new() { Enumerate = _ => throw new UnauthorizedAccessException() }, Other);
        source.GamepadsEnabled = true;
        var scan = await source.ScanAsync(default);
        Assert.False(scan.Complete);
        Assert.Equal(Other, Assert.Single(scan.Endpoints));
        Assert.Equal(Failure.None, scan.ErrorFor(LinkKind.Usb));
        Assert.Equal(Failure.None, scan.ErrorFor(LinkKind.BluetoothLE));
        Assert.Equal(Failure.AccessDenied, scan.ErrorFor(LinkKind.GamepadWired));
        source.GamepadsEnabled = false;
        Assert.True((await source.ScanAsync(default)).Complete);
    }

    [Fact]
    public async Task WatchSubscriptionsAreOptionalIdempotentAndDetachedOnPauseAndExit()
    {
        var events = new List<Action>();
        int closed = 0, changed = 0;
        var source = Discovery(new() { Subscribe = (change, _) =>
        {
            events.Add(change);
            return new Detach(() => closed++);
        }});
        source.Changed += () => changed++;
        Assert.True(source.StartWatching());
        Assert.Empty(events);
        source.GamepadsEnabled = true;
        Assert.True(source.MaintainWatchers());
        Assert.Single(events)();
        Assert.Equal(1, changed);
        source.StopWatching();
        Assert.True(source.StartWatching());
        events[0]();
        Assert.Equal(1, changed);
        events[1]();
        source.GamepadsEnabled = false;
        source.GamepadsEnabled = true;
        events[1]();
        Assert.Equal(2, changed);
        Assert.Equal(3, events.Count);
        await source.DisposeAsync();
        events[2]();
        Assert.Equal(2, changed);
        Assert.Equal(3, closed);
    }

    [Fact]
    public async Task SwitchingOffAndOnDuringDiscoveryDiscardsThePreviousEpoch()
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = GamepadEntry.Create("key", "Gamepad", false, () => Good)!;
        await using var source = Discovery(new() { Enumerate = _ =>
        {
            started.TrySetResult();
            if (!release.Wait(Timeout, CancellationToken.None)) throw new TimeoutException();
            return [entry];
        } }, Other);
        source.GamepadsEnabled = true;
        var scan = source.ScanAsync(default);
        try
        {
            await started.Task.WaitAsync(Timeout);
            source.GamepadsEnabled = false;
            source.GamepadsEnabled = true;
        }
        finally { release.Set(); }
        Assert.Equal(Other, Assert.Single((await scan.WaitAsync(Timeout)).Endpoints));
        Assert.Equal(2, (await source.ScanAsync(default)).Endpoints.Count);
    }

    [Fact]
    public async Task BrokenOptionalWatchDoesNotBlockDiscoveryOrCauseATightRetryLoop()
    {
        int attempts = 0;
        await using var source = Discovery(new()
        {
            Subscribe = (_, _) => { attempts++; throw new UnauthorizedAccessException(); },
            Enumerate = _ => []
        }, Other);
        source.GamepadsEnabled = true;
        Assert.False(source.StartWatching());
        Assert.False(source.MaintainWatchers());
        Assert.Equal(1, attempts);
        Assert.True(source.HidWatchReady);
        Assert.True((await source.ScanAsync(default)).Complete);
        source.GamepadsEnabled = false;
        Assert.True(source.MaintainWatchers());
    }

    [Fact]
    public async Task DisabledDuringReadDropsTheResultAndDoesNotPauseAnotherBus()
    {
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entry = GamepadEntry.Create("key", "Gamepad", true, () =>
        {
            started.TrySetResult();
            if (!release.Wait(Timeout)) throw new TimeoutException();
            return Good;
        })!;
        var source = Discovery(new() { Enumerate = _ => [entry] }, Other);
        await using var monitor = new DeviceMonitor(source, [new GamepadBatteryAdapter(source, TimeProvider.System)],
            new() { GamepadsEnabled = true }, TimeProvider.System);
        var refresh = monitor.RefreshAsync();
        try
        {
            await started.Task.WaitAsync(Timeout);
            monitor.SetGamepadsEnabled(false);
        }
        finally { release.Set(); }
        await refresh.WaitAsync(Timeout);
        Assert.False(source.GamepadsEnabled);
        Assert.Equal(Other, Assert.Single(monitor.Snapshot()).Device);
        Assert.Empty(monitor.Settings.Last);
        monitor.SetGamepadsEnabled(true);
        await monitor.RefreshAsync();
        Assert.Equal(75, Assert.Single(monitor.Snapshot(), c => c.Device.IsSystemGamepad).Percent);
        monitor.SetGamepadsEnabled(false);
        Assert.Single(monitor.Settings.Last);
        Assert.Empty(monitor.RememberedConnections());
    }
}
