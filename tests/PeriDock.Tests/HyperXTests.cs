using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HyperXTests
{
    private static byte[] Packet(int length, string hex)
    {
        var frame = new byte[length];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        return frame;
    }

    [Theory]
    [InlineData(0x03f0, 0x0f98, 64, "5201", "530101", "530100", "5002", "51024E01", 78, ChargeState.Charging)]
    [InlineData(0x03f0, 0x0da0, 64, "5201", "530101", "530100", "5002", "51026402", 100, ChargeState.Full)]
    [InlineData(0x03f0, 0x028e, 65, "0046", "004600000101", "004600000100", "0051", "00510000092E00", 46, ChargeState.NotCharging)]
    [InlineData(0x0951, 0x16e1, 65, "0046", "004600000101", "004600000100", "0051", "00510000032C01", 44, ChargeState.Charging)]
    [InlineData(0x03f0, 0x05b7, 62, "6682", "668201", "668200", "6689", "66890F712B", 43, ChargeState.Unknown)]
    [InlineData(0x03f0, 0x0ac1, 64, "5201", "530101", "530100", "5002", "510254001C00A60F01FF0A", 84, ChargeState.Unknown)]
    [InlineData(0x03f0, 0x098d, 31, "21BB03", "21BB0300", "21BB0301", "21BB0B", "21BB0B46", 70, ChargeState.Unknown)]
    public async Task OnlyPositiveLinkEnablesLevelOnTheSameCollection(int vid, int pid, int size,
        string probe, string online, string offline, string query, string answer, int percent, ChargeState charge)
    {
        var endpoint = HidReplay.At((ushort)vid, (ushort)pid);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        var first = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.True(target.RequiresPreview);
        Assert.Equal(Packet(size, probe), first.Payload);
        Assert.False(first.IsReply(Packet(size, answer)));
        Assert.True(first.IsReply(Packet(size, online)));
        Assert.Equal(Failure.Disconnected, Assert.Throws<DeviceException>(
            () => first.FollowUp!(Packet(size, offline))).Reason);
        Assert.Equal(Failure.InvalidReport, Assert.Throws<DeviceException>(
            () => first.FollowUp!(Packet(size - 1, online))).Reason);
        var second = first.FollowUp!(Packet(size, online));
        Assert.Null(second.FollowUp);
        Assert.Equal(Packet(size, query), second.Payload);
        Assert.False(second.IsReply(Packet(size, online)));
        var incoming = Packet(size, answer);
        Assert.True(second.IsReply(incoming));
        Assert.False(second.IsReply(incoming.AsMemory(0, size - 1)));
        var bus = new HidReplay(incoming);
        var value = await bus.ReadAsync(endpoint);
        Assert.False(bus.Claimed);
        Assert.Equal(percent, Assert.Single(value.Cells).Percent);
        Assert.Equal(charge, value.Cells[0].Charge);
        Assert.Equal(target.Protocol == HidProtocol.Haste2, value.ConfirmAfterWake);
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(incoming[..^1]).ReadAsync(endpoint)).Error);
    }

    [Fact]
    public void Flight2NeverUsesTheLookalikeCloudIIICollection()
    {
        var endpoint = HidReplay.At(0x03f0, 0x0ac1);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.Equal(Capability.Percent, target.Capabilities);
        Assert.Equal(0xff90, target.PortFor(StatusQuery.Battery).Page);
        Assert.Equal(0xff13, target.Companion!.Page);
        var first = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.False(first.IsReply(Packet(64, "FF010000000000000000000000005201")));
        Assert.Equal(Failure.InvalidReport, Assert.Throws<DeviceException>(
            () => first.FollowUp!(Packet(64, "5301FF"))).Reason);
        var second = first.FollowUp!(Packet(64, "530101"));
        Assert.False(second.IsReply(Packet(64, "FB1300285F")));
        Assert.False(second.IsReply(Packet(64, "FF010000000000000000000000005002")));
        Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() =>
            HidCatalog.Request(target, StatusQuery.Charging)).Reason);
    }

    [Theory]
    [InlineData(0x16ea, 5)]
    [InlineData(0x1718, 3)]
    public async Task KingstonIsolatesPercentFromChargeAndRejectsZero(int pid, int mi)
    {
        var endpoint = HidReplay.At(0x0951, (ushort)pid);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.Equal(mi, target.Collection.Interface);
        Assert.Equal(new StatusReportPair(6, 11), target.Reports);
        Assert.True(target.RequiresPreview);
        var first = HidCatalog.Request(target, StatusQuery.Battery);
        var second = HidCatalog.Request(target, StatusQuery.Charging);
        Assert.Equal(Packet(62, "060002009A0000684A8E0A000000BB02"), first.Payload);
        Assert.Equal(Packet(62, "060002009A0000684A8E0A000000BB03"), second.Payload);
        var sample = Packet(62, "0B00BB02000F8049");
        var charging = Packet(62, "0B00BB0301");
        Assert.True(first.IsReply(sample));
        Assert.False(first.IsReply(charging));
        Assert.True(second.IsReply(charging));
        Assert.False(second.IsReply(sample));
        Assert.False(second.IsReply(second.Payload));
        var bus = new HidReplay(sample, charging);
        var cell = Assert.Single((await bus.ReadAsync(endpoint)).Cells);
        Assert.Equal(73, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal([StatusQuery.Battery, StatusQuery.Charging], bus.Queries);
        Assert.False(bus.Claimed);
        foreach (var data in new[] { "0B00BB0200000000", "0B00BB02000F80FF", "0B00BB02000F8065",
                     "0A00BB02000F8049", "0B00BB03000F8049" })
        {
            bus = new(Packet(62, data), charging);
            Assert.Empty((await bus.ReadAsync(endpoint)).Cells);
            Assert.Single(bus.Queries);
        }
        foreach (var status in new[] { new HidReplay(sample), new HidReplay(sample, sample),
                     new HidReplay(sample, Packet(62, "0B00BB0302")) })
            Assert.Equal(ChargeState.Unknown, Assert.Single((await status.ReadAsync(endpoint)).Cells).Charge);
        using var cancel = new CancellationTokenSource();
        var stopped = new HidReplay(sample, charging) { AfterResponse = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stopped.ReadAsync(endpoint, cancel.Token));
        Assert.False(stopped.Claimed);
        Assert.Single(stopped.Queries);
    }

    [Fact]
    public async Task DirectHaste2UsesNumberedStatusOnly()
    {
        var cable = HidReplay.At(0x03f0, 0x0d97);
        var status = HidCatalog.Request(HidCatalog.Match(cable)!, StatusQuery.Battery);
        Assert.Equal(LinkKind.Cable, cable.Link);
        Assert.Equal(Packet(64, "5002"), status.Payload);
        Assert.Null(status.FollowUp);
        var result = await new HidReplay(Packet(64, "51023A01")).ReadAsync(cable);
        Assert.True(result.ConfirmAfterWake);
        Assert.Equal(58, Assert.Single(result.Cells).Percent);
    }

    [Fact]
    public async Task WiredHasteNeverChecksTheRadioOrAcceptsZeroAndMissingLevels()
    {
        var cable = HidReplay.At(0x03f0, 0x048e);
        Assert.Equal(LinkKind.Cable, cable.Link);
        var status = HidCatalog.Request(HidCatalog.Match(cable)!, StatusQuery.Battery);
        Assert.Null(status.FollowUp);
        Assert.Equal(Packet(65, "0051"), status.Payload);
        foreach (var hex in new[] { "00510000090001", "0051000009FF00" })
            Assert.Equal(Failure.Pending, (await new HidReplay(Packet(65, hex)).ReadAsync(cable)).Error);
        Assert.Equal(86, Assert.Single((await new HidReplay(Packet(65, "00510000095601")).ReadAsync(cable)).Cells).Percent);
    }

    [Theory]
    [InlineData(0x0ab5, 64, "51026501")]
    [InlineData(0x0ab5, 64, "5102370F")]
    [InlineData(0x0ab5, 64, "FB010102")]
    [InlineData(0x06bf, 64, "FF010001")]
    [InlineData(0x0fcc, 62, "668900002B")]
    [InlineData(0x098d, 31, "21BB2346")]
    public async Task RejectsEventsMissingVoltageAndBogusLevels(int pid, int size, string head)
    {
        var result = await new HidReplay(Packet(size, head)).ReadAsync(HidReplay.At(0x03f0, (ushort)pid));
        Assert.Empty(result.Cells);
        Assert.NotEqual(Failure.None, result.Error);
    }

    [Fact]
    public void ConfirmationIsPerConnectionMonotonicAndNeverPersistsAHoldOrJump()
    {
        var clock = new Clock();
        var endpoint = HidReplay.At(0x03f0, 0x0ab5);
        var data = new Telemetry(time: clock);
        Observation At(int level) => Observation.Report(clock.Cell(level)) with { ConfirmAfterWake = true };
        bool Post(int level) => data.Apply(At(level), clock.GetUtcNow());

        Assert.False(Post(40));
        clock.AdjustClock(60);
        Assert.False(Post(40));
        Assert.Empty(data.Last);
        clock.AdvanceSeconds(7);
        Assert.False(Post(70));
        clock.AdvanceSeconds(5);
        Assert.False(Post(70));
        clock.AdvanceSeconds(1);
        Assert.True(Post(70));
        Assert.True(Post(65));
        Assert.False(Post(40));
        var pending = data.View(endpoint, false, clock.GetUtcNow());
        Assert.Equal(Failure.Pending, pending.Error);
        Assert.Empty(pending.Current);
        Assert.Equal(65, Assert.Single(data.Last).Value.Percent);
        data.Invalidate(LinkState.Offline, Failure.Disconnected);
        clock.AdvanceSeconds(9);
        Assert.False(Post(40));
        clock.Advance(3);
        Assert.False(Post(40));
        clock.AdvanceSeconds(8);
        Assert.True(Post(40));
        var newSession = new Telemetry(data.Last, clock);
        Assert.False(newSession.Apply(At(40), clock.GetUtcNow()));
        Assert.Equal(Failure.Pending, newSession.View(endpoint, false, clock.GetUtcNow()).Error);
        Assert.Equal(40, data.View(endpoint, false, clock.GetUtcNow()).Percent);
        Assert.True(data.Apply(Observation.Report(clock.Cell(20)), clock.GetUtcNow()));
    }
}
