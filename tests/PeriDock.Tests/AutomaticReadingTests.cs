using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// All descriptors and replies are synthetic. No OS device enumeration or native I/O.
public sealed class AutomaticReadingTests : IAsyncDisposable
{
    private readonly Clock clock = new();
    private readonly Inventory inventory = new();
    private bool ready = true;
    private int reads;
    private Failure failure;
    public ValueTask DisposeAsync() => inventory.DisposeAsync();

    private static Endpoint Cable(bool reviewed = true)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x373b && p.Pid == 0x1015);
        var raw = CatalogTests.Fixture(profile);
        return HidCatalog.Classify(raw with
        {
            Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32),
            Interfaces = raw.Interfaces!.Select(p => p.Page == 0xff02 && reviewed
                ? p with { DedicatedReport = 8 } : p).ToArray()
        });
    }

    private DeviceMonitor Monitor(Preferences? settings = null, bool desktop = true)
    {
        var adapter = new TestBrand((_, _) =>
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(failure == Failure.None
                ? Observation.Report(clock.Cell(68)) : Observation.Fault(failure));
        });
        return new(inventory, [adapter], settings ?? new(), clock, automaticReadReady: desktop ? () => ready : null);
    }

    private static DeviceCard Card(DeviceMonitor monitor) => Assert.Single(monitor.Snapshot());
    private static PreviewIntent Always(DeviceMonitor monitor) =>
        PreviewIntent.From(Card(monitor)) with { Enable = true, Remember = true };

    [Fact]
    public async Task AsusAutomaticReadingRequiresAReviewedStatusPortAndActiveWatcher()
    {
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RogDirect))
        {
            var raw = CatalogTests.ApprovedFixture(profile);
            var device = HidCatalog.Classify(raw with
            {
                Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32)
            });
            inventory.Items = [device];
            bool tier = (profile.Capabilities & Capability.Tier) != 0;
            var frame = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery).Payload;
            frame[5] = tier ? (byte)3 : (byte)57;
            frame[6] = 63;
            if (profile.Pid == 0x18b4) frame[7] = 3;
            frame[11] = 77;
            var replay = new HidReplay(frame);
            ready = false;
            await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(replay, clock)],
                new(), clock, automaticReadReady: () => ready);
            await monitor.RefreshAsync();
            Assert.Empty(replay.Queries);
            ready = true;
            await monitor.RefreshAsync();
            await monitor.RefreshAsync();
            if (!profile.AutoReadCandidate)
            {
                Assert.Equal(LinkKind.Receiver, profile.Link);
                Assert.Empty(replay.Queries);
                Assert.False(device.AutoReadCandidate);
                continue;
            }
            if (device.AutomaticTrigger == AutomaticReadTrigger.Activity)
            {
                Assert.Empty(replay.Queries);
                Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
                clock.AdvanceSeconds(1);
                await monitor.CheckReceiverLinksAsync(false);
            }
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.Equal(ReadingMode.Automatic, Card(monitor).Active.ReadingMode);
            int? percent = tier ? null : profile.Kind == DeviceKind.Mouse ? 57 :
                profile.Pid is 0x193c or 0x1b04 ? 77 : 63;
            Assert.Equal(percent, Card(monitor).Percent);
            monitor.SetAutomaticReading(false);
            await monitor.RefreshAsync();
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.Null(Card(monitor).Percent);
        }
    }

    [Fact]
    public async Task AutomaticCableUsesOnlyBatteryAndStopSurvivesRestart()
    {
        var d = Cable();
        Assert.True(d.AutoReadCandidate);
        inventory.Items = [d];
        var replay = new HidReplay(PreviewProtocolTests.CompXFrame(4, 73, 0));
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(replay, clock)],
            new(), clock, automaticReadReady: () => ready);
        await monitor.RefreshAsync();
        await monitor.RefreshAsync();
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.Equal(73, Card(monitor).Percent);
        Assert.Equal(ReadingMode.Automatic, Card(monitor).Active.ReadingMode);
        var stop = PreviewIntent.From(Card(monitor));
        Assert.NotNull(monitor.ApplyPreview(stop));
        Assert.Null(monitor.ApplyPreview(stop));
        Assert.Null(Card(monitor).Percent);
        Assert.Equal(ReadingMode.Disabled, Card(monitor).Active.ReadingMode);
        await using var next = Monitor(monitor.Settings);
        await next.RefreshAsync(true);
        Assert.Equal(0, reads);
        Assert.NotNull(next.ApplyPreview(PreviewIntent.From(Card(next))));
        await next.RefreshAsync();
        Assert.Equal(1, reads);
        Assert.NotNull(next.ApplyPreview(PreviewIntent.From(Card(next))));
        await next.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.False(next.Settings.ReadingChoices[d.Id].Enabled);
        Assert.NotNull(next.ApplyPreview(Always(next)));
        await next.RefreshAsync();
        Assert.Equal(2, reads);
        next.SetAutomaticReading(false);
        Assert.True(Card(next).Active.PreviewEnabled);
        Assert.NotNull(next.ApplyPreview(PreviewIntent.From(Card(next))));
        Assert.False(next.Settings.ReadingChoices[d.Id].Enabled);
    }

    [Fact]
    public async Task NewlyReadyOrRestartedWatcherNeedsAnEntireFreshScan()
    {
        foreach (bool initiallyReady in new[] { true, false })
        {
            var discovery = new DiscoveryTests.SlowDiscovery { Items = [Cable()] };
            var adapter = new TestBrand((_, _) =>
            {
                Interlocked.Increment(ref reads);
                return Task.FromResult(Observation.Report(clock.Cell(65)));
            });
            ready = initiallyReady;
            reads = 0;
            await using var monitor = new DeviceMonitor(discovery, [adapter], new(), clock, automaticReadReady: () => ready);
            var scanning = monitor.RefreshAsync();
            await discovery.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            if (initiallyReady) monitor.RevokePreviews();
            ready = true;
            discovery.Finish.TrySetResult();
            await scanning;
            Assert.Equal(0, reads);
            Assert.Null(monitor.ApplyPreview(Always(monitor)));
            Assert.True(monitor.HasDueReads());
            await monitor.RefreshAsync();
            Assert.Equal(1, reads);
            Assert.False(monitor.HasDueReads());
        }
    }

    [Fact]
    public async Task HostWatcherSwitchAndLostScanGateQueries()
    {
        inventory.Items = [Cable()];
        await using var tool = Monitor(desktop: false);
        await tool.RefreshAsync(true);
        Assert.False(Card(tool).Active.CanRememberReading);
        ready = false;
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        Assert.Null(monitor.ApplyPreview(Always(monitor)));
        ready = true;
        inventory.UsbError = Failure.SystemError;
        await monitor.RefreshAsync(true);
        Assert.Equal(0, reads);
        inventory.UsbError = Failure.None;
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        ready = false;
        monitor.RevokePreviews();
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        ready = true;
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
        monitor.SetAutomaticReading(false);
        Assert.Null(Card(monitor).Percent);
        await monitor.RefreshAsync(true);
        Assert.Equal(2, reads);
        monitor.SetAutomaticReading(true);
        await monitor.RefreshAsync();
        Assert.Equal(3, reads);
        Assert.Empty(monitor.Settings.ReadingChoices);
    }

    [Fact]
    public async Task ConfirmedChoiceResumesOnlyAfterRevalidationAndKeepsTheCurrentLease()
    {
        var d = Cable(false);
        Assert.False(d.AutoReadCandidate);
        inventory.Items = [d];
        await using var monitor = Monitor();
        await monitor.RefreshAsync(true);
        Assert.Equal(0, reads);
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Card(monitor))));
        await monitor.RefreshAsync();
        monitor.Suspend(PauseCause.ScreenLock);
        await monitor.ResumeAsync();
        Assert.Equal(1, reads);
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Card(monitor))));
        await monitor.RefreshAsync();
        var oldStop = PreviewIntent.From(Card(monitor));
        Assert.NotNull(monitor.ApplyPreview(Always(monitor)));
        Assert.Null(monitor.ApplyPreview(oldStop));
        Assert.Null(monitor.ApplyPreview(Always(monitor)));
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
        monitor.Suspend(PauseCause.Sleep);
        await monitor.ResumeAsync();
        Assert.Equal(3, reads);
        inventory.Remove(new(d.BusId));
        await monitor.RefreshAsync();
        Assert.Equal(4, reads);
        monitor.Configure(d.Id, new(Paused: true));
        await monitor.RefreshAsync(true);
        Assert.Equal(4, reads);
        monitor.Configure(d.Id, new());
        await monitor.RefreshAsync();
        Assert.Equal(5, reads);
        await using var next = Monitor(monitor.Settings with { AutomaticReading = false });
        inventory.Items = [d with { Interfaces = d.Interfaces!.Reverse()
            .Select(p => p with { HandleKey = "new-" + p.HandleKey }).ToArray() }];
        await next.RefreshAsync();
        Assert.Equal(6, reads);
        Assert.Equal(ReadingMode.Remembered, Card(next).Active.ReadingMode);
        await using var tool = Monitor(monitor.Settings, desktop: false);
        await tool.RefreshAsync(true);
        Assert.Equal(6, reads);
    }

    [Theory]
    [InlineData("revision")]
    [InlineData("model")]
    [InlineData("protocol")]
    [InlineData("layout")]
    [InlineData("report")]
    [InlineData("container")]
    [InlineData("identity")]
    public async Task ChangedFingerprintRetiresGrantBeforeAutomaticFallback(string field)
    {
        var d = Cable();
        inventory.Items = [d];
        await using var monitor = Monitor(new() { AutomaticReading = false });
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.ApplyPreview(Always(monitor)));
        await monitor.RefreshAsync();
        var old = PreviewIntent.From(Card(monitor));
        monitor.SetAutomaticReading(true);
        inventory.Items = [field switch
        {
            "model" => d with { Name = "other" },
            "protocol" => d with { BatteryProtocol = "Unrelated" },
            "container" => d with { ContainerHint = new string('C', 32) },
            "identity" => d with { ConfirmedIdentity = "different" },
            _ => d with { Interfaces = d.Interfaces!.Select(p => field switch
            {
                "revision" => p with { Revision = 2 },
                "report" => p with { DedicatedReport = 7 },
                _ => p with { InputLength = 41 }
            }).ToArray() }
        }];
        await monitor.RefreshAsync(true);
        Assert.Null(monitor.ApplyPreview(old));
        Assert.Equal(ReadingMode.Protected, Card(monitor).Active.ReadingMode);
        Assert.Null(Card(monitor).Percent);
        Assert.False(monitor.Settings.ReadingChoices[d.Id].Enabled);
        inventory.Items = [d];
        await using var next = Monitor(monitor.Settings);
        await next.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.NotNull(next.ApplyPreview(Always(next)));
        await next.RefreshAsync();
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task CannotRememberAmbiguousUnidentifiedOrSharedDevices()
    {
        var d = Cable();
        var shared = HidReplay.At(0x046d, 0xc548);
        foreach (var current in new[]
        {
            d with { ContainerHint = null }, d with { BatteryProtocol = null }, d with { UsbMatch = UsbMatch.Ambiguous },
            d with { Interfaces = [] }, d with { FixedReceiverRoles = true },
            d with { Key = new("raw", LinkKind.Cable) },
            shared with { Key = new(d.BusId, LinkKind.Receiver, 1), ContainerHint = d.ContainerHint, AutoReadCandidate = true }
        })
        {
            inventory.Items = [current];
            await using var monitor = Monitor();
            await monitor.RefreshAsync(true);
            Assert.False(Card(monitor).Active.CanRememberReading);
            Assert.Null(monitor.ApplyPreview(Always(monitor)));
            Assert.Empty(monitor.Settings.ReadingChoices);
        }
        Assert.Equal(0, reads);
    }

    [Theory]
    [InlineData(Failure.InvalidReport, 1)]
    [InlineData(Failure.Unsupported, 1)]
    public async Task FaultProtectionSurvivesRestartUntilExplicitConfirmation(Failure error, int attempts)
    {
        inventory.Items = [Cable()];
        failure = error;
        await using var monitor = Monitor();
        for (int i = 0; i < attempts; i++)
        {
            await monitor.RefreshAsync(true);
            Assert.Equal(i + 1, reads);
        }
        Assert.Equal(ReadingMode.Protected, Card(monitor).Active.ReadingMode);
        Assert.False(Card(monitor).Active.PreviewEnabled);
        Assert.False(monitor.HasDueReads());
        failure = Failure.None;
        await using var next = Monitor(monitor.Settings);
        await next.RefreshAsync(true);
        Assert.Equal(attempts, reads);
        Assert.NotNull(next.ApplyPreview(Always(next)));
        await next.RefreshAsync();
        Assert.Equal(68, Card(next).Percent);
    }

    [Fact]
    public async Task DenialDoesNotRevokePermissionOrCreateBackgroundPermissionRetries()
    {
        var device = Cable();
        inventory.Items = [device];
        failure = Failure.AccessDenied;
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        Assert.Empty(monitor.Settings.ReadingChoices);
        Assert.True(Card(monitor).Active.PreviewEnabled);
        await monitor.RefreshAsync(true);
        clock.Advance(60);
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        failure = Failure.None;
        inventory.Remove(new(device.BusId));
        await monitor.RefreshAsync();
        Assert.Equal(68, Card(monitor).Percent);
        Assert.Equal(2, reads);
    }

    [Theory]
    [InlineData(Failure.Timeout)]
    [InlineData(Failure.Unavailable)]
    [InlineData(Failure.SystemError)]
    [InlineData(Failure.AccessDenied)]
    public async Task PhysicalRemovalClearsOnlyTransientDelays(Failure reason)
    {
        var device = Cable();
        inventory.Items = [device];
        failure = reason;
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        await monitor.RefreshAsync(true);
        await monitor.RefreshAsync(true);
        int before = reads;
        Assert.Equal(reason == Failure.AccessDenied ? 1 : 3, before);
        inventory.Remove(new(device.BusId));
        failure = Failure.None;
        await monitor.RefreshAsync();
        Assert.Equal(before + 1, reads);
        Assert.Equal(68, Card(monitor).Percent);
    }

    [Theory]
    [InlineData(Failure.Timeout)]
    [InlineData(Failure.Unavailable)]
    [InlineData(Failure.SystemError)]
    public async Task TransientOutageRecoversAfterBackoffWithoutReauthorization(Failure reason)
    {
        inventory.Items = [Cable()];
        failure = reason;
        await using var monitor = Monitor();
        for (int i = 0; i < 4; i++) await monitor.RefreshAsync(true);
        Assert.Equal(3, reads);
        Assert.Empty(monitor.Settings.ReadingChoices);
        Assert.False(monitor.HasDueReads());
        failure = Failure.None;
        clock.Advance(61);
        await monitor.RefreshAsync();
        Assert.Equal(4, reads);
        Assert.Equal(68, Card(monitor).Percent);
        Assert.Equal(ReadStage.Complete, Card(monitor).Active.ReadStage);
    }

    [Fact]
    public async Task FailedCheckSurvivesProtectionInScopedReportOnly()
    {
        var device = Cable();
        inventory.Items = [device];
        var error = new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        var adapter = new TestBrand((_, _) => Task.FromResult(BatteryProtocols.ReadFailure(error)));
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var card = Card(monitor);
        Assert.Equal(ReadingMode.Protected, card.Active.ReadingMode);
        Assert.Equal(ReadStage.ReportLayout, card.Active.ReadStage);
        string Report(bool detailed) => DiagnosticReport.Create([card], new Version(10, 0), Failure.None,
            Failure.None, clock.GetUtcNow(), includeHardware: detailed);
        Assert.DoesNotContain("readStage", Report(false));
        Assert.Contains("ReportLayout", Report(true));
        Assert.DoesNotContain(device.Name, Report(true));
    }

    [Fact]
    public async Task BusyBackoffCannotBeBypassedByRefreshAndSuccessClearsFailures()
    {
        var d = Cable();
        inventory.Items = [d];
        failure = Failure.Busy;
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        var retry = await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.Equal(60, retry.SecondsLeft(d.Id));
        clock.Advance();
        foreach (var current in new[] { Failure.Timeout, Failure.Timeout, Failure.None, Failure.Timeout, Failure.Timeout })
        {
            failure = current;
            await monitor.RefreshAsync(true);
        }
        Assert.Equal(6, reads);
        Assert.True(Card(monitor).Active.PreviewEnabled);
        Assert.Empty(monitor.Settings.ReadingChoices);
    }

    [Fact]
    public async Task FullPreferenceTableCannotLeaveAutomaticRoutesRunningBehindAnOffSwitch()
    {
        var a = Cable();
        var b = a with { Key = new(new string('C', 32), LinkKind.Cable) };
        var c = a with { Key = new(new string('D', 32), LinkKind.Cable) };
        var prefs = new Preferences();
        const int limit = 500;
        for (int i = 0; i < limit - 1; i++)
            prefs.ReadingChoices[new ChannelKey($"{i:X32}", LinkKind.Usb).Id] = new(new string('F', 64), false);
        inventory.Items = [a, b, c];
        await using var monitor = Monitor(prefs);
        await monitor.RefreshAsync();
        Assert.Equal(3, reads);
        monitor.SetPreview(a.Id, false);
        monitor.SetPreview(b.Id, false);
        Assert.False(monitor.Settings.AutomaticReading);
        Assert.All(monitor.Snapshot(), card => Assert.False(card.Active.PreviewEnabled));
        await monitor.RefreshAsync(true);
        Assert.Equal(3, reads);
        Assert.Equal(limit, monitor.Settings.ReadingChoices.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevokedWatcherStillAllowsPermanentStopWithoutReading(bool reviewed)
    {
        var d = Cable(reviewed);
        inventory.Items = [d];
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        if (!reviewed) Assert.NotNull(monitor.ApplyPreview(Always(monitor)));
        ready = false;
        monitor.RevokePreviews();
        Assert.False(Card(monitor).Active.PreviewEnabled);
        var stop = PreviewIntent.From(Card(monitor));
        Assert.False(stop.Enable);
        Assert.NotNull(monitor.ApplyPreview(stop));
        ready = true;
        await monitor.RefreshAsync(true);
        Assert.False(Card(monitor).Active.PreviewEnabled);
        Assert.False(monitor.Settings.ReadingChoices[d.Id].Enabled);
        Assert.Equal(reviewed ? 1 : 0, reads);
    }

    [Fact]
    public async Task AnOptOutForAnUnboundUsbDeviceIsNotLostWhenItBecomesAWiredRule()
    {
        var d = Cable();
        var old = new ChannelKey(d.BusId, LinkKind.Usb).Id;
        var prefs = new Preferences();
        prefs.Last[old] = [new(clock.Cell(42), clock.GetUtcNow())];
        prefs.ReadingChoices[old] = new(new string('F', 64), false);
        inventory.Items = [d];
        await using var monitor = Monitor(prefs);
        await monitor.RefreshAsync(true);
        Assert.Equal(0, reads);
        Assert.Equal(ReadingMode.Protected, Card(monitor).Active.ReadingMode);
        Assert.Null(Card(monitor).Percent);
        Assert.False(monitor.Settings.ReadingChoices[old].Enabled);
        Assert.True(monitor.Settings.ReadingChoices[d.Id].Protected);
        Assert.Empty(monitor.Settings.Groups);
        Assert.Equal(42, Assert.Single(monitor.Settings.Last[old]).Value.Percent);
        Assert.NotNull(monitor.ApplyPreview(Always(monitor)));
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        await using var next = Monitor(monitor.Settings);
        await next.RefreshAsync();
        Assert.Equal(2, reads);
        Assert.Equal(ReadingMode.Remembered, Card(next).Active.ReadingMode);
    }

    [Fact]
    public async Task ChangedConnectionClassRetiresTheOldGrantEvenIfThatClassComesBack()
    {
        var d = Cable();
        var old = d with { Key = new(d.BusId, LinkKind.Usb), BatteryProtocol = "StandardHid",
            UsbMatch = UsbMatch.Unknown, StandardBatteryPreview = true, AutoReadCandidate = false };
        inventory.Items = [old];
        await using var monitor = Monitor();
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.ApplyPreview(Always(monitor)));
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        inventory.Items = [d];
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.True(monitor.Settings.ReadingChoices[old.Id].Protected);
        Assert.True(monitor.Settings.ReadingChoices[d.Id].Protected);
        inventory.Items = [old];
        await using var next = Monitor(monitor.Settings);
        await next.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.Equal(ReadingMode.Protected, Card(next).Active.ReadingMode);
    }

    [Fact]
    public async Task AStopDoesNotBlockTheSameModelOnAnotherBus()
    {
        var d = Cable();
        var prefs = new Preferences();
        var old = new ChannelKey(new string('C', 32), LinkKind.Usb).Id;
        prefs.ReadingChoices[old] = new(new string('F', 64), false);
        inventory.Items = [d];
        await using var monitor = Monitor(prefs);
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.Equal(ReadingMode.Automatic, Card(monitor).Active.ReadingMode);
        Assert.False(Assert.Single(monitor.Settings.ReadingChoices).Value.Enabled);
    }

    [Fact]
    public async Task ReclassifyingBoundUsbRequiresNewPermission()
    {
        var d = Cable();
        var old = new ChannelKey(d.BusId, LinkKind.Usb).Id;
        var prefs = new Preferences();
        prefs.Groups[old] = "bound";
        prefs.ReadingChoices[old] = new(new string('F', 64), false);
        inventory.Items = [d];
        await using var monitor = Monitor(prefs);
        await monitor.RefreshAsync(true);
        Assert.Equal(0, reads);
        Assert.Equal(ReadingMode.Protected, Card(monitor).Active.ReadingMode);
        Assert.True(monitor.Settings.ReadingChoices[d.Id].Protected);
    }

    [Fact]
    public async Task RestoreOnlyTheChosenBoundInterfaceWhileBluetoothRemainsActive()
    {
        var cable = Cable();
        var peer = new Endpoint(new("ble", LinkKind.BluetoothLE), "Peer", DeviceKind.Mouse, LinkState.Online);
        var settings = new Preferences();
        settings.Groups[cable.Id] = settings.Groups[peer.Id] = peer.Id;
        inventory.Items = [peer, cable];
        var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var adapter = new TestBrand((device, _) =>
        {
            requests.Enqueue(device.Id);
            return Task.FromResult(Observation.Report(clock.Cell(device == peer ? 72 : 45,
                source: device == peer ? Origin.Gatt : Origin.VendorHid)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], settings, clock, automaticReadReady: () => ready);
        await monitor.RefreshAsync(true);
        Assert.Equal(cable.Id, Card(monitor).Device.Id);
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Card(monitor))));
        Assert.Equal(72, Card(monitor).Percent);
        var starts = PreviewIntent.OtherStarts(Card(monitor)).ToArray();
        var once = Assert.Single(starts, action => !action.Remember);
        var keep = Assert.Single(starts, action => action.Remember);
        Assert.Equal(cable.Id, once.Channel);
        Assert.Null(monitor.ApplyPreview(keep with { Channel = peer.Id }));
        Assert.Null(monitor.ApplyPreview(once with { Slot = 1 }));
        Assert.Null(monitor.ApplyPreview(once with { Group = cable.Id }));
        ready = false;
        Assert.Null(monitor.ApplyPreview(once));
        ready = true;
        Assert.NotNull(monitor.ApplyPreview(once));
        Assert.False(monitor.Settings.ReadingChoices[cable.Id].Enabled);
        Assert.Null(monitor.ApplyPreview(keep));
        var promote = Assert.Single(PreviewIntent.OtherStarts(Card(monitor)));
        Assert.True(promote.Remember);
        Assert.NotNull(monitor.ApplyPreview(promote));
        Assert.True(monitor.Settings.ReadingChoices[cable.Id].Enabled);
        Assert.Single(monitor.Settings.ReadingChoices);
        requests.Clear();
        await monitor.RefreshAsync(true, peer.Id, cable.Id);
        Assert.Equal([cable.Id], requests);
        Assert.Equal(45, Card(monitor).Percent);
        Assert.Equal(72, Card(monitor).Channels.Single(c => c.Device.Id == peer.Id).Percent);
        Assert.Null(monitor.ApplyPreview(promote));
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Card(monitor))));
        var fresh = Assert.Single(PreviewIntent.OtherStarts(Card(monitor)), a => a.Remember);
        inventory.Remove(new(cable.BusId));
        Assert.Null(monitor.ApplyPreview(fresh));
        await monitor.RefreshAsync();
        Assert.Null(monitor.ApplyPreview(fresh));
        Assert.NotNull(monitor.ApplyPreview(Assert.Single(PreviewIntent.OtherStarts(Card(monitor)), a => a.Remember)));
    }

    [Fact]
    public async Task BoundInactiveConnectionHasIndependentStopWithStaleClickProtection()
    {
        var d = Cable();
        var peer = new Endpoint(new("ble", LinkKind.Bluetooth), "Peer", DeviceKind.Keyboard, LinkState.Online);
        var prefs = new Preferences();
        prefs.Groups[d.Id] = prefs.Groups[peer.Id] = peer.Id;
        inventory.Items = [d, peer];
        failure = Failure.Busy;
        await using var monitor = Monitor(prefs);
        await monitor.RefreshAsync();
        failure = Failure.None;
        await monitor.RefreshAsync(true);
        Assert.Equal(peer.Id, Card(monitor).Device.Id);
        var stop = Assert.Single(PreviewIntent.OtherStops(Card(monitor)));
        Assert.Equal(d.Id, stop.Channel);
        Assert.Null(monitor.ApplyPreview(stop with { Enable = true }));
        inventory.Remove(new(d.BusId));
        await monitor.RefreshAsync();
        Assert.Null(monitor.ApplyPreview(stop));
        Assert.NotNull(monitor.ApplyPreview(Assert.Single(PreviewIntent.OtherStops(Card(monitor)))));
        Assert.False(monitor.Settings.ReadingChoices[d.Id].Enabled);
        Assert.Equal(68, Card(monitor).Percent);
    }
}
