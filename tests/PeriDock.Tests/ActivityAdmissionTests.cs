using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// In-memory transcripts. Never access a receiver or capture input content.
public sealed class ActivityAdmissionTests
{
    private static Endpoint Device(HidProfile p) => HidCatalog.Classify(CatalogTests.ApprovedFixture(p) with
    {
        Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32)
    });

    private static HidProfile X2 => HidCatalog.Profiles.Single(p => p.Model == "Pulsar X2 V2");
    private static byte[] Comp(byte op, byte value)
    {
        byte[] frame = new byte[17];
        frame[0] = 8;
        frame[1] = op;
        frame[5] = 2;
        frame[6] = value;
        frame[16] = unchecked((byte)(0x55 - frame.Sum(b => b)));
        return frame;
    }

    [Fact]
    public async Task ColdStartForcedRefreshAndLongIdleNeverSendTrafficEvenAfterSuccess()
    {
        // Generic single-status protocol replay. Typed sessions are exercised by
        // AutomaticSessionTests and never construct generic requests.
        var profiles = HidCatalog.Profiles.Where(p => AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Activity &&
            p.Protocol is not (HidProtocol.RazerFeature or HidProtocol.HidPlus)).ToArray();
        Assert.Equal(526, profiles.Length);
        foreach (var profile in profiles)
        {
            var endpoint = Device(profile);
            var clock = new Clock();
            var target = HidCatalog.Match(endpoint)!;
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            bool tier = target.Capabilities.HasFlag(Capability.Tier);
            HidReplay replay;
            if (profile.InputQuery) replay = new(SharedBatteryFrames.Reply(target, request, 67));
            else if (profile.Protocol == HidProtocol.CompX) replay = new(Comp(3, 1), Comp(4, 67));
            else if (profile.Protocol == HidProtocol.DriverCore || SharedBattery.IsFamily(profile.Protocol))
                replay = new(SharedBatteryFrames.Reply(target, request, 67));
            else if (profile.Protocol == HidProtocol.Aula8K)
            {
                Assert.Equal(HidExchange.Listen, request.Exchange);
                byte[] beat = new byte[64];
                beat[0] = 4;
                beat[1] = beat[3] = 0xaa;
                Assert.Throws<DeviceException>(() => request.FollowUp!(beat));
                beat[8] = 0xff;
                var actual = HidCatalog.Match(endpoint with { RespondingToInput = true })!;
                var direct = HidCatalog.Request(actual, StatusQuery.Battery);
                Assert.Equal(HidExchange.Output, direct.Exchange);
                Assert.Equal((byte)4, direct.ExpectedReport);
                Assert.Equal(request.FollowUp!(beat).Payload, direct.Payload);
                var frame = direct.Payload;
                frame[8] = 67;
                frame[9] = 2;
                Assert.Equal(Failure.InvalidReport, BoardStatus.Decode(actual, frame, clock.GetUtcNow()).Error);
                frame[9] = 0;
                replay = new(frame);
            }
            else
            {
                var frame = request.Payload;
                frame[profile.Pid == 0x18b4 ? 7 : 5] = tier ? (byte)3 : (byte)67;
                replay = new(frame);
            }
            await using var monitor = new DeviceMonitor(new Inventory(endpoint), [new HidBatteryAdapter(replay, clock)],
                new(), clock, automaticReadReady: () => true);
            for (int i = 0; i < 4; i++)
            {
                await monitor.RefreshAsync(true);
                clock.Advance(60);
                await monitor.CheckReceiverLinksAsync(true);
                await monitor.ConfirmPendingAsync();
                Assert.False(monitor.HasDueReads());
            }
            Assert.Empty(replay.Queries);
            var hint = Assert.Single(monitor.ReceiverActivityTargets());
            Assert.False(monitor.RequestReceiverWake(hint with { InterfaceKey = "another" }));
            Assert.True(monitor.RequestReceiverWake(hint));
            Assert.False(monitor.RequestReceiverWake(hint));
            await monitor.CheckReceiverLinksAsync(false);
            Assert.Empty(replay.Queries);
            clock.AdvanceSeconds(1);
            await monitor.CheckReceiverLinksAsync(false);
            var row = Assert.Single(monitor.Snapshot());
            if (tier)
            {
                Assert.Null(row.Percent);
                Assert.Equal(BatteryTier.High, Assert.Single(row.Active.Current).Value.Tier);
            }
            else Assert.Equal(profile.Protocol == HidProtocol.VaxeePower ? 65 : 67, row.Percent);
            Assert.Empty(monitor.ReceiverActivityTargets());
            Assert.Equal(TimeSpan.FromMinutes(profile.Kind == DeviceKind.Keyboard ? 15 : 3), monitor.NextReceiverCheckDelay());
            clock.AdjustClock(300);
            Assert.False(monitor.RequestReceiverWake(hint));
            clock.Advance(60);
            await monitor.RefreshAsync(true);
            await monitor.CheckReceiverLinksAsync(true);
            Assert.Single(monitor.ReceiverActivityTargets());
            Assert.False(monitor.HasDueReads());
            Assert.False(replay.Claimed);
            if (profile.Protocol == HidProtocol.CompX && !profile.InputQuery)
                Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], replay.Queries);
            else Assert.Equal([StatusQuery.Battery], replay.Queries);
        }
    }

    [Fact]
    public async Task ExpiredHintsSessionReplacementAndSleepingChildCannotStartBatteryRequest()
    {
        var device = Device(X2);
        var inventory = new Inventory(device);
        var clock = new Clock();
        var replay = new HidReplay(Comp(3, 0), Comp(3, 1), Comp(4, 67));
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(replay, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.False(monitor.RequestReceiverWake(first, 3000));
        Assert.True(monitor.RequestReceiverWake(first, 2100));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Empty(replay.Queries);
        Assert.True(monitor.RequestReceiverWake(first));
        clock.AdvanceSeconds(4);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Empty(replay.Queries);
        Assert.True(monitor.RequestReceiverWake(first));
        inventory.Items = [];
        await monitor.RefreshAsync();
        inventory.Items = [device];
        await monitor.RefreshAsync();
        Assert.False(monitor.RequestReceiverWake(first));
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([StatusQuery.ReceiverLink], replay.Queries);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(20);
        await monitor.RefreshAsync();
        Assert.Equal([StatusQuery.ReceiverLink], replay.Queries);
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.ReceiverLink, StatusQuery.Battery], replay.Queries);
    }

    [Fact]
    public async Task AccessDeniedNeedsExplicitRearmAndFreshActivityEvenAfterRemembering()
    {
        var device = Device(X2);
        var clock = new Clock();
        int reads = 0;
        var adapter = new TestBrand((e, _) =>
        {
            Assert.True(e.RespondingToInput);
            return Task.FromResult(++reads == 1 ? Observation.Fault(Failure.AccessDenied)
                : Observation.Report(clock.Cell(62)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Assert.Single(monitor.Snapshot()))));
        Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(Assert.Single(monitor.Snapshot())) with { Remember = true }));
        await monitor.RefreshAsync(true);
        Assert.Equal(ReadingMode.Remembered, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
        Assert.Equal(0, reads);
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(1, reads);
        Assert.True(Assert.Single(monitor.Snapshot()).Active.ActivityCooling);
        await monitor.RefreshAsync(true);
        clock.Advance(60);
        await monitor.RefreshAsync();
        Assert.False(Assert.Single(monitor.Snapshot()).Active.ActivityCooling);
        Assert.Empty(monitor.ReceiverActivityTargets());
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task StaleBoundRadioDoesNotDisarmTheSecondPointer()
    {
        var first = Device(X2);
        var next = Device(HidCatalog.Profiles.Single(p => p.Vid == 0x0b05 && p.Pid == 0x19f4));
        var second = next with { Key = new(new string('C', 32), LinkKind.Receiver, 1),
            ContainerHint = new string('D', 32), Interfaces = next.Interfaces!.Select(p =>
                p with { HandleKey = "B-" + p.HandleKey }).ToArray() };
        var clock = new Clock();
        var adapter = new TestBrand((e, _) => Task.FromResult(Observation.Report(clock.Cell(e.Id == first.Id ? 67 : 49))));
        await using var monitor = new DeviceMonitor(new Inventory(first, second), [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(first.Id, second.Id));
        await monitor.RefreshAsync();
        Assert.True(monitor.RequestReceiverWake(monitor.ReceiverActivityTargets().Single(t => t.InterfaceKey == "pointer")));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(30);
        Assert.True(monitor.RequestReceiverWake(monitor.ReceiverActivityTargets().Single(t => t.InterfaceKey == "B-pointer")));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(49, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task SharedInputSourceIsExplainedWithoutAuthorizingEitherReceiver()
    {
        var first = Device(X2);
        var next = Device(HidCatalog.Profiles.Single(p => p.Vid == 0x0b05 && p.Pid == 0x19f4));
        var second = next with { Key = new(new string('C', 32), LinkKind.Receiver, 1),
            ContainerHint = new string('D', 32) };
        var clock = new Clock();
        int reads = 0;
        var adapter = new TestBrand((_, _) => { reads++; return Task.FromResult(Observation.Report(clock.Cell(67))); });
        await using var monitor = new DeviceMonitor(new Inventory(first, second), [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        await monitor.RefreshAsync(true);
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.All(cards, c => Assert.Equal(ActivityIssue.SourceUnclear, c.Active.ActivityProblem));
        Assert.Empty(monitor.ReceiverActivityTargets());
        Assert.Equal(0, reads);
    }

    [Fact]
    public void SharedIdOrTwoPointersDoNotGrantAutomaticAccess()
    {
        var device = Device(X2);
        var ports = device.Interfaces!;
        Assert.True(device.AutoReadCandidate);
        var sibling = HidCatalog.Classify(device with { Name = "X2H Mini" });
        Assert.True(sibling.AutoReadCandidate);
        Assert.True(HidCatalog.Match(sibling)!.InputQuery);
        Assert.False(HidCatalog.Match(device)!.InputQuery);
        Assert.False(HidCatalog.Classify(device with { Name = "Another X2H" }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(device with { Interfaces = [.. ports, ports[^1] with
            { HandleKey = "extra" }] }).AutoReadCandidate);
    }

    [Fact]
    public void MissingLevelsCannotSpeedUpSensitiveReceivers()
    {
        var keyboard = HidReplay.At(0x3554, 0xfa09);
        var mouse = HidCatalog.Profiles.First(p => p.Protocol == HidProtocol.RazerFeature && p.Link == LinkKind.Receiver);
        Assert.Equal(TimeSpan.FromMinutes(32), PollPolicy.Next(keyboard, Failure.Pending, 1, false));
        Assert.Equal(TimeSpan.FromMinutes(32), PollPolicy.Next(keyboard, Failure.Disconnected, 1, false));
        Assert.Equal(TimeSpan.FromMinutes(3), PollPolicy.Next(Device(mouse), Failure.Pending, 1, false));
        Assert.Equal(TimeSpan.FromMinutes(3), PollPolicy.Next(Device(X2), Failure.Pending, 1, false));
    }
}
