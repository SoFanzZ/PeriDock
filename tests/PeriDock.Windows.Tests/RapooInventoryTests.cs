using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class RapooInventoryTests
{
    [Fact]
    public void UnnamedMt760NeedsTheEntireCompositeAndAUniquePassivePort()
    {
        HidInventory.Collection Port(string key, int mi, ushort page, ushort usage, int input,
            int output = 0, int feature = 0) => new("usb", "USB Mouse", "unused",
                new HidInterface(key, 0x24ae, 0x1870, 1, mi, page, usage, input, output, feature),
                "container", null, null, UsesBusName: true);
        HidInventory.Collection[] ports =
        [
            Port("status", 1, 0xff00, 2, 7, 7), Port("mouse", 0, 1, 2, 8),
            Port("keyboard", 1, 1, 6, 9, 2), Port("system", 1, 1, 0x80, 2),
            Port("media", 1, 0x0c, 1, 3), Port("extra", 1, 0xff00, 14, 32, 32),
            Port("settings", 2, 0xff01, 0, 29, 29, 29)
        ];
        var device = HidInventory.Assemble(ports);
        Assert.True(device.AutoReadCandidate && device.ListenOnly);
        Assert.Equal("Rapoo MT760", device.Name);
        Assert.Equal(LinkKind.Receiver, device.Link);
        for (int i = 0; i < ports.Length; i++)
            Assert.False(HidInventory.Assemble(ports.Where((_, j) => i != j).ToArray()).AutoReadCandidate);
        var status = ports[0];
        foreach (var bad in new[]
        {
            status with { Info = status.Info with { Interface = 0 } },
            status with { Info = status.Info with { DedicatedReport = 5 } },
            status with { Product = "Firmware updater" },
            status with { UsesBusName = false },
            status with { ContainerHint = "other" }
        })
        {
            ports[0] = bad;
            Assert.False(HidInventory.Assemble(ports).AutoReadCandidate);
        }
    }
}
