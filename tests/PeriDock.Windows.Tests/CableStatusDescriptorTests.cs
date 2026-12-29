using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class CableStatusDescriptorTests
{
    [Fact]
    public void OnlyCompleteAndIndependentDirectionalPayloadsProvideEvidence()
    {
        NativeDevices.ValueCaps input = new() { Report = 2, Bits = 8, Count = 63 };
        NativeDevices.ValueCaps output = new() { Report = 0x81, Bits = 8, Count = 63 };
        var pair = NativeDevices.DirectionalReports([input], 64, [output], 64);
        Assert.Equal(new HidReportIds(0x81, 2), pair);
        Assert.Equal(pair, NativeDevices.DirectionalReports(
            [input with { Count = 10 }, input with { Count = 53 }], 64, [output], 64));
        Assert.Null(NativeDevices.DirectionalReports([], 64, [output], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 64, [input], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 64, [output, input], 64));
        Assert.Null(NativeDevices.DirectionalReports([input, output], 64, [output], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 64, [output with { Report = 0 }], 64));
        Assert.Null(NativeDevices.DirectionalReports([input with { IsAlias = 1 }], 64, [output], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 64, [output with { Count = 62 }], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 65, [output], 64));
        Assert.Null(NativeDevices.DirectionalReports([input], 64, [output], 63));
    }

    [Fact]
    public void VendorInterfaceAndOrdinalAreRecheckedOnTheResolvedPath()
    {
        const string path = @"\\?\HID#VID_3837&PID_4031&MI_02&Col02#instance";
        HidInterface mouse = new("a", 0x3837, 0x4031, 1, 2, 0xff01, 1, 64, 64, 0)
            { CollectionNumber = 2, DedicatedReport = 0x4d };
        Assert.Equal((byte)2, HidInventory.MchoseCollection(path));
        Assert.True(WindowsHid.MatchesCableStatusPath(path, mouse));
        Assert.False(WindowsHid.MatchesCableStatusPath(path, mouse with { CollectionNumber = null }));
        Assert.False(WindowsHid.MatchesCableStatusPath(path, mouse with { DedicatedReport = 0x4e }));
        foreach (string other in new[] { @"\\?\hid#vid_3837&pid_4031&mi_03&col02#instance",
            @"\\?\hid#vid_3837&pid_4031&mi_02&col01#instance",
            @"\\?\hid#vid_3837&pid_4031&mi_02&col020#instance",
            @"\\?\hid#vid_3837&pid_4031&mi_02#instance&col02#extra",
            @"\\?\hid#vid_3837&pid_1018&mi_02&col02#instance" })
            Assert.False(WindowsHid.MatchesCableStatusPath(other, mouse));

        HidInterface keyboard = new("b", 0x2dc8, 0x2028, 1, 2, 0xffa0, 1, 64, 64, 0)
            { DirectionalReports = new(0x81, 2) };
        const string key = @"\\?\hid#vid_2dc8&pid_2028&mi_02";
        Assert.True(WindowsHid.MatchesCableStatusPath(key + "#instance", keyboard));
        Assert.True(WindowsHid.MatchesCableStatusPath(key + "&col01#instance", keyboard));
        Assert.False(WindowsHid.MatchesCableStatusPath(key + "0#instance", keyboard));
        Assert.False(WindowsHid.MatchesCableStatusPath(key + "&col00#instance", keyboard));
        Assert.False(WindowsHid.MatchesCableStatusPath(key + "&col11#instance", keyboard with { Interface = 1 }));
        Assert.False(WindowsHid.MatchesCableStatusPath(path, keyboard));
    }
}
