using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic transcripts only. Query and push frames share the interface, never permission.
public sealed class PushBatteryTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch.AddDays(2);

    private sealed class Listener : IStatusTransport, IPassiveHidTransport, IStatusSubscription
    {
        private readonly TaskCompletionSource<Failure> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Failure> Completion => closed.Task;
        public Endpoint? ListeningTo;
        public Action<Observation>? Publish;
        public int Queries;
        public int Subscriptions;

        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            Queries++;
            throw new InvalidOperationException("Read-only session queried a device");
        }

        public IStatusSubscription Listen(Endpoint endpoint, Action<Observation> update, TimeProvider time, CancellationToken token)
        {
            Subscriptions++;
            ListeningTo = endpoint;
            Publish = update;
            return this;
        }

        public ValueTask DisposeAsync()
        {
            closed.TrySetResult(Failure.None);
            return ValueTask.CompletedTask;
        }
    }

    private static Endpoint Device(int vid, int pid)
    {
        var device = HidReplay.At((ushort)vid, (ushort)pid, vid == 0x3434 ? "Keychron M6 8K" : null);
        if (vid == 0x3434)
        {
            var mouse = new HidInterface("pointer", 0x3434, 0xd028, device.Interfaces![0].Revision, 0, 1, 2, 8, 0, 0);
            device = HidCatalog.Classify(device with { Interfaces = [.. device.Interfaces, mouse] });
        }
        Assert.Equal(AutomaticReadTrigger.Push, device.AutomaticTrigger);
        return device with { ListenOnly = true, Method = BatteryMethod.PassiveReport };
    }

    private static byte[] Report(string prefix)
    {
        var data = new byte[64];
        Convert.FromHexString(prefix).CopyTo(data, 0);
        if (data[0] == 2)
            for (int i = 0; i < 62; i++) data[62] ^= data[i];
        return data;
    }

    [Theory]
    [InlineData(0x03f0, 0x0ac1, "FB1300285F")]
    [InlineData(0x3837, 0x6011, "55AA0100030004220128")]
    [InlineData(0x1532, 0x057a, "0202600000000500008021020128")]
    [InlineData(0x3434, 0xd028, "B6E201010028")]
    public async Task DefaultDesktopOnlySubscribesAndHonorsOptOutAcrossRestart(int vid, int pid, string prefix)
    {
        var source = Device(vid, pid);
        var device = HidCatalog.Classify(source with
        {
            Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32)
        });
        Assert.False(device.ListenOnly);
        var clock = new Clock();
        await using var transport = new Listener();
        DeviceMonitor Open(Preferences settings) => new(new Inventory(device),
            [new HidBatteryAdapter(transport, clock)], settings, clock, automaticReadReady: () => true);
        Preferences saved;
        await using (var monitor = Open(new()))
        {
            await monitor.RefreshAsync();
            var listening = Assert.IsType<Endpoint>(transport.ListeningTo);
            Assert.True(listening.ListenOnly);
            Assert.Equal(BatteryMethod.PassiveReport, listening.Method);
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            var target = HidCatalog.Match(listening)!;
            transport.Publish!(PassiveStatus.Decode(target, Report(prefix), clock.GetUtcNow()));
            Assert.Equal(40, Assert.Single(monitor.Snapshot()).Percent);
            transport.Publish(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
            for (int i = 0; i < 3; i++)
            {
                clock.AdvanceSeconds(60);
                await monitor.RefreshAsync(true);
            }
            var waiting = Assert.Single(monitor.Snapshot());
            Assert.Null(waiting.Percent);
            Assert.Equal(ReadingMode.Automatic, waiting.Active.ReadingMode);
            var upgrade = PreviewIntent.From(waiting) with { Enable = true, Remember = true };
            Assert.Null(monitor.ApplyPreview(upgrade));
            Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(waiting)));
            saved = monitor.Settings;
        }
        Assert.True(transport.Completion.IsCompletedSuccessfully);
        await using var next = Open(saved);
        await next.RefreshAsync(true);
        Assert.Equal(ReadingMode.Disabled, Assert.Single(next.Snapshot()).Active.ReadingMode);
        Assert.Equal(1, transport.Subscriptions);
        Assert.Equal(0, transport.Queries);
        await using var restoredTransport = new Listener();
        await using var restored = new DeviceMonitor(new Inventory(device),
            [new HidBatteryAdapter(restoredTransport, clock)], saved, clock, automaticReadReady: () => true);
        await restored.RefreshAsync();
        Assert.NotNull(restored.ApplyPreview(PreviewIntent.From(Assert.Single(restored.Snapshot())) with { Remember = true }));
        await restored.RefreshAsync(true);
        Assert.True(Assert.Single(restored.Snapshot()).Device.ListenOnly);
        Assert.Equal(1, restoredTransport.Subscriptions);
        Assert.Equal(0, restoredTransport.Queries);
    }

    [Theory]
    [InlineData(0x03f0, 0x0ac1, "FB1300285F", "510228001A00", 40, ChargeState.Unknown)]
    [InlineData(0x3837, 0x6011, "55AA010103000422014065", "55AA01000300010B01C300", 64, ChargeState.NotCharging)]
    [InlineData(0x3837, 0x6011, "55AA01000300042201C300", "55AA01000300010B01C300", 67, ChargeState.Charging)]
    [InlineData(0x1532, 0x057a, "0202600000000500008021020137", "0202600000000500008021010137", 55, ChargeState.Unknown)]
    [InlineData(0x3434, 0xd028, "B6E201010055", "B406", 85, ChargeState.NotCharging)]
    public async Task PushAndManualFramesNeverShareAnOutputPath(int vid, int pid, string push, string reply,
        int level, ChargeState charge)
    {
        var endpoint = Device(vid, pid);
        var target = HidCatalog.Match(endpoint)!;
        Assert.True(target.PushOnly);
        Assert.True(PushBattery.Supports(target));
        var listen = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Listen, listen.Exchange);
        Assert.Empty(listen.Payload);
        Assert.Null(listen.FollowUp);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var frame = Report(push);
        Assert.True(listen.IsReply(frame));
        Assert.False(listen.IsReply(Report(reply)));
        Assert.False(listen.IsReply(frame.AsMemory(0, 63)));
        Assert.Empty(PassiveStatus.Decode(target, Report(reply), At).Cells);
        var cell = Assert.Single(PassiveStatus.Decode(target, frame, At).Cells);
        Assert.Equal(level, cell.Percent);
        Assert.Equal(charge, cell.Charge);
        Assert.Equal(Origin.PassiveHid, cell.Source);
        Assert.Equal(At, cell.SampledAt);
        var transport = new HidReplay();
        Assert.Equal(Failure.Unsupported, (await transport.ReadAsync(endpoint)).Error);
        Assert.Empty(transport.Queries);
        Assert.False(transport.Claimed);

        var manual = HidCatalog.Match(endpoint with { ListenOnly = false })!;
        Assert.False(manual.PushOnly);
        Assert.Equal(HidExchange.Output, HidCatalog.Request(manual, StatusQuery.Battery).Exchange);
        Assert.Empty(PassiveStatus.Decode(manual, frame, At).Cells);
    }

    [Theory]
    [InlineData(0x03f0, 0x0ac1, "4502")]
    [InlineData(0x03f0, 0x0ac1, "FB0901")]
    [InlineData(0x03f0, 0x0ac1, "FB0A00")]
    [InlineData(0x03f0, 0x0ac1, "FB0A01")]
    [InlineData(0x03f0, 0x0ac1, "FB13006501")]
    [InlineData(0x03f0, 0x0ac1, "FB13003701", false)]
    [InlineData(0x3837, 0x6011, "55AA010103000422014064")]
    [InlineData(0x3837, 0x6011, "55AA01000300042200C300")]
    [InlineData(0x3837, 0x6011, "55AA01000300042201FF00")]
    [InlineData(0x1532, 0x057a, "02026000000005000080210201FF")]
    [InlineData(0x1532, 0x057a, "020260000000050000802A020101")]
    [InlineData(0x3434, 0xd028, "B6E201000055")]
    [InlineData(0x3434, 0xd028, "B6E202010055")]
    [InlineData(0x3434, 0xd028, "B6E201010255")]
    [InlineData(0x3434, 0xd028, "B6E201010165")]
    public void NonBatteryEventsAndInvalidReportsCannotRefreshPower(int vid, int pid, string payload,
        bool validIdentity = true)
    {
        var target = HidCatalog.Match(Device(vid, pid))!;
        if (!validIdentity) target = target with { Collection = target.Collection with { Pid = 1 } };
        Assert.Empty(PassiveStatus.Decode(target, Report(payload), At).Cells);
    }

    [Fact]
    public void ASharedProtocolCannotSilentlyExpandTheReviewedProductOrCollectionSet()
    {
        var reviewed = HidCatalog.Profiles.Where(p => PushBattery.Supports(p)).ToArray();
        Assert.Equal(4, reviewed.Length);
        foreach (var profile in reviewed)
        {
            Assert.False(PushBattery.Supports(profile with { ReviewedForAutomatic = false }));
            Assert.False(PushBattery.Supports(profile with { Products = ["different model"] }));
            Assert.False(PushBattery.Supports(profile with { Model = "similar device" }));
            Assert.False(PushBattery.Supports(profile with { Channel = profile.Channel with { Interface = 9 } }));
            Assert.False(PushBattery.Supports(profile with { Companion = profile.Channel }));
            Assert.False(PushBattery.Supports(profile with { Link = LinkKind.Cable }));
            var target = HidCatalog.Match(Device(profile.Vid, profile.Pid))!;
            var wrongPort = target with { Collection = target.Collection with { Interface = 9 } };
            Assert.Throws<DeviceException>(() => HidCatalog.Request(wrongPort, StatusQuery.Battery));
        }
    }

    [Fact]
    public void BlackSharkStatusRequiresAValidChecksumAndTheCorrectEdition()
    {
        var frame = Report("0202600000000500008021020137");
        var target = HidCatalog.Match(Device(0x1532, 0x057a))!;
        frame[62] ^= 0x40;
        Assert.Equal(Failure.InvalidReport, PassiveStatus.Decode(target, frame, At).Error);
        var ps = HidCatalog.Match(HidReplay.At(0x1532, 0x101e))! with { PushOnly = true };
        Assert.Throws<DeviceException>(() => HidCatalog.Request(ps, StatusQuery.Battery));
    }

    [Fact]
    public void SharedKeychronNameAndMixedInputCollectionsDoNotGrantPermission()
    {
        var input = Device(0x3434, 0xd028);
        var keyboard = input.Interfaces![^1] with { Usage = 6, HandleKey = "keyboard" };
        foreach (var invalid in new[]
        {
            input with { Name = "Keychron Ultra-Link 8K" },
            input with { Interfaces = [.. input.Interfaces, keyboard] },
            input with { Interfaces = [.. input.Interfaces, keyboard with { Usage = 2 }] }
        })
            Assert.False(HidCatalog.Match(invalid)?.PushOnly ?? false);
    }
}
