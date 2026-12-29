using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// External published frame facts are identified inline. Padding, deliberate
// corruption and the virtual USB topology below are test fixtures only.
public sealed partial class CatalogContractTests
{
    private static HidTarget ForRadio(ushort vid, ushort pid, HidProtocol id)
    {
        var p = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid && p.Protocol == id);
        var d = Discovered(p);
        Assert.True(d.AutoReadCandidate);
        return HidCatalog.Match(d with { AutomaticRead = true, RespondingToInput = true })!;
    }

    private static Cell CheckExternal(HidTarget t, string hex, int level)
    {
        var request = HidCatalog.Request(t, StatusQuery.Battery);
        var response = new byte[request.ReplyLength];
        Convert.FromHexString(hex).CopyTo(response, 0);
        Assert.True(WindowsHid.Fits(t.Collection, request));
        Assert.True(request.IsReply(response));
        var cell = Assert.Single(SharedBattery.Decode(t, response, DateTimeOffset.UnixEpoch).Cells);
        Assert.Equal(level, cell.Percent);
        Assert.True(cell.IsValid);
        return cell;
    }

    [Fact]
    public void DocumentedReportsAgreeWithoutUsingOurReplyBuilder()
    {
        // Taskbar v3.1 nzxt.rs, captured_lift_elite_reply, first 27 bytes.
        var lift = ForRadio(0x1e71, 0x2101, HidProtocol.LiftElite);
        var cell = CheckExternal(lift, "4E029700014001CE0EFDFF400186000B002A006400170008004001", 42);
        Assert.Equal(ChargeState.NotCharging, cell.Charge);
        // BatteryHub v1.1.5 known_receivers.cpp, issue 5110. No charging field.
        var a5 = ForRadio(0x258a, 0x0138, HidProtocol.Eweadn09);
        Assert.Equal(ChargeState.Unknown, CheckExternal(a5, "090C09010100010064", 100).Charge);
        // BatteryHub redragon_evision.cpp, the tag is generated per query.
        var m999 = ForRadio(0x320f, 0x226f, HidProtocol.EvisionMouse);
        var request = HidCatalog.Request(m999, StatusQuery.Battery);
        Assert.Equal(32, request.Payload.Length);
        Assert.Equal(32, request.ReplyLength);
        var frame = new byte[32];
        Convert.FromHexString("0400001A020000006100").CopyTo(frame, 0);
        frame[1] = request.Payload[1];
        frame[2] = request.Payload[2];
        Assert.True(request.IsReply(frame));
        Assert.Equal(97, Assert.Single(SharedBattery.Decode(m999, frame, DateTimeOffset.UnixEpoch).Cells).Percent);
        frame[1] ^= 1;
        Assert.False(request.IsReply(frame));
    }

    [Theory]
    [InlineData(0x1026, "03205000004F81", "035000010001C9")]
    [InlineData(0x1019, "03225000024F81", "035000010201C9")]
    public void BeiYingValidatesManufacturerSequenceAndSeparatesCharging(ushort pid, string prefix, string answer)
    {
        var target = ForRadio(0x372e, pid, HidProtocol.BeiYing);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(prefix, Convert.ToHexString(query.Payload[..7]));
        Assert.Equal(ChargeState.Charging, CheckExternal(target, answer, 73).Charge);
        byte[] frame = new byte[64];
        Convert.FromHexString(answer).CopyTo(frame, 0);
        frame[4] ^= 2;
        Assert.False(query.IsReply(frame));
        frame[4] ^= 2;
        frame[3] = 0;
        Assert.False(query.IsReply(frame));
        frame[3] = 1;
        frame[6] = 0xff;
        Assert.False(query.IsReply(frame));
    }

    [Fact]
    public void IndependentMouseExamplesCheckTransportAndChargeInsteadOfAssumingACableMeansCharging()
    {
        var cooler = ForRadio(0x2516, 0x01b7, HidProtocol.MasterStatus);
        var kone = ForRadio(0x1e7d, 0x2c8e, HidProtocol.KoneAir);
        var haste = ForRadio(0x03f0, 0x0bb8, HidProtocol.PulseStatus);
        Assert.Equal(ChargeState.Unknown, CheckExternal(kone, "00900A0400001E0000A00A1E", 30).Charge);
        Assert.Equal(ChargeState.NotCharging, CheckExternal(cooler, "0047815000000000000000400001", 64).Charge);
        Assert.Equal(ChargeState.Charging, CheckExternal(haste, "510241020000B40F", 65).Charge);
        var frame = new byte[33];
        Convert.FromHexString("0047815000000000000000400000").CopyTo(frame, 0);
        Assert.False(HidCatalog.Request(cooler, StatusQuery.Battery).IsReply(frame));
        var asleep = new byte[65];
        Convert.FromHexString("00900A0300ECFA0D00").CopyTo(asleep, 0);
        Assert.False(HidCatalog.Request(kone, StatusQuery.Battery).IsReply(asleep));
    }

    [Fact]
    public void DeluxChargingDoesNotCreateANewFullBatterySample()
    {
        var target = ForRadio(0x17ef, 0x61b7, HidProtocol.DeluxInfo);
        var q = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal("0C012000", Convert.ToHexString(q.Payload[..4]));
        Assert.True(WindowsHid.Fits(target.Collection, q));
        Assert.False(q.IsReply(q.Payload));
        var reply = new byte[33];
        Convert.FromHexString("0C01200000000C004D383030").CopyTo(reply, 0);
        reply[18] = 100;
        reply[19] = 1;
        Cell Decode() => Assert.Single(SharedBattery.Decode(target, reply, DateTimeOffset.UnixEpoch).Cells);
        Assert.True(q.IsReply(reply));
        var charging = Decode();
        Assert.True(charging.IsValid && charging.ChargeOnly);
        Assert.Equal(ChargeState.Charging, charging.Charge);
        Assert.Null(charging.Percent);
        reply[19] = 2;
        Assert.Equal(100, Decode().Percent);
        Assert.Equal(ChargeState.Full, Decode().Charge);
        reply[19] = 0;
        reply[18] = 34;
        Assert.Equal(34, Decode().Percent);
        reply[6] = 0;
        Assert.False(q.IsReply(reply));
        Assert.Empty(SharedBattery.Decode(target, reply, DateTimeOffset.UnixEpoch).Cells);
    }

    [Fact]
    public void ProductSpecificConflictChecksDoNotBlockUnrelatedCompxDevices()
    {
        foreach (var p in SharedBattery.Protocols)
            foreach (var other in new[] { "batteryhub-taskbar", "BatteryHub", "HaloBattery" })
                Assert.False(WindowsHid.AutomaticMailboxFree(p, name => name == other));
        Assert.False(WindowsHid.AutomaticMailboxFree(HidProtocol.CompXPower, name => name == "iCUE", 0x1b1c));
        Assert.True(WindowsHid.AutomaticMailboxFree(HidProtocol.CompXPower, name => name == "iCUE", 0x373b));
    }

    [Fact]
    public async Task HoltekWritesOneStatusFeatureAndSkipsUnrelatedNotifications()
    {
        var target = ForRadio(0x373b, 0x1178, HidProtocol.HoltekMouse);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.FeatureInput, request.Exchange);
        Assert.Equal(new FeatureReportLayout(0, 9), request.FeatureLayout);
        Assert.Equal("008200000000000000", Convert.ToHexString(request.Payload));
        var noise = new byte[65];
        noise[1] = 0x12;
        var valid = new byte[65];
        valid[1] = 0x82;
        valid[9] = 0x80 | 48;
        valid[10] = 1;
        using var stream = new MemoryStream([.. noise, .. valid], writable: false);
        int sends = 0;
        var response = await WindowsHid.TransferAsync(stream, target.Collection, request, () => { }, default,
            target.Reports, bytes => { sends++; Assert.Equal(request.Payload, bytes); });
        Assert.Equal(1, sends);
        var cell = Assert.Single(SharedBattery.Decode(target, response.Span, DateTimeOffset.UnixEpoch).Cells);
        Assert.Equal(48, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        valid[10] = 0;
        Assert.Empty(SharedBattery.Decode(target, valid, DateTimeOffset.UnixEpoch).Cells);
        Assert.False(WindowsHid.Fits(target.Collection with { Page = 1 }, request));
        Assert.False(WindowsHid.Fits(target.Collection with { FeatureLength = 8 }, request));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WindowsHid.TransferAsync(stream,
            target.Collection, request, () => { }, cancelled.Token, target.Reports, _ => sends++));
        Assert.Equal(1, sends);
    }

    [Theory]
    [InlineData(0x363c, 0xed00, HidProtocol.NearMouse, HidProtocol.AjazzNl)]
    [InlineData(0x3770, 0x0300, HidProtocol.DriverCore, HidProtocol.CompXPower)]
    [InlineData(0x33e4, 0x3854, HidProtocol.DriverCore, HidProtocol.CompXPower)]
    public void SameProductCanHaveTwoLayoutsButNeverTwoWriters(ushort vid, ushort pid, HidProtocol left, HidProtocol right)
    {
        var a = ForRadio(vid, pid, left);
        var b = ForRadio(vid, pid, right);
        var pointer = new HidInterface("pointer", vid, pid, 1, 0, 1, 2, 8, 0, 0);
        var raw = new Endpoint(new(new string('A', 32), LinkKind.Usb), "Gaming Mouse Receiver", DeviceKind.Mouse,
            LinkState.Unknown, Interfaces: [pointer, a.Collection, b.Collection with { HandleKey = "second" }]);
        Assert.Null(HidCatalog.Match(raw, out var result));
        Assert.Equal(UsbMatch.Ambiguous, result);
        Assert.False(HidCatalog.Classify(raw).AutoReadCandidate);
    }

    [Fact]
    public async Task TelinkUsesOnlyShortStatusAndChecksLinkEvenWithAValidStalePercentage()
    {
        var target = ForRadio(0x248a, 0xff4c, HidProtocol.Telink);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.True(WindowsHid.Fits(target.Collection, request));
        Assert.False(WindowsHid.Fits(target.Collection with { Interface = 2 }, request));
        Assert.False(WindowsHid.Fits(target.Collection with { Pid = 0xff40 }, request));
        Assert.False(WindowsHid.Fits(target.Collection with { Page = 1 }, request));
        // Machenike L7, published state examples in Taskbar v3.1.
        byte[] rx = Convert.FromHexString("510601008A244EFF05010940000000000000000000");
        int writes = 0, reads = 0;
        var actual = await WindowsHid.TransferFeatureAsync(target.Collection, request, (data, send) =>
        {
            Assert.Equal(21, data.Length);
            if (send)
            {
                writes++;
                Assert.Equal("5106", Convert.ToHexString(data[..2]));
                Assert.All(data.Skip(2), b => Assert.Equal(0, b));
                return;
            }
            reads++;
            Assert.Equal(0x51, data[0]);
            rx.CopyTo(data, 0);
        }, () => { }, default);
        Assert.Equal((1, 1), (writes, reads));
        Assert.Equal(64, Assert.Single(SharedBattery.Decode(target, actual.Span, DateTimeOffset.UnixEpoch).Cells).Percent);
        rx[10] = 1;
        var idle = SharedBattery.Decode(target, rx, DateTimeOffset.UnixEpoch);
        Assert.Equal(LinkState.NoResponse, idle.State);
        Assert.Empty(idle.Cells);
        rx[10] = 0;
        Assert.False(request.IsReply(rx));
        rx[10] = 9;
        rx[6] ^= 1;
        Assert.False(request.IsReply(rx));
        var caps = new NativeDevices.HidCaps { Page = 0x8c, Usage = 1, Input = 33, Output = 33, Feature = 1001 };
        var field = new NativeDevices.ValueCaps { Bits = 8, Count = 20, Report = 0x51 };
        var extra = field with { Report = 0x57, Count = 1000 };
        Assert.True(NativeDevices.TelinkFields([field, extra], caps, new(0x51, 21)));
        Assert.False(NativeDevices.TelinkFields([field, extra], caps, new(0x57, 1001)));
        Assert.False(NativeDevices.TelinkFields([field with { Count = 19 }], caps, new(0x51, 21)));
        Assert.False(NativeDevices.TelinkFields([field with { IsAlias = 1 }], caps, new(0x51, 21)));
    }

    [Theory]
    [InlineData(0x2125, HidProtocol.QuantumRadio)]
    [InlineData(0x2126, HidProtocol.QuantumUsb)]
    public async Task QuantumWritesOnlyFeature88AndReceives86(ushort pid, HidProtocol protocol)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x0ecb && p.Pid == pid);
        var d = Discovered(profile);
        Assert.Equal(protocol == HidProtocol.QuantumUsb, d.AutoReadCandidate);
        var t = HidCatalog.Match(d)!;
        var q = HidCatalog.Request(t, StatusQuery.Battery);
        var port = t.Collection with { DirectionalReports = new(0x87, 0x86) };
        Assert.True(WindowsHid.Fits(port, q));
        Assert.False(WindowsHid.Fits(port with { DirectionalReports = new(0x86, 0x87) }, q));
        var reply = new byte[64];
        Convert.FromHexString("8600DD01000100070000000D000100CB").CopyTo(reply, 0);
        Assert.True(q.IsReply(reply));
        using var stream = new MemoryStream([.. new byte[64], .. reply], writable: false);
        int sent = 0;
        var actual = await WindowsHid.TransferAsync(stream, port, q, () => { }, default, t.Reports, request =>
        {
            Assert.Equal("8800DD0100010002000D00", Convert.ToHexString(request.AsSpan(0, 11)));
            sent++;
        });
        Assert.Equal(1, sent);
        var result = protocol == HidProtocol.QuantumUsb ?
            SharedBattery.Decode(t, actual.Span, DateTimeOffset.UnixEpoch) :
            RadioHeadsets.Decode(t, actual, DateTimeOffset.UnixEpoch);
        var cell = Assert.Single(result.Cells);
        Assert.Equal(75, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        foreach (int offset in new[] { 0, 2, 5, 11, 13 })
        {
            reply[offset] ^= 1;
            Assert.False(q.IsReply(reply));
            reply[offset] ^= 1;
        }
        reply[10] = 0x80;
        Assert.False(q.IsReply(reply));
    }

    [Theory]
    [InlineData(HidProtocol.Eweadn09, 9, 520)]
    [InlineData(HidProtocol.VaxeePower, 14, 64)]
    [InlineData(HidProtocol.BeiYing, 3, 64)]
    [InlineData(HidProtocol.QuantumUsb, 0x88, 64)]
    public void OtherNumberedFeaturesCannotChangeStatusLength(HidProtocol protocol, byte id, ushort length)
    {
        var field = new NativeDevices.ValueCaps { Page = 0xff00, Report = id, Bits = 8, Count = (ushort)(length - 1) };
        var extra = field with { Report = 7, Count = 4 };
        var layout = new FeatureReportLayout(id, length);
        Assert.True(NativeDevices.HasNumberedStatus([field, extra], length, layout, protocol));
        Assert.False(NativeDevices.HasNumberedStatus([field, extra], length, layout, HidProtocol.NinjaStatus));
        Assert.False(NativeDevices.HasNumberedStatus([field, extra], length + 1, layout, protocol));
        Assert.False(NativeDevices.HasNumberedStatus([field, field, extra], length, layout, protocol));
        Assert.False(NativeDevices.HasNumberedStatus([extra, field with { Bits = 4 }], length, layout, protocol));
        Assert.False(NativeDevices.HasNumberedStatus([extra, field with { IsAlias = 1 }], length, layout, protocol));
        Assert.False(NativeDevices.HasNumberedStatus([field, extra with { Report = 0 }], length, layout, protocol));
    }

    [Fact]
    public void EachNewInputOnlyRuleProtectsManualModeAndOtherOwners()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.InputQuery))
        {
            Assert.True(WindowsHid.AutomaticMailboxFree(p.Protocol, _ => false), p.Model);
            Assert.False(WindowsHid.AutomaticMailboxFree(p.Protocol, _ => true), p.Model);
            var device = Discovered(p);
            var t = HidCatalog.Match(device with { AutomaticRead = true })!;
            Assert.Throws<DeviceException>(() => HidCatalog.Request(t, StatusQuery.Battery));
            t = HidCatalog.Match(device with { AutomaticRead = true, RespondingToInput = true })!;
            var request = HidCatalog.Request(t, StatusQuery.Battery);
            Assert.Null(request.FollowUp);
            Assert.Throws<DeviceException>(() => HidCatalog.Request(t, StatusQuery.ReceiverLink));
            Assert.Throws<DeviceException>(() => HidCatalog.Request(t, StatusQuery.Charging));
            if (p.Protocol == HidProtocol.SonixPage)
                Assert.Equal("00AA1000", Convert.ToHexString(request.Payload[..4]));
            if (p.Protocol is HidProtocol.CompX or HidProtocol.CompXControl or HidProtocol.CompXSingle)
                Assert.Equal("0804000000000000000000000000000049", Convert.ToHexString(request.Payload));
        }
    }
}
