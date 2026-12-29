using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Shell;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    // Reconstruct the public usage topology with synthetic lengths and handles.
    // Neither a real USB transaction nor a measurement on a physical mouse.
    private static HidInventory.Collection[] Type33(ushort pid)
    {
        var profile = DriverCore.Profiles.Single(p => p.Vid == 0x373e && p.Pid == pid);
        HidInventory.Collection Part(string key, HidShape shape) => Node(profile, key, shape) with { Product = "TYPE33ES" };
        return [
            Part("mouse", new(1, 2, 8, 0, 0, 0)),
            Part("media", new(12, 1, 3, 0, 0, 1)),
            Part("system", new(1, 0x80, 2, 0, 0, 1)),
            Part("keys", new(1, 6, 9, 2, 0, 1)),
            Part("secondary", new(0xffa0, 1, 0, 0, 17, 1)),
            Part("extra", new(0xffff, 1, 0, 0, 65, 1)),
            Part("status", profile.Channel)
        ];
    }

    [Theory]
    [InlineData(0x0084, true)]
    [InlineData(0x0054, false)]
    public async Task CompositeType33UsesOnlyItsOwnStatusInterface(ushort pid, bool wireless)
    {
        var parts = Type33(pid);
        var device = HidInventory.Assemble(parts.Reverse().ToArray());
        Assert.Equal("LunaFury TYPE33ES", device.Label);
        Assert.Equal("https://mouse.lunafury.games/", WindowsIntegration.DefaultDriverUrl(device.Vendor));
        Assert.Equal("status", HidCatalog.Match(device)!.Collection.HandleKey);
        Assert.True(device.AutoReadCandidate);
        Assert.Equal(wireless ? LinkKind.Receiver : LinkKind.Cable, device.Link);
        var replay = new Replay();
        var clock = new CatalogClock();
        await using var monitor = new DeviceMonitor(new SingleEndpoint(device),
            [new HidBatteryAdapter(replay, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        if (wireless)
        {
            Assert.Empty(replay.Queries);
            var hint = Assert.Single(monitor.ReceiverActivityTargets());
            Assert.Equal("mouse", hint.InterfaceKey);
            Assert.False(monitor.RequestReceiverWake(hint with { InterfaceKey = "keys" }));
            Assert.True(monitor.RequestReceiverWake(hint));
            clock.Advance(TimeSpan.FromSeconds(1));
            await monitor.CheckReceiverLinksAsync(false);
        }
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        await monitor.RefreshAsync(true);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        foreach (string conflict in new[] { "TYPE33EP", "TYPE33EL", "TYPE33ES Bootloader" })
        {
            var mixed = HidInventory.Assemble([parts[0] with { Product = conflict }, .. parts.Skip(1)]);
            Assert.False(mixed.AutoReadCandidate);
            Assert.Null(HidCatalog.Match(mixed));
        }
    }

    [Fact]
    public async Task SlowReceiversExtendOnlyTheLastWaitAndStopOnBusy()
    {
        var target = HidCatalog.Match(HidInventory.Assemble(Type33(0x0084)))!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(550, request.FinalFeatureDelayMs);
        var aurora = HidCatalog.Profiles.Single(p => p.Vid == 0x37b0 && p.Pid == 1);
        var slow = HidCatalog.Request(HidCatalog.Match(Discovered(aurora))!, StatusQuery.Battery);
        Assert.Equal(1550, slow.FinalFeatureDelayMs);
        int writes = 0, reads = 0;
        var packet = await WindowsHid.TransferFeatureAsync(target.Collection, request, (bytes, send) =>
        {
            if (send) { writes++; return; }
            reads++;
            Convert.FromHexString("00A30002020083004D").CopyTo(bytes, 0);
        }, () => { }, default);
        Assert.Equal((1, 1), (writes, reads));
        Assert.Equal(Failure.Busy, DriverCore.Decode(packet.Span, DateTimeOffset.UnixEpoch).Error);
    }

    [Fact]
    public async Task PendingReplyAndEchoOnlyRereadTheSameFeature()
    {
        var device = HidInventory.Assemble(Type33(0x0084));
        var target = HidCatalog.Match(device with { AutomaticRead = true, RespondingToInput = true })!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        var port = target.Collection;
        int sends = 0, reads = 0;
        void Exchange(byte[] bytes, bool send)
        {
            if (send) { sends++; Assert.Equal(request.Payload, bytes); return; }
            Assert.All(bytes, b => Assert.Equal(0, b));
            switch (++reads)
            {
                case 1: request.Payload.CopyTo(bytes, 0); break;
                case 2: Convert.FromHexString("00A00002020083004D").CopyTo(bytes, 0); break;
                case 3: Convert.FromHexString("00A100020200830134").CopyTo(bytes, 0); break;
            }
        }
        var packet = await WindowsHid.TransferFeatureAsync(port, request, Exchange, () => { }, CancellationToken.None);
        Assert.Equal((1, 3), (sends, reads));
        Assert.Equal(52, Assert.Single(DriverCore.Decode(packet.Span, DateTimeOffset.UnixEpoch).Cells).Percent);
        Assert.True(WindowsHid.MatchesFeaturePath(@"\\?\HID#VID_373E&PID_0084&MI_02#example", port));
        Assert.False(WindowsHid.MatchesFeaturePath(@"\\?\hid#vid_373e&pid_0084&mi_01#example", port));
        Assert.False(WindowsHid.MatchesFeaturePath(@"\\?\hid#vid_373e&pid_b084&mi_02#example", port));
        Assert.False(WindowsHid.MatchesFeaturePath(@"\\?\hid#vid_373e&pid_0054&mi_02#example", port));
        Assert.Equal(Vendor.Other, DeviceNames.Brand("Unknown Mouse", 0x373e));
        foreach (var other in new[] { "DriverCore", "LunaFury", "batteryhub-taskbar" })
            Assert.False(WindowsHid.AutomaticMailboxFree(HidProtocol.DriverCore, name => name == other));
    }
}
