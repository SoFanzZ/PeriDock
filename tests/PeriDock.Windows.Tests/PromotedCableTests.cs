using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    private static IEnumerable<HidProfile> PromotedCables => HidCatalog.Profiles.Where(p =>
        p.AutoReadCandidate && p.Link == LinkKind.Cable && p.Protocol is
            HidProtocol.Aerox or HidProtocol.RazerAudio or HidProtocol.NinjaPower or HidProtocol.Aurora or
            HidProtocol.Evision or HidProtocol.VgnKc2 or HidProtocol.VgnBoard or HidProtocol.CounterBoard or
            HidProtocol.ByV4 or HidProtocol.NuPhy or HidProtocol.Keychron8K or HidProtocol.Pulsefire or HidProtocol.Haste2);

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    public async Task EarlierCableChoiceStillBelongsToOnlyTheOriginalConnection(bool enabled, bool blocked, bool changed)
    {
        var count = 0;
        foreach (var p in PromotedCables)
        {
            var current = Discovered(p);
            var old = current with
            {
                AutoReadCandidate = false, PollSensitive = p.Protocol == HidProtocol.RazerAudio,
                Interfaces = current.Interfaces!.Select(i => i with { DedicatedReport = null, DirectionalReports = null }).ToArray()
            };
            var clock = new CatalogClock();
            Preferences settings;
            await using (var monitor = new DeviceMonitor(new SingleEndpoint(old),
                [new HidBatteryAdapter(new Replay(), clock)], new(), clock, automaticReadReady: () => true))
            {
                await monitor.RefreshAsync();
                var card = Assert.Single(monitor.Snapshot());
                Assert.Equal(ReadingMode.Manual, card.Active.ReadingMode);
                Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(card) with { Remember = true }));
                settings = monitor.Settings;
            }
            var saved = settings.ReadingChoices[current.Id];
            settings.ReadingChoices[current.Id] = saved with { Enabled = enabled, Protected = blocked };
            if (changed) current = current with { ContainerHint = new string('F', 32) };
            var replay = new Replay();
            await using var upgraded = new DeviceMonitor(new SingleEndpoint(current),
                [new HidBatteryAdapter(replay, clock)], settings, clock, automaticReadReady: () => true);
            await upgraded.RefreshAsync(true);
            Assert.Equal(changed || blocked ? ReadingMode.Protected : enabled ? ReadingMode.Remembered : ReadingMode.Disabled,
                Assert.Single(upgraded.Snapshot()).Active.ReadingMode);
            Assert.Equal(enabled && !changed && !blocked ? 1 : 0, replay.Queries.Count);
            count++;
        }
        Assert.Equal(23, count);
    }

    [Fact]
    public void MissingOwnNameAndFirmwareUpdateFunctionPreventAutomaticReads()
    {
        foreach (var p in PromotedCables)
        {
            var device = Discovered(p);
            HidInventory.Collection Node(HidInterface port) =>
                new(device.BusId, device.Name, "unused", port, device.ContainerHint, null, null);
            var ports = device.Interfaces!.Select(Node).ToArray();
            var alias = ports[0] with { UsesBusName = true };
            Assert.False(HidInventory.Assemble([alias, .. ports.Skip(1)]).AutoReadCandidate);
            var updater = ports[0] with { Product = "DFU Firmware",
                Info = ports[0].Info with { HandleKey = "update", Page = 0xffed, Usage = 88 } };
            Assert.False(HidInventory.Assemble([.. ports, updater]).AutoReadCandidate);
            Assert.False(HidCatalog.Classify(device with { Key = device.Key with { Slot = 1 } }).AutoReadCandidate);
            var normal = PollPolicy.Next(device, Failure.None, 0, false);
            Assert.Equal(normal, PollPolicy.Next(device, Failure.Pending, 1, false));
        }
    }

    [Fact]
    public async Task LosingTheListenOnlyFlagCannotAuthorizeAnAutomaticTransmission()
    {
        int count = 0;
        foreach (var p in HidCatalog.Profiles.Where(p => AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Push))
        {
            var listening = Discovered(p) with { AutomaticRead = true, ListenOnly = true };
            Assert.Equal(HidExchange.Listen, HidCatalog.Request(HidCatalog.Match(listening)!, StatusQuery.Battery).Exchange);
            var stale = listening with { ListenOnly = false };
            var transport = new Replay();
            await using var adapter = new HidBatteryAdapter(transport, new CatalogClock());
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(stale, default)).Error);
            Assert.Empty(transport.Queries);
            Assert.Throws<DeviceException>(() => HidCatalog.Request(HidCatalog.Match(stale)!, StatusQuery.Battery));
            count++;
        }
        Assert.Equal(15, count);
    }

    [Fact]
    public void WiredBlackSharkCannotAcceptARadioReplyOrStartAChargeQuery()
    {
        var device = Discovered(PromotedCables.Single(p => p.Protocol == HidProtocol.RazerAudio));
        var automatic = HidCatalog.Match(device with { AutomaticRead = true })!;
        var request = HidCatalog.Request(automatic, StatusQuery.Battery);
        Assert.Equal(0, request.Payload[9]);
        Assert.Equal(0x21, request.Payload[10]);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(automatic, StatusQuery.Charging));
        var manual = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Charging);
        Assert.Equal(0x2a, manual.Payload[10]);
        byte[] frame = new byte[64];
        new byte[] { 2, 2, 0x60, 0, 0, 0, 5, 0, 0x80, 0, 0x21, 1, 1, 40 }.CopyTo(frame, 0);
        for (int i = 1; i < 62; i++) frame[62] ^= frame[i];
        Assert.True(request.IsReply(frame));
        foreach (int offset in new[] { 2, 8, 9, 10, 11, 12 })
        {
            var other = frame.ToArray();
            other[offset] ^= 0x80;
            other[62] ^= 0x80;
            Assert.False(request.IsReply(other));
        }
    }
}
