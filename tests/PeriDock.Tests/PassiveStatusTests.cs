using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class PassiveStatusTests
{
    private sealed class Pipe : IStatusSubscription
    {
        public readonly TaskCompletionSource<Failure> Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Failure> Completion => Finished.Task;
        public ValueTask DisposeAsync()
        {
            Finished.TrySetResult(Failure.None);
            Closed.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class PassiveTransport : IStatusTransport, IPassiveHidTransport
    {
        public List<Pipe> Pipes { get; } = [];
        public Action<Observation>? Send;
        public int Queries;
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            Queries++;
            throw new InvalidOperationException("A listener must not query");
        }

        public IStatusSubscription Listen(Endpoint endpoint, Action<Observation> update, TimeProvider time, CancellationToken token)
        {
            var pipe = new Pipe();
            Pipes.Add(pipe);
            Send = update;
            return pipe;
        }
    }

    [Theory]
    [InlineData(0x3837, 0x600a, "55653202")]
    [InlineData(0x3837, 0x600d, "55653202")]
    [InlineData(0x7768, 0x6426, "06FA030000033200")]
    public async Task AutomaticRadioSubscriptionsSurviveSilenceAndRefreshWithoutAQuery(ushort vid, ushort pid,
        string report)
    {
        var clock = new Clock();
        var source = HidReplay.At(vid, pid);
        var device = source with
        {
            Key = source.Key with { Instance = new string('A', 32) }, ContainerHint = new string('B', 32)
        };
        var transport = new PassiveTransport();
        await using var monitor = new DeviceMonitor(new Inventory(device), [new HidBatteryAdapter(transport, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Single(transport.Pipes);
        Assert.Equal(ReadingMode.Automatic, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
        var target = HidCatalog.Match(device)!;
        byte[] data = new byte[64];
        Convert.FromHexString(report).CopyTo(data, 0);
        transport.Send!(PassiveStatus.Decode(target, data, clock.GetUtcNow()));
        Assert.Equal(50, Assert.Single(monitor.Snapshot()).Percent);
        clock.AdvanceSeconds((int)PassiveStatus.QuietInterval(target).TotalSeconds);
        transport.Send(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        clock.AdvanceSeconds(1);
        transport.Send(PassiveStatus.Decode(target, data, clock.GetUtcNow()));
        Assert.Equal(50, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Single(transport.Pipes);
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task PassiveDataReceivedBeforeSilenceCannotRestoreTheCardAfterItWentQuiet()
    {
        var clock = new Clock();
        var device = HidReplay.At(0x24ae, 0x1414);
        var transport = new PassiveTransport();
        await using var monitor = new DeviceMonitor(new Inventory(device), [new HidBatteryAdapter(transport, clock)],
            new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(device.Id, true);
        await monitor.RefreshAsync(true);
        var send = transport.Send!;
        send(Observation.Report(clock.Cell(60, source: Origin.PassiveHid)));
        clock.AdvanceSeconds(5);
        var delayed = Observation.Report(clock.Cell(4, source: Origin.PassiveHid));
        clock.AdvanceSeconds(30);
        send(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
        send(delayed);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        send(Observation.Report(clock.Cell(60, source: Origin.PassiveHid)));
        Assert.Equal(60, Assert.Single(monitor.Snapshot()).Percent);
        send(Observation.Fault(Failure.Disconnected, LinkState.Offline));
        clock.AdjustClock(-45);
        send(Observation.Report(clock.Cell(56, source: Origin.PassiveHid)));
        Assert.Equal(56, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Single(transport.Pipes);
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task ReplugDoesNotBypassBusyReceiverCooldown()
    {
        var clock = new Clock();
        var device = HidReplay.At(0x24ae, 0x1414);
        device = device with { Key = device.Key with { Instance = new string('A', 32) }, ContainerHint = new string('B', 32) };
        var inventory = new Inventory(device);
        var transport = new PassiveTransport();
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(transport, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var pipe = Assert.Single(transport.Pipes);
        pipe.Finished.TrySetResult(Failure.Busy);
        await pipe.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        for (int i = 0; i < 2; i++)
        {
            inventory.Remove(new(device.BusId));
            clock.AdvanceSeconds(2);
            await monitor.RefreshAsync(true);
            Assert.Single(transport.Pipes);
        }
        clock.Advance();
        await monitor.RefreshAsync();
        Assert.Equal(2, transport.Pipes.Count);
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task ReplugRestoresAnAutomaticListenerWithoutReopeningAnUnchangedBrokenPipe()
    {
        var clock = new Clock();
        var device = HidReplay.At(0x24ae, 0x1414);
        device = device with { Key = device.Key with { Instance = new string('A', 32) }, ContainerHint = new string('B', 32) };
        var inventory = new Inventory(device);
        var transport = new PassiveTransport();
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(transport, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var old = transport.Send!;
        old(Observation.Report(clock.Cell(61, source: Origin.PassiveHid)));
        var first = Assert.Single(transport.Pipes);
        first.Finished.TrySetResult(Failure.Disconnected);
        await first.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        Assert.Single(transport.Pipes);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);

        inventory.Remove(new(device.BusId));
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync();
        Assert.Equal(2, transport.Pipes.Count);
        old(Observation.Report(clock.Cell(5, source: Origin.PassiveHid)));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        transport.Send!(Observation.Report(clock.Cell(61, source: Origin.PassiveHid)));
        Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task DesktopListensWithoutQueryAndInvalidStreamStaysOffAfterReplug()
    {
        var clock = new Clock();
        var d = HidReplay.At(0x24ae, 0x1414);
        d = d with { Key = d.Key with { Instance = new string('A', 32) }, ContainerHint = new string('B', 32) };
        Assert.True(d.AutoReadCandidate);
        var inventory = new Inventory(d);
        var transport = new PassiveTransport();
        var adapter = new HidBatteryAdapter(transport, clock);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        await monitor.RefreshAsync(true);
        var first = Assert.Single(transport.Pipes);
        var old = transport.Send!;
        for (int i = 0; i < 3; i++)
            old(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
        Assert.True(Assert.Single(monitor.Snapshot()).Active.PreviewEnabled);
        old(Observation.Report(clock.Cell(72, source: Origin.PassiveHid)));
        Assert.Equal(72, Assert.Single(monitor.Snapshot()).Percent);
        monitor.Suspend(PauseCause.ScreenLock);
        await first.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await monitor.ResumeAsync();
        old(Observation.Report(clock.Cell(40, source: Origin.PassiveHid)));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(2, transport.Pipes.Count);
        var current = transport.Pipes[1];
        current.Finished.TrySetResult(Failure.InvalidReport);
        await current.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        inventory.Remove(new(d.BusId));
        await monitor.RefreshAsync(true);
        Assert.Equal(ReadingMode.Protected, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
        Assert.Equal(2, transport.Pipes.Count);
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task OnlyOneListenerIsOwnedAcrossRefreshAndLateReportsAreIgnoredOnEveryStop()
    {
        var clock = new Clock();
        var d = HidReplay.At(0x24ae, 0x1414);
        var inventory = new Inventory(d);
        var transport = new PassiveTransport();
        var adapter = new HidBatteryAdapter(transport, clock);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.Empty(transport.Pipes);
        monitor.SetPreview(d.Id, true);
        await monitor.RefreshAsync(true);
        var first = Assert.Single(transport.Pipes);
        var notify = transport.Send!;
        Assert.Equal(Failure.Pending, Assert.Single(monitor.Snapshot()).Active.Error);
        notify(Observation.Report(clock.Cell(72, source: Origin.PassiveHid)));
        Assert.Equal(72, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(60);
        Assert.False(monitor.HasDueReads());
        await monitor.RefreshAsync(true);
        Assert.Single(transport.Pipes);
        notify(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        notify(Observation.Report(clock.Cell(60, source: Origin.PassiveHid)));
        Assert.Equal(60, Assert.Single(monitor.Snapshot()).Percent);
        monitor.SetPreview(d.Id, false);
        await first.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        notify(Observation.Report(clock.Cell(20)));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        monitor.SetPreview(d.Id, true);
        await monitor.RefreshAsync(true);
        Assert.Equal(2, transport.Pipes.Count);
        var other = transport.Pipes[1];
        other.Finished.TrySetResult(Failure.Disconnected);
        await other.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(Assert.Single(monitor.Snapshot()).Active.PreviewEnabled);
        await monitor.RefreshAsync(true);
        Assert.Equal(2, transport.Pipes.Count);
        monitor.SetPreview(d.Id, true);
        await monitor.RefreshAsync(true);
        var third = transport.Pipes[2];
        inventory.Items = [];
        await monitor.RefreshAsync();
        await third.Closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(0, transport.Queries);
    }

    [Fact]
    public async Task NeverSubscribeOnAnActiveProtocolEvenWithForgedListenFlag()
    {
        var transport = new PassiveTransport();
        await using var adapter = new HidBatteryAdapter(transport, new Clock());
        var forged = HidReplay.At(0x320f, 0x22a0) with { ListenOnly = true };
        Assert.Null(await adapter.SubscribeAsync(forged, _ => { }, default));
        Assert.Null(await adapter.SubscribeAsync(HidReplay.At(0x24ae, 0x1414) with { PreviewProtocol = false },
            _ => { }, default));
        Assert.Empty(transport.Pipes);
    }

    [Theory]
    [InlineData(0x0030, 3)]
    [InlineData(0x0021, 4)]
    public async Task G9UsesExplicitLinkAndNeverInterpretsSoundFieldsAsPower(int pid, int version)
    {
        var d = HidReplay.At(0x38a6, (ushort)pid);
        var p = new byte[64];
        new byte[] { 0xab, 0x47, 0x4d, 0x86, (byte)version, 1, 1, 97, 0xff }.CopyTo(p, 0);
        int link = version == 3 ? 6 : 5;
        p[link + 1] = 67;
        var reading = Assert.Single((await new HidReplay(p).ReadAsync(d)).Cells);
        Assert.Equal(67, reading.Percent);
        Assert.Equal(ChargeState.Unknown, reading.Charge);
        p[link] = 0;
        Assert.Equal(LinkState.Offline, (await new HidReplay(p).ReadAsync(d)).State);
        p[link] = 2;
        Assert.Empty((await new HidReplay(p).ReadAsync(d)).Cells);
        Assert.Null(HidCatalog.Match(d with { Name = "AULA-G7Pro V2" }));
    }

    [Fact]
    public async Task IncottAndOlderRapooAcceptOnlyTheirOwnPassiveBatteryFrames()
    {
        var incott = HidReplay.At(0x093a, 0x522c);
        Assert.Null(HidCatalog.Match(incott with { Name = "W1" }));
        Assert.Null(HidCatalog.Match(incott with { Name = "SC900PRO" }));
        var p = new byte[33];
        p[0] = 9;
        p[1] = 0x80 + 59;
        var report = Assert.Single((await new HidReplay(p).ReadAsync(incott)).Cells);
        Assert.Equal(59, report.Percent);
        Assert.Equal(ChargeState.Charging, report.Charge);
        p[1] = 0;
        Assert.Empty((await new HidReplay(p).ReadAsync(incott)).Cells);
        var rapoo = HidReplay.At(0x24ae, 0x1205);
        byte[] older = [0xbb, 0xb0, 0, 0, 0, 1, 91];
        Assert.Equal(91, Assert.Single((await new HidReplay(older).ReadAsync(rapoo)).Cells).Percent);
        foreach (byte level in new byte[] { 0, 0x7f, 124, 255 })
        {
            older[6] = level;
            Assert.Empty((await new HidReplay(older).ReadAsync(rapoo)).Cells);
        }
        foreach (var device in new[] { rapoo, incott, HidReplay.At(0x38a6, 0x0030) })
        {
            Assert.True(device.ListenOnly);
            var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
            Assert.Equal(HidExchange.Listen, request.Exchange);
            Assert.Empty(request.Payload);
            Assert.Null(request.FollowUp);
        }
    }
}
