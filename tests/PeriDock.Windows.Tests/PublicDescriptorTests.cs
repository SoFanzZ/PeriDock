using System.Globalization;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

// Only public layout facts from myfinder-device-battery/issues/{issue}.
// MI, page, usage, input, output, feature, input ID, optional absent name.
// No owner IDs, paths, raw packets or measured battery values. These tests
// validate selection, not access to the hardware or a successful reading.
public sealed class PublicDescriptorTests
{
    [Theory]
    [InlineData(4427, 0x046D, 0xC547, "USB Receiver",
        "2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;0 0001 0002 14 0 0 00;1 0001 0006 17 2 0 01;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(4023, 0x046D, 0xC539, "USB Receiver",
        "1 FFBC 0088 2 0 0 08;2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;2 FF00 0004 32 32 0 20;0 0001 0006 9 2 0 00;1 0001 0002 9 0 0 02;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(4102, 0x046D, 0xC09B, "PRO X 2",
        "2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;0 0001 0002 14 0 0 00;1 0001 0006 9 2 0 01;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(3635, 0x046D, 0xC091, "G903 LIGHTSPEED Wireless Gaming Mouse w/ HERO",
        "2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;0 0001 0002 9 0 0 00;1 0001 0006 9 2 0 01;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(3681, 0x046D, 0xC0A9, "X3 SUPERSTRIKE",
        "2 FF43 0301 7 7 0 10;2 FF43 0302 20 20 0 11;0 0001 0002 14 0 0 00;1 0001 0006 9 0 0 01;1 000C 0001 5 0 0 03")]
    [InlineData(3673, 0x046D, 0xC54F, "USB Receiver",
        "2 FF43 0301 7 7 0 10;2 FF43 0302 20 20 0 11;0 0001 0002 14 0 0 00;1 0001 0006 17 2 0 01;1 000C 0001 5 0 0 03")]
    [InlineData(4456, 0x046D, 0xC53F, "USB Receiver",
        "1 FFBC 0088 2 0 0 08;2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;2 FF00 0004 32 32 0 20;0 0001 0006 9 2 0 00;1 0001 0002 9 0 0 02;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(3418, 0x046D, 0xC54D, "USB Receiver",
        "2 FF00 0001 7 7 0 10;2 FF00 0002 20 20 0 11;0 0001 0002 14 0 0 00;1 0001 0006 17 2 0 01;1 000C 0001 5 0 0 03;1 0001 0080 2 0 0 04")]
    [InlineData(4366, 0x1532, 0x00B7, "Razer DeathAdder V3 Pro",
        "0 0001 0002 9 0 91 00;0 0001 0080 2 0 0 02 *;0 000C 0001 3 0 0 01 *;1 0001 0006 16 2 0 01;1 0001 0002 9 0 0 0A;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;1 0001 0000 16 0 0 08;1 0001 0000 16 0 0 09;2 0001 0006 9 2 0 00")]
    [InlineData(4118, 0x1532, 0x00E6, "Razer Viper V4 Pro",
        "4 FF13 0001 62 62 62 07;0 0001 0002 9 0 0 00;0 0001 0080 2 0 0 02 *;0 000C 0001 3 0 0 01 *;1 0001 0006 16 2 0 01;1 0001 0002 9 0 0 0A;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;2 0001 0006 9 2 0 00;3 000C 0001 0 0 91 -")]
    [InlineData(3765, 0x1532, 0x00A5, "Razer Viper V2 Pro",
        "0 0001 0002 9 0 91 00;1 0001 0006 16 0 0 01;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;2 0001 0006 9 2 0 00")]
    [InlineData(4210, 0x1532, 0x007A, "Razer Viper Ultimate",
        "0 0001 0002 9 0 91 00;0 000C 0001 3 0 0 01 *;1 0001 0006 16 0 0 01;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;2 0001 0006 9 2 0 00")]
    [InlineData(2813, 0x1532, 0x00C0, "Razer Viper V3 Pro",
        "0 0001 0002 9 0 91 00;0 0001 0080 2 0 0 02 *;0 000C 0001 3 0 0 01 *;1 0001 0006 16 0 0 01;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;2 0001 0006 9 2 0 00")]
    [InlineData(1971, 0x1532, 0x009F, "Razer Viper Mini Signature Edition",
        "0 0001 0002 9 0 91 00;1 0001 0006 16 2 0 01;1 0001 0002 9 0 0 0A;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;2 0001 0006 9 2 0 00")]
    [InlineData(4076, 0x1532, 0x00A6, "Razer Viper V2 Pro",
        "0 0001 0002 9 0 91 00;0 0001 0080 2 0 0 02 *;0 000C 0001 3 0 0 01 *;1 0001 0006 16 2 0 01;1 0001 0002 9 0 0 0A;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;1 0001 0000 16 0 0 08;1 0001 0000 16 0 0 09;2 0001 0006 9 2 0 00")]
    [InlineData(4518, 0x1532, 0x009C, "Razer DeathAdder V2 X HyperSpeed",
        "0 0001 0002 9 0 91 00;0 0001 0080 2 0 0 02 *;0 000C 0001 3 0 0 01 *;1 0001 0006 16 2 0 01;1 0001 0002 9 0 0 0A;1 000C 0001 16 0 0 02;1 0001 0080 16 0 0 03;1 0001 0000 16 0 0 04;1 0001 0000 16 0 0 05;1 0001 0000 16 0 0 08;1 0001 0000 16 0 0 09;2 0001 0006 9 2 0 00;3 000C 0001 2 0 0 08")]
    public void PublicWindowsLayoutsAreRecognizedInEitherOrder(int issue, ushort vid, ushort pid,
        string product, string layout)
    {
        static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
        static ushort Hex(string value) => ushort.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var ports = layout.Split(';').Select((row, i) =>
        {
            var f = row.Split(' ');
            var input = Number(f[3]);
            var output = Number(f[4]);
            var feature = Number(f[5]);
            var mi = Number(f[0]);
            byte? id = f[6] == "-" ? null : (byte)Hex(f[6]);
            var caps = new NativeDevices.HidCaps
            {
                Page = Hex(f[1]), Usage = Hex(f[2]), Input = (ushort)input,
                Output = (ushort)output, Feature = (ushort)feature, InputValues = 3, InputButtons = 1
            };
            bool pointer = caps is { Page: 1, Usage: 2 };
            var port = new HidInterface($"collection-{i}", vid, pid, 1, mi, caps.Page, caps.Usage, input, output, feature)
            {
                DedicatedReport = vid == 0x046d && NativeDevices.HidPlusReport(caps) == id ? id : null,
                PointerReport = vid == 0x1532 && pointer ? id : null,
                UnnumberedFeature = vid == 0x1532 &&
                    (pid == 0xe6 && mi == 3 && feature == 91 || NativeDevices.FixedMouseFeature(caps, pid, mi, id))
            };
            return new HidInventory.Collection(new string('A', 32), f.Length > 7 ? "" : product,
                "unused", port, new string('B', 32), null, null);
        }).ToArray();
        foreach (var order in new[] { ports, ports.Reverse().ToArray() })
        {
            var device = HidInventory.Assemble(order);
            Assert.True(device.AutoReadCandidate, $"#{issue} {product} {device.UsbMatch}");
            Assert.True(HidCatalog.Match(device)!.AutoReadCandidate);
            Assert.Null(device.SystemPercent);
            Assert.Equal(device.Link == LinkKind.Receiver ? AutomaticReadTrigger.Activity : AutomaticReadTrigger.Poll,
                device.AutomaticTrigger);
        }
    }
}
