using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class RazerPortTests
{
    [Fact]
    public void FeatureCheckExcludesKeyboardInputWrongManufacturerAndWrongReportSize()
    {
        var mouse = new HidInterface("fake", 0x1532, 0x00c1, 1, 0, 1, 2, 9, 0, 91);
        var consumer = new HidInterface("fake", 0x1532, 0x00e6, 1, 3, 12, 1, 0, 0, 91);
        Assert.True(WindowsHid.IsRazerMailbox(mouse));
        Assert.True(WindowsHid.IsRazerMailbox(consumer));
        foreach (var port in new[] { mouse, consumer })
        {
            Assert.False(WindowsHid.IsRazerMailbox(port with { Usage = 6 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { Interface = 1 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { Vid = 0xdead }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { FeatureLength = 62 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { OutputLength = 91 }));
        }
    }
}
