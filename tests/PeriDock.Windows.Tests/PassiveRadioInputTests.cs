using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Synthetic collection metadata and read-only status bytes. No HID enumeration.
public sealed class PassiveRadioInputTests
{
    [Theory]
    [InlineData(0x391d, 0x2a03, "VGN V98Pro V4 8K 2.4G Dongle", 3)]
    [InlineData(0x391d, 0x2a04, "VGN V98Pro V4 2.4G Dongle", 1)]
    [InlineData(0x3837, 0x600a, "MCHOSE V9 Turbo+", 0)]
    [InlineData(0x3837, 0x600d, "MCHOSE V9 Turbo", 0)]
    [InlineData(0x291d, 0x385d, "MCHOSE V9 PRO", 0)]
    [InlineData(0x7768, 0x6426, "AJAZZ NearLink", 1)]
    [InlineData(0x1038, 0x2270, "Arctis Nova Elite", 3)]
    [InlineData(0x1038, 0x2290, "Arctis Nova Pro Omni", 3)]
    [InlineData(0x1038, 0x2264, "SteelSeries Arctis Nova 5X", 5)]
    [InlineData(0x1038, 0x2269, "Arctis Nova 3P Wireless", 5)]
    [InlineData(0x1038, 0x226d, "Arctis Nova 3X Wireless", 5)]
    [InlineData(0x1038, 0x22a1, "Arctis Nova 7", 5)]
    [InlineData(0x1038, 0x22a5, "Arctis Nova 7X", 5)]
    [InlineData(0x1038, 0x22a7, "Arctis Nova 7P", 5)]
    public async Task WindowsSelectsOneVendorStreamAndRejectsNonBatteryReports(ushort vid, ushort pid,
        string product, int mi)
    {
        var nodes = new List<HidInventory.Collection>();
        void Port(string key, int index, ushort page, ushort usage, int input, int output, int feature = 0)
        {
            var port = new HidInterface(key, vid, pid, 1, index, page, usage, input, output, feature);
            nodes.Add(new(new string('A', 32), product, "unused", port, new string('B', 32), null, null));
        }
        string[] frames;
        if (vid == 0x391d)
        {
            Port("keys", pid == 0x2a03 ? 2 : 1, 1, 6, 21, 0);
            Port("pointer", pid == 0x2a03 ? 0 : 1, 1, 2, 8, 0);
            Port("status", mi, 0xff60, 0x61, 64, 64);
            frames = ["09FE0201", "0987000001000255", "09FE053210", "09FE0201", "09FE0200", "09FE0531"];
        }
        else if (vid == 0x1038 && mi == 5)
        {
            Port("commands", 3, 0xffc0, 1, 65, 65, pid is 0x2269 or 0x226d ? 1025 : 515);
            Port("status", mi, 0xff00, 1, 65, 65);
            frames = ["00B0030064", "00BB01", "00B732", "00B902", "00B764", "00B903", "00B731"];
        }
        else if (vid == 0x1038)
        {
            Port("commands", mi, 0xffc0, 1, 64, 64, 1036);
            Port("status", mi, 0xff00, 1, 64, 64, 64);
            frames = ["01B0000000004164", "07B7326402", "07B5000004", "07B7326302", "07B5000008", "07B7316208"];
        }
        else if (vid == 0x7768)
        {
            Port("keys", 0, 1, 6, 9, 0);
            Port("pointer", 0, 1, 2, 7, 0);
            Port("settings", mi, 0xffb1, 1, 0, 13);
            Port("sibling", mi, 0xffb3, 1, 10, 10);
            Port("status", mi, 0xffb2, 1, 64, 64);
            frames = ["06050100", "06FA0200000600", "06FA030000033200", "06FA030000030000", "06FA030000033101"];
        }
        else
        {
            Port("volume", mi, 12, 1, 3, 0);
            Port("buttons", mi, 0xff21, 1, 2, 2, 16);
            if (vid == 0x3837) Port("sibling", mi, 0xff82, 1, 64, 64);
            Port("status", mi, 0xff90, 1, 64, 64);
            frames = ["55650100", "55653202", "55220405", "5565321A", "55653103"];
        }
        var endpoint = HidInventory.Assemble(nodes);
        Assert.True(endpoint.AutoReadCandidate);
        foreach (var port in nodes.Where(node => node.Info.HandleKey is "status" or "commands"))
        {
            var fallback = nodes.Select(n => n == port ? n with { UsesBusName = true } : n).ToArray();
            Assert.False(HidInventory.Assemble(fallback).AutoReadCandidate);
            var conflict = nodes.Select(n => n == port ? n with { Product = "Different receiver" } : n).ToArray();
            Assert.False(HidInventory.Assemble(conflict).AutoReadCandidate);
        }
        Assert.Equal(vid == 0x7768 ? LinkKind.NearLink : LinkKind.Receiver, endpoint.Link);
        Assert.True(endpoint.ListenOnly || endpoint.AutomaticTrigger == AutomaticReadTrigger.Push);
        var target = HidCatalog.Match(endpoint with { ListenOnly = true, Method = BatteryMethod.PassiveReport })!;
        var statusPort = target.PushOnly ? PushBattery.Input(target) : target.Collection;
        Assert.Equal("status", statusPort.HandleKey);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.True(WindowsHid.Fits(statusPort, request));
        Assert.Equal(HidExchange.Listen, request.Exchange);
        Assert.Empty(request.Payload);
        var stream = new byte[frames.Length * request.ReplyLength];
        for (int i = 0; i < frames.Length; i++) Convert.FromHexString(frames[i]).CopyTo(stream, i * request.ReplyLength);
        using var input = new MemoryStream(stream, writable: false);
        using var lease = new MemoryStream();
        var updates = new List<Observation>();
        await using var subscription = new PassiveInput(input, lease, target, updates.Add, () => true, new FakeTimeProvider());
        Assert.Equal(Failure.Disconnected, await subscription.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(input.CanRead || lease.CanRead);
        Assert.Collection(updates,
            first => Assert.Equal(50, Assert.Single(first.Cells).Percent),
            lost => Assert.Equal(vid == 0x7768 ? Failure.Pending : Failure.Disconnected, lost.Error),
            last => Assert.Equal(49, Assert.Single(last.Cells).Percent));
    }
}
