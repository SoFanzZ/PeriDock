using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SharedBatteryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public async Task EveryFamilyAdmitsRetailNamesButNeverReadsOnNameAlone()
    {
        Assert.Equal(610, SharedBattery.Profiles.Length);
        Assert.Equal(34, SharedBattery.Protocols.Length);
        foreach (var p in SharedBattery.Profiles)
        {
            string name = p.Kind switch
            {
                DeviceKind.Headset => "G Series USB Headset", DeviceKind.Keyboard => "K75 International Keyboard",
                _ => "OEM Mouse 2026"
            };
            var raw = CatalogTests.ApprovedFixture(p) with { Name = name };
            var device = HidCatalog.Classify(raw);
            Assert.True(device.AutoReadCandidate, p.Model);
            Assert.True(device.FamilyMatch);
            Assert.Equal(p.Protocol.ToString(), device.BatteryProtocol);
            var status = raw.Interfaces![0];
            foreach (var bad in new[] { "DFU Tool", "BootLoader", "K75 Firmware", "Wireless Keyboard + Mouse", "USB Updater" })
                Assert.Null(HidCatalog.Match(raw with { Name = bad }));
            var conflict = status with { HandleKey = "peer", Page = 1, Usage = 5 };
            Assert.Null(HidCatalog.Match(raw with { Interfaces = [.. raw.Interfaces, conflict] }));
            Assert.Null(HidCatalog.Match(raw with { Interfaces = [.. raw.Interfaces, status] }));
            var blank = new HidReplay();
            if (p.Link != LinkKind.Cable)
            {
                Assert.Empty((await blank.ReadAsync(device with { AutomaticRead = true })).Cells);
                Assert.Empty(blank.Queries);
                Assert.Equal(TimeSpan.FromMinutes(p.Kind == DeviceKind.Keyboard ? 15 : 3),
                    PollPolicy.Next(device, Failure.Pending, 1, false));
            }

            var active = device with { AutomaticRead = true, RespondingToInput = p.Link != LinkKind.Cable };
            var target = HidCatalog.Match(active)!;
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            Assert.False(request.IsReply(request.Payload));
            Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
            Assert.Null(request.FollowUp);
            var reply = SharedBatteryFrames.Reply(target, request);
            Assert.True(request.IsReply(reply), p.Model);
            var replay = new HidReplay(reply);
            var sample = Assert.Single((await replay.ReadAsync(active)).Cells);
            Assert.Equal(p.Protocol == HidProtocol.VaxeePower ? 60 : 61, sample.Percent);
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.False(replay.Claimed);
            if (p.Protocol == HidProtocol.Telink)
                Assert.Equal(0, Assert.Single(SharedBattery.Decode(target, SharedBatteryFrames.Reply(target, request, 0), Now).Cells).Percent);
            else Assert.Empty(SharedBattery.Decode(target, SharedBatteryFrames.Reply(target, request, 0), Now).Cells);
            foreach (byte bad in new byte[] { 101, 105, 255 })
                Assert.Empty(SharedBattery.Decode(target, SharedBatteryFrames.Reply(target, request, bad), Now).Cells);
            for (int length = 0; length < reply.Length; length++)
            {
                Assert.False(request.IsReply(reply.AsMemory(0, length)));
                Assert.Empty(SharedBattery.Decode(target, reply.AsSpan(0, length), Now).Cells);
            }
            reply[0] ^= 0xff;
            Assert.False(request.IsReply(reply));
            Assert.Empty(SharedBattery.Decode(target, reply, Now).Cells);
        }
    }

    [Theory]
    [InlineData(0x373b, 0x1014, HidProtocol.CompXPower, false)]
    [InlineData(0x373b, 0x1f91, HidProtocol.CompXPower, true)]
    [InlineData(0x3554, 0xfafb, HidProtocol.CompXPower, true)]
    [InlineData(0x3554, 0xf522, HidProtocol.CompXPower, false)]
    [InlineData(0x3554, 0xf5bb, HidProtocol.CompXPower, false)]
    [InlineData(0x373b, 0x1f92, HidProtocol.BitMouse, false)]
    [InlineData(0x32c2, 0x038c, HidProtocol.Raigor, false)]
    [InlineData(0x1a2c, 0x8f14, HidProtocol.SemicoKeys, false)]
    public void UnlistedRadioRequiresOneCompleteUnambiguousLayout(ushort vid, ushort pid, HidProtocol protocol, bool companion)
    {
        Assert.DoesNotContain(HidCatalog.Profiles, p => p.Vid == vid && p.Pid == pid);
        var sample = SharedBattery.Profiles.First(p => p.Protocol == protocol && p.Link == LinkKind.Receiver);
        var fixture = CatalogTests.ApprovedFixture(sample);
        var status = fixture.Interfaces![0] with { Vid = vid, Pid = pid };
        var input = fixture.Interfaces[1] with { Vid = vid, Pid = pid };
        var raw = fixture with
        {
            Name = sample.Kind == DeviceKind.Keyboard ? "Wireless Keyboard Receiver" : "8K Mouse Dongle",
            Interfaces = [status, input]
        };
        if (companion)
        {
            Assert.Null(HidCatalog.Match(raw));
            raw = raw with { Interfaces = [status, input, new("feature", vid, pid, 1, 1, 0xff04, 2, 0, 0, 8)] };
        }
        var d = HidCatalog.Classify(raw);
        Assert.Equal(protocol.ToString(), d.BatteryProtocol);
        Assert.Equal(LinkKind.Receiver, d.Link);
        Assert.Equal(AutomaticReadTrigger.Activity, d.AutomaticTrigger);
        Assert.True(HidCatalog.Match(d)!.AutoReadCandidate);
        Assert.Null(HidCatalog.Match(raw with { Name = "Gaming Mouse" }));
        Assert.Null(HidCatalog.Match(raw with { Name = "Receiver DFU" }));
        Assert.Null(HidCatalog.Match(raw with { Name = "2.4G Wireless + Bluetooth Mouse" }));
        Assert.Null(HidCatalog.Match(raw with { Name = "2.4G Keyboard + USB cable" }));
        Assert.True(HidCatalog.Classify(raw with
            { Name = sample.Kind == DeviceKind.Keyboard ? "2.4 GHz Wireless Keyboard" : "2.4G Gaming Mouse" }).AutoReadCandidate);
        Assert.Null(HidCatalog.Match(raw with { Interfaces = [.. raw.Interfaces!, input with { HandleKey = "duplicate" }] }));
        Assert.Null(HidCatalog.Match(raw with { Interfaces = [.. raw.Interfaces!, status with { HandleKey = "second" }] }));
        Assert.Null(HidCatalog.Match(raw with { Interfaces = [status with { DedicatedReport = null }, .. raw.Interfaces!.Skip(1)] }));
        Assert.Null(HidCatalog.Match(raw with { Interfaces = raw.Interfaces!.Select(p => p with { Vid = 0xeeee }).ToArray() }));
    }

    [Fact]
    public void RejectEchoChecksumErrorsStaleTicketsFalseFullAndLinkOnly()
    {
        foreach (var id in SharedBattery.Protocols)
        {
            var p = SharedBattery.Profiles.Where(x => x.Protocol == id)
                .OrderBy(x => x.Link == LinkKind.Cable).First();
            var target = HidCatalog.Match(CatalogTests.ApprovedFixture(p))!;
            var q = HidCatalog.Request(target, StatusQuery.Battery);
            var f = SharedBatteryFrames.Reply(target, q);
            switch (id)
            {
                case HidProtocol.RkMouse:
                    f[4] = 0;
                    break;
                case HidProtocol.AkkoDash:
                    f[3] = 0;
                    break;
                case HidProtocol.BeiYing:
                    f[2] = 1;
                    break;
                case HidProtocol.BitMouse:
                    Assert.Equal("087D720200010701", Convert.ToHexString(q.Payload.AsSpan(0, 8)));
                    f[2] = 0xff;
                    break;
                case HidProtocol.LauncherMouse:
                case HidProtocol.CompXPower:
                    f[^1] ^= 1;
                    Assert.False(q.IsReply(f));
                    break;
                case HidProtocol.EvisionMouse:
                case HidProtocol.EvisionHubKeys:
                case HidProtocol.EvisionKeys:
                    f[1] ^= 1;
                    Assert.False(q.IsReply(f));
                    continue;
                case HidProtocol.Raigor:
                    f[6] = 0x40;
                    break;
                case HidProtocol.SemicoKeys:
                case HidProtocol.SemicoMouse:
                    f[7] = 0;
                    break;
                case HidProtocol.ScyroxCard:
                    f[6] = 0;
                    break;
                case HidProtocol.Iqunix:
                    Assert.Equal(ChargeState.Unknown, Assert.Single(SharedBattery.Decode(target, f, Now).Cells).Charge);
                    f[7] = 0;
                    break;
                case HidProtocol.HecateCable:
                    Assert.Equal("E035BB01", Convert.ToHexString(q.Payload.AsSpan(0, 4)));
                    f[3] = 1;
                    break;
                default:
                    f[1] ^= 0x80;
                    break;
            }
            Assert.Empty(SharedBattery.Decode(target, f, Now).Cells);
        }
    }

    [Fact]
    public async Task WirelessAudioRequiresConsentAndNeverSendsWakeOrTrustsPlaceholder()
    {
        var profiles = RadioHeadsets.Profiles().ToArray();
        Assert.Equal(57, profiles.Length);
        foreach (var p in profiles)
        {
            var raw = CatalogTests.Fixture(p);
            var device = HidCatalog.Classify(raw);
            Assert.True(device.PreviewProtocol);
            Assert.False(device.AutoReadCandidate);
            Assert.True(device.PollSensitive);
            Assert.True(PollPolicy.Next(device, Failure.None, 0, false) >= TimeSpan.FromMinutes(10));
            var t = HidCatalog.Match(device)!;
            var q = HidCatalog.Request(t, StatusQuery.Battery);
            Assert.False(q.IsReply(q.Payload));
            Assert.NotEqual(0xed, q.Payload[0]);
            Assert.Null(q.FollowUp);
            Assert.Throws<DeviceException>(() => RadioHeadsets.Request(t with { AutomaticRead = true }));
            var frame = new byte[q.ReplyLength];
            byte[] head = t.Protocol switch
            {
                HidProtocol.QuantumLegacy => [0x49, 71],
                HidProtocol.BlkRadio => [0x55, 0x65, 71, 3],
                HidProtocol.AstroBase => [2, 12, 6, 0, 6, 12, 71, 0, 0],
                HidProtocol.QuantumRadio => [0x86, 0, 0xdd, 1, 0, 1, 0, 7, 0, 0, 0, 13, 0, 1, 0, 71],
                HidProtocol.HecateRadio => [0xd0, 0x35, 0xbb, 10, 0, 1, 71, 0],
                _ => [0x55, 0x10, 1, 0, 1, 0, 0, 0xc7]
            };
            head.CopyTo(frame, 0);
            Assert.True(q.IsReply(frame));
            var replay = new HidReplay(frame);
            Assert.Equal(71, Assert.Single((await replay.ReadAsync(device)).Cells).Percent);
            Assert.Single(replay.Queries);
            if (t.Protocol == HidProtocol.HecateRadio) frame[5] = 0;
            else if (t.Protocol == HidProtocol.QuantumLegacy) frame[0] = 0x68;
            else if (t.Protocol == HidProtocol.QuantumRadio) frame[10] = 0x80;
            else if (t.Protocol == HidProtocol.BlkRadio) frame[3] = 4;
            else new byte[] { 0x55, 0x65, 0, 100 }.CopyTo(frame, 0);
            Assert.Empty(RadioHeadsets.Decode(t, frame, Now).Cells);
        }
    }
}
