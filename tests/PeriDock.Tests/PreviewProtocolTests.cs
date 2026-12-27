using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class PreviewProtocolTests
{
    internal static byte[] CompXFrame(byte command, params byte[] content)
    {
        byte[] frame = new byte[17];
        frame[0] = 8;
        frame[1] = command;
        frame[5] = (byte)content.Length;
        content.CopyTo(frame, 6);
        frame[^1] = unchecked((byte)(0x55 - frame.Sum(b => b)));
        return frame;
    }

    [Fact]
    public async Task MixedSizeNkDongleUsesOnlyTheMouseInterfaceAndDoesNotInventAnIdentity()
    {
        var device = HidReplay.At(0x373b, 0x10c9);
        var pipe = device.Interfaces![0];
        var second = pipe with { HandleKey = "kbd", InputLength = 20, OutputLength = 20 };
        var mixed = device with { Interfaces = [second, .. device.Interfaces!] };
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(mixed));
        Assert.Equal(pipe, target.Collection);
        Assert.True(device.PreviewProtocol);
        Assert.Equal(Vendor.Other, device.Vendor);
        var status = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.SetOutput, status.Exchange);
        Assert.False(status.IsReply(status.Payload));
        var valid = CompXFrame(4, 73, 0);
        Assert.True(status.IsReply(valid));
        var replay = new HidReplay(CompXFrame(3, 1, 1, 2, 3), valid);
        var reading = await replay.ReadAsync(mixed);
        Assert.Null(reading.BindingToken);
        Assert.Equal(73, Assert.Single(reading.Cells).Percent);
        Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], replay.Queries);
        Assert.False(replay.Claimed);
        var unknown = mixed with { Interfaces = [.. mixed.Interfaces!, second with { InputLength = 21 }] };
        Assert.Null(HidCatalog.Match(unknown));
        var asleep = new HidReplay(CompXFrame(3, 0), valid);
        Assert.Equal(Failure.Disconnected, (await asleep.ReadAsync(mixed)).Error);
        Assert.Single(asleep.Queries);
        Assert.False(asleep.Claimed);
    }

    [Fact]
    public async Task AllPreviewCompXReceiversRequireLiveEvidenceAndEveryCableSkipsRadio()
    {
        foreach (var profile in HidCatalog.Profiles.Where(p =>
                     p.Preview && p.Protocol is HidProtocol.CompX or HidProtocol.CompXControl))
        {
            var device = HidCatalog.Classify(CatalogTests.Fixture(profile));
            if (profile.Link == LinkKind.Receiver)
            {
                var bus = new HidReplay(CompXFrame(3, 2), CompXFrame(4, 90, 1));
                Assert.Equal(Failure.InvalidReport, (await bus.ReadAsync(device)).Error);
                Assert.Equal(StatusQuery.ReceiverLink, Assert.Single(bus.Queries));
            }
            else
            {
                var bus = new HidReplay(CompXFrame(4, 76, 1));
                Assert.Equal(76, Assert.Single((await bus.ReadAsync(device)).Cells).Percent);
                Assert.Equal(StatusQuery.Battery, Assert.Single(bus.Queries));
            }
        }
    }

    [Fact]
    public async Task NewRadioBranchesPreserveTheExistingTransferMethod()
    {
        var atk = HidReplay.At(0x373b, 0x1303);
        var req = HidCatalog.Request(HidCatalog.Match(atk)!, StatusQuery.ReceiverLink);
        Assert.Equal(HidExchange.Output, req.Exchange);
        var device = HidReplay.At(0x373b, 0x1278);
        using var cancel = new CancellationTokenSource();
        var bus = new HidReplay(CompXFrame(3, 1), CompXFrame(4, 67)) { AfterResponse = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bus.ReadAsync(device, cancel.Token));
        Assert.Single(bus.Queries);
        Assert.False(bus.Claimed);
    }

    [Theory]
    [InlineData(0, Failure.Pending)]
    [InlineData(1, Failure.None)]
    [InlineData(100, Failure.None)]
    [InlineData(101, Failure.InvalidReport)]
    public async Task SonixCompactReportIsCheckedAndContainsNoChargeFlag(int value, Failure expected)
    {
        var device = HidReplay.At(0x0c45, 0xfefe, "2.4G Dongle");
        var target = HidCatalog.Match(device)!;
        Assert.Equal(33, target.Collection.InputLength);
        Assert.Equal(65, target.Companion!.InputLength);
        Assert.Equal(Capability.Percent, target.Capabilities);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.False(query.IsReply(query.Payload));
        Assert.Equal(0x21, query.Payload[32]);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var reply = query.Payload.ToArray();
        reply[4] = (byte)value;
        reply[32] += (byte)value;
        var bus = new HidReplay(reply);
        var report = await bus.ReadAsync(device);
        Assert.Equal(expected, report.Error);
        Assert.Equal(StatusQuery.Battery, Assert.Single(bus.Queries));
        if (expected == Failure.None)
        {
            var cell = Assert.Single(report.Cells);
            Assert.Equal(value, cell.Percent);
            Assert.Equal(ChargeState.Unknown, cell.Charge);
        }
        else Assert.Empty(report.Cells);
        reply[32]++;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(reply).ReadAsync(device)).Error);
    }

    [Fact]
    public async Task X87InfoNeedsMatchingIdentityAndActiveWirelessMode()
    {
        var device = HidReplay.At(0x0c45, 0xfefe, "EWEADN X87");
        var frame = new byte[33];
        frame[1] = 0x55;
        frame[2] = 0x10;
        frame[3] = 24;
        frame[21] = 2;
        frame[23] = 5;
        frame[25] = 2;
        frame[26] = 58;
        frame[27] = 1;
        var report = await new HidReplay(frame).ReadAsync(device);
        Assert.Equal(ChargeState.Charging, Assert.Single(report.Cells).Charge);
        Assert.Equal(58, report.Cells[0].Percent);
        foreach (var index in new[] { 0, 1, 2, 3, 4, 5, 21, 22, 23, 24, 25 })
        {
            var damaged = frame.ToArray();
            damaged[index]++;
            Assert.Empty((await new HidReplay(damaged).ReadAsync(device)).Cells);
        }
        frame[27] = 0x4f;
        Assert.Equal(ChargeState.Unknown, Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells).Charge);
    }

    [Fact]
    public async Task AuroraIgnoresReceiverSleepZeroButKeepsPositiveChargingAndWiredZero()
    {
        var radio = HidReplay.At(0x373e, 0x001e);
        var cable = HidReplay.At(0x373e, 0x001c);
        var frame = Aurora.Request().Payload;
        frame[1] = 0xa1;
        Assert.Equal(Failure.Pending, (await new HidReplay(frame).ReadAsync(radio)).Error);
        Assert.Equal(0, Assert.Single((await new HidReplay(frame).ReadAsync(cable)).Cells).Percent);
        frame[7] = 1;
        Assert.Equal(ChargeState.Charging, Assert.Single((await new HidReplay(frame).ReadAsync(radio)).Cells).Charge);
    }
}
