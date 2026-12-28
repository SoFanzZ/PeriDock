using PeriDock.Adapters;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Application.DeviceEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

[Collection(nameof(BlockingWorkerFixtures))]
public sealed class AdapterSelectionTests
{
    private sealed class NoIo : IStatusTransport, IPassiveHidTransport, IStandardBatteryReader
    {
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token) =>
            throw new InvalidOperationException();
        public BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token) =>
            throw new InvalidOperationException();
        public IStatusSubscription Listen(Endpoint endpoint, Action<Observation> update, TimeProvider time, CancellationToken token) =>
            throw new InvalidOperationException();
    }

    [Fact]
    public async Task DescribingACapabilityNeverCachesAuthorizationForAChangedInterface()
    {
        await using var hid = new HidBatteryAdapter(new NoIo(), new Clock());
        IDeviceAdapter adapter = hid;
        foreach (var profile in HidCatalog.Profiles)
        {
            var source = CatalogTests.Fixture(profile);
            var ports = source.Interfaces!.ToArray();
            var live = HidCatalog.Classify(source with { Interfaces = ports });
            var target = Assert.IsType<HidTarget>(HidCatalog.Match(live));
            Assert.Same(profile, HidCatalog.ProfileFor(live));
            Assert.Equal(target.Protocol, profile.Protocol);
            Assert.Equal(target.AutoReadCandidate, live.AutoReadCandidate);
            Assert.Equal(target.Capabilities | (live.ListenOnly ? Capability.Notifications : Capability.None),
                adapter.Describe(live));
            // The same endpoint, ID and array instance can now present a different layout.
            ports[0] = ports[0] with { Page = (ushort)(ports[0].Page ^ 1) };
            Assert.Null(HidCatalog.ProfileFor(live));
            Assert.False(hid.Matches(live));
            Assert.Equal(Capability.None, adapter.Describe(live));
            Assert.Equal(Failure.Unsupported, (await hid.ReadAsync(live, default)).Error);
            Assert.Null(await hid.SubscribeAsync(live, _ => Assert.Fail("Unexpected subscription"), default));
        }
    }

    [Fact]
    public async Task EveryExistingSignatureMatchesTheFrozenSelectionWithReversedRegistration()
    {
        var clock = new Clock();
        var transport = new NoIo();
        await using var bluetooth = new BluetoothAdapter(clock);
        await using var hid = new HidBatteryAdapter(transport, clock);
        await using var property = new UsbPropertyAdapter(clock);
        await using var standard = new StandardBatteryAdapter(transport, clock);
        IDeviceAdapter[] order = [bluetooth, hid, property, standard];
        IDeviceAdapter[] reverse = [.. order.Reverse()];
        void Check(Endpoint endpoint)
        {
            // Freeze the 1.x registration order here only. No read, subscription or device open.
            var old = order.FirstOrDefault(x => x.Matches(endpoint));
            foreach (var adapter in order)
                Assert.Equal(adapter.Matches(endpoint) ? adapter.Capabilities(endpoint) : Capability.None,
                    adapter.Describe(endpoint));
            var selected = AdapterSelection.Resolve(order, endpoint);
            Assert.Same(old, selected.Adapter);
            Assert.Equal(old?.Capabilities(endpoint) ?? Capability.None, selected.Capabilities);
            Assert.Equal(old == null ? MatchOutcome.NoMatch : MatchOutcome.Selected, selected.Outcome);
            Assert.Equal(selected, AdapterSelection.Resolve(reverse, endpoint));
        }

        foreach (var profile in HidCatalog.Profiles)
        {
            foreach (var product in profile.Products)
            {
                var raw = CatalogTests.Fixture(profile, product);
                var endpoint = HidCatalog.Classify(raw);
                Check(endpoint);
                Assert.Same(hid, AdapterSelection.Resolve(reverse, endpoint).Adapter);
                Check(HidCatalog.Classify(raw with { Name = product + " firmware" }));
                Check(HidCatalog.Classify(raw with { Interfaces = [] }));
            }
        }
        var keyboard = new Endpoint(new("kbd", LinkKind.Usb), "keyboard", DeviceKind.Keyboard, LinkState.Online);
        Check(keyboard with { SystemPercent = 0 });
        Check(keyboard with { SystemPercent = 100, SystemCharging = true });
        Check(keyboard with { Key = new("ble", LinkKind.BluetoothLE) });
        var port = new HidInterface("handle", 1, 2, 3, 0, 1, 6, 9, 2, 2)
            { BatteryFeature = new(4, 0, 8, 0, 100, true) };
        var feature = StandardBatteryAdapter.Identify(keyboard with { Interfaces = [port] });
        Check(feature);
        Assert.Same(standard, AdapterSelection.Resolve(reverse, feature).Adapter);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task EqualActiveCandidatesNeverSendCommandsEvenWhenAPropertyIsAvailable(bool reverse, bool windows)
    {
        var clock = new Clock();
        var device = new Endpoint(new("cable", LinkKind.Cable), "fixture", DeviceKind.Mouse,
            LinkState.Online, SystemPercent: windows ? 63 : null);
        int reads = 0;
        Task<Observation> Read(Endpoint _, CancellationToken token)
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(Observation.Report(clock.Cell(7)));
        }
        IDeviceAdapter[] candidates = [new TestBrand(Read), new UsbPropertyAdapter(clock), new TestBrand(Read)];
        if (reverse) Array.Reverse(candidates);
        var decision = AdapterSelection.Resolve(candidates, device);
        Assert.Equal(windows ? MatchOutcome.Selected : MatchOutcome.Conflicting, decision.Outcome);
        await using var monitor = new DeviceMonitor(new Inventory(device), candidates, new(), clock);
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(device.SystemPercent, card.Percent);
        Assert.Equal(windows ? Failure.None : Failure.Unsupported, card.Active.Error);
        Assert.Equal(!windows, card.Active.AdapterConflict);
        var details = DiagnosticReport.Create([card], new(10, 0), Failure.None, Failure.None,
            clock.GetUtcNow(), includeHardware: true);
        Assert.Equal(!windows, details.Contains("adapterConflict", StringComparison.Ordinal));
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task AVerifiedLayoutOutranksGenericFallbackButTwoVerifiedMatchesBlockIt()
    {
        var clock = new Clock();
        var transport = new HidReplay();
        var profile = HidCatalog.Profiles.First(p => !p.Preview);
        var device = HidCatalog.Classify(CatalogTests.Fixture(profile));
        await using var verified = new HidBatteryAdapter(transport, clock);
        await using var other = new HidBatteryAdapter(transport, clock);
        await using var generic = new TestBrand((_, _) => throw new InvalidOperationException());
        Assert.Same(verified, AdapterSelection.Resolve([generic, verified], device).Adapter);
        Assert.Same(verified, AdapterSelection.Resolve([verified, generic], device).Adapter);
        Assert.Equal(MatchOutcome.Conflicting, AdapterSelection.Resolve([other, generic, verified], device).Outcome);
        Assert.Equal(MatchOutcome.Conflicting, AdapterSelection.Resolve([verified, generic, other], device).Outcome);
        Assert.Empty(transport.Queries);
    }

    private sealed class PausingMatcher(ManualResetEventSlim proceed) : IDeviceAdapter
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Reads { get; private set; }
        public int Releases { get; private set; }
        public string Protocol => "fixture";
        public bool Matches(Endpoint endpoint)
        {
            Entered.TrySetResult();
            return proceed.Wait(TimeSpan.FromSeconds(5));
        }
        public Capability Capabilities(Endpoint endpoint) => Capability.Percent;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Observation.Fault(Failure.Unsupported));
        }
        public ValueTask DisposeAsync()
        {
            Releases++;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task ShutdownWaitsForDescriptorMatchingAndDiscardsQueuedRefreshes()
    {
        using var proceed = new ManualResetEventSlim();
        var adapter = new PausingMatcher(proceed);
        var device = new Endpoint(new("cable", LinkKind.Cable), "fixture", DeviceKind.Mouse, LinkState.Online);
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), new Clock());
        var current = Task.Run(() => monitor.RefreshAsync(true));
        await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queued = monitor.RefreshAsync();
        var explicitRequest = monitor.RefreshAsync(true);
        var shutdown = monitor.DisposeAsync().AsTask();
        try
        {
            Assert.False((await queued.WaitAsync(TimeSpan.FromSeconds(2))).Completed);
            Assert.False((await explicitRequest.WaitAsync(TimeSpan.FromSeconds(2))).Completed);
            Assert.Equal(0, adapter.Releases);
            Assert.False(shutdown.IsCompleted);
        }
        finally { proceed.Set(); }
        await shutdown.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False((await current).Completed);
        Assert.False((await monitor.RefreshAsync(true)).Completed);
        await monitor.DisposeAsync();
        Assert.Equal(1, adapter.Releases);
        Assert.Equal(0, adapter.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithdrawalDuringMatchingDoesNotWaitForItOrCommitStaleWork(bool revoke)
    {
        using var proceed = new ManualResetEventSlim();
        var adapter = new PausingMatcher(proceed);
        var device = new Endpoint(new("cable", LinkKind.Cable), "fixture", DeviceKind.Mouse, LinkState.Online,
            PreviewProtocol: true);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), new Clock());
        await monitor.RefreshAsync();
        monitor.SetPreview(device.Id, true);
        var task = Task.Run(() => monitor.RefreshAsync(true));
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Run(() =>
            {
                if (revoke) monitor.SetPreview(device.Id, false);
                else inventory.Remove(new(device.BusId));
            }).WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally { proceed.Set(); }
        await task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(0, adapter.Reads);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }
}
