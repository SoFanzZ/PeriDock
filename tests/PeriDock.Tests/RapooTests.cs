using System.Buffers.Binary;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class RapooTests
{
    [Fact]
    public async Task EveryVtProfileIsReadOnlyAndChecksActualModeAndBodyIdentity()
    {
        var profiles = HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RapooVt).ToArray();
        Assert.NotEmpty(profiles);
        foreach (var group in profiles.GroupBy(p => p.StatusProduct))
        {
            var pair = group.ToArray();
            Assert.Equal(2, pair.Length);
            Assert.Equal(group.Key, Assert.Single(pair, p => p.Link == LinkKind.Cable).Pid);
            Assert.Single(pair, p => p.Link == LinkKind.Receiver);
            foreach (var profile in pair)
            {
                bool cable = profile.Link == LinkKind.Cable;
                var endpoint = HidCatalog.Classify(CatalogTests.Fixture(profile));
                var target = HidCatalog.Match(endpoint)!;
                var request = HidCatalog.Request(target, StatusQuery.Battery);
                Assert.Empty(request.Payload);
                Assert.Equal(HidExchange.Listen, request.Exchange);
                Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
                var packet = new byte[19];
                packet[0] = 7;
                packet[1] = (byte)(cable ? 0x12 : 0x10);
                packet[7] = 2;
                packet[8] = 68;
                packet[18] = (byte)(cable ? 0 : 0xb2);
                BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(13), profile.StatusProduct!.Value);
                var observation = await new HidReplay(packet).ReadAsync(endpoint);
                var cell = Assert.Single(observation.Cells);
                Assert.Equal(68, cell.Percent);
                Assert.Equal(Origin.PassiveHid, cell.Source);
                Assert.Equal(ChargeState.Charging, cell.Charge);
                foreach (var index in new[] { 0, 1, 7, 8, 13, 14 })
                {
                    var wrong = packet.ToArray();
                    wrong[index] ^= 0xff;
                    Assert.Empty((await new HidReplay(wrong).ReadAsync(endpoint)).Cells);
                }
                packet[8] = 0;
                Assert.Empty((await new HidReplay(packet).ReadAsync(endpoint)).Cells);
                packet[8] = 1;
                packet[18] = 0;
                Assert.Empty((await new HidReplay(packet).ReadAsync(endpoint)).Cells);
            }
        }
    }

    [Fact]
    public void ComboIdsAndOtherVendorCollectionsStayUnsupported()
    {
        var device = HidReplay.At(0x24ae, 0x1414);
        var input = device.Interfaces![0];
        foreach (var bad in new[] { input with { Usage = 1 }, input with { Page = 1 }, input with { InputLength = 7 },
            input with { Pid = 0x1464 }, input with { Pid = 0x4664 } })
            Assert.Null(HidCatalog.Match(device with { Name = "Rapoo Gaming Device", Interfaces = [bad] }));
    }
}
