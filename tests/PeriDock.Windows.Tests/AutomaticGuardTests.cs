using PeriDock.Adapters.Hid;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class AutomaticGuardTests
{
    [Fact]
    public void Wh80RequiresItsExactDedicatedArrayAndFirmware()
    {
        var device = new NativeDevices.Attributes { Vid = 0x19f5, Pid = 0xa011, Revision = 0x0116 };
        var caps = new NativeDevices.HidCaps { Page = 1, Input = 65, Output = 65, InputValues = 1, OutputValues = 1 };
        Assert.False(NativeDevices.MayHaveStatusReports(caps));
        Assert.True(NativeDevices.Wh80Arrays(device, 1, caps));
        Assert.False(NativeDevices.Wh80Arrays(device, 2, caps));
        Assert.False(NativeDevices.Wh80Arrays(device with { Revision = 0x0117 }, 1, caps));
        Assert.False(NativeDevices.Wh80Arrays(device with { Pid = 0x1030 }, 1, caps));
        var payload = new NativeDevices.ValueCaps { Page = 1, Usage = 2, Bits = 8, Count = 64 };
        Assert.True(NativeDevices.IsWh80Field(payload));
        Assert.True(NativeDevices.IsWh80Field(payload with { Page = 0xff01 }));
        Assert.False(NativeDevices.IsWh80Field(payload with { Page = 7 }));
        Assert.False(NativeDevices.IsWh80Field(payload with { Page = 12 }));
        Assert.False(NativeDevices.IsWh80Field(payload with { Report = 4 }));
        Assert.False(NativeDevices.IsWh80Field(payload with { IsRange = 1 }));
        Assert.False(NativeDevices.IsWh80Field(payload with { Count = 8, Bits = 64 }));
        foreach (var other in new[] { caps with { Usage = 6 }, caps with { Usage = 2 }, caps with { OutputButtons = 1 },
            caps with { InputButtons = 1 }, caps with { Feature = 65 }, caps with { InputValues = 2 } })
            Assert.False(NativeDevices.Wh80Arrays(device, 1, other));
    }

    [Fact]
    public void UnnumberedFeatureMustBeTheOnlyIdAndExactly64BytesOfData()
    {
        var layout = new FeatureReportLayout(0, 65);
        var payload = new NativeDevices.ValueCaps { Bits = 8, Count = 64 };
        Assert.True(NativeDevices.MatchesFeatureLayout([payload], 65, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload], 64, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload], 65, new(0, 65, 6, 65)));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload, payload with { Report = 3 }], 65, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload with { IsAlias = 1 }], 65, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload with { Count = 63 }], 65, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([payload], 65, new(5, 65)));
    }

    [Fact]
    public void CableStatusYieldsBeforeUsingTheMailbox()
    {
        foreach (var protocol in new[] { HidProtocol.Aurora, HidProtocol.DriverCore, HidProtocol.Aerox, HidProtocol.RazerAudio,
            HidProtocol.VgnBoard, HidProtocol.CounterBoard, HidProtocol.ByV4, HidProtocol.NuPhy,
            HidProtocol.VgnKc2, HidProtocol.Keychron8K, HidProtocol.NinjaPower, HidProtocol.Evision,
            HidProtocol.Haste2, HidProtocol.Pulsefire })
        {
            Assert.True(WindowsHid.AutomaticMailboxFree(protocol, _ => false));
            Assert.False(WindowsHid.AutomaticMailboxFree(protocol, _ => true));
            Assert.False(WindowsHid.AutomaticMailboxFree(protocol, _ => throw new UnauthorizedAccessException()));
        }
    }

    [Fact]
    public void CollectionOrdinalMustBelongToTheNamedInterface()
    {
        const string path = @"\\?\HID#VID_1532&PID_00C1&MI_01&Col02#example";
        Assert.Equal((byte)2, HidInventory.RazerCollection(path, 0xc1));
        Assert.Null(HidInventory.RazerCollection(path, 0xc0));
        Assert.Null(HidInventory.RazerCollection(@"\\?\hid#vid_1532&pid_00c1&mi_01#other&col02#suffix", 0xc1));
    }

    [Fact]
    public void LegacyAndPassthroughArraysMustMatchBothWidthsAndReportIds()
    {
        var caps = new NativeDevices.HidCaps { Page = 0xff00, Usage = 1, Input = 7, Output = 7 };
        Assert.Equal((byte)0x10, NativeDevices.HidPlusReport(caps));
        Assert.Equal((byte)0x11, NativeDevices.HidPlusReport(caps with
            { Page = 0xff43, Usage = 0x302, Input = 20, Output = 20 }));
        Assert.Null(NativeDevices.HidPlusReport(caps with { Output = 20 }));
        Assert.Null(NativeDevices.HidPlusReport(caps with { Feature = 7 }));
        Assert.Null(NativeDevices.HidPlusReport(caps with { Page = 0xff43 }));
        var field = new NativeDevices.BinaryCaps { Report = 0x10 };
        Assert.True(NativeDevices.HidPlusArray(field, 0x10));
        Assert.False(NativeDevices.HidPlusArray(field, 0x11));
        Assert.False(NativeDevices.HidPlusArray(field with { IsAlias = 1 }, 0x10));
        Assert.False(NativeDevices.HidPlusArray(field with { Flags = 2 }, 0x10));
    }

    [Fact]
    public void ProcessCheckNeverFallsThroughWhenVendorUtilityIsActiveOrInspectionFails()
    {
        foreach (var protocol in new[] { HidProtocol.RazerFeature, HidProtocol.HidPlus })
        {
            Assert.True(WindowsHid.AutomaticMailboxFree(protocol, _ => false));
            Assert.False(WindowsHid.AutomaticMailboxFree(protocol, _ => throw new UnauthorizedAccessException()));
            var names = protocol == HidProtocol.RazerFeature
                ? new[] { "Razer Synapse", "RazerAppEngine", "Razer Synapse Service" }
                : new[] { "lghub_agent", "lghub", "LCore", "OnboardMemoryManager" };
            foreach (var name in names)
                Assert.False(WindowsHid.AutomaticMailboxFree(protocol, n => n == name));
        }
    }

    [Theory]
    [InlineData(0, 91)]
    [InlineData(16, 7)]
    [InlineData(17, 20)]
    public void RejectShortPaddedMixedOrAliasPayloads(byte id, int size)
    {
        var f = new NativeDevices.ValueCaps { Report = id, Bits = 8, Count = (ushort)(size - 1) };
        Assert.True(NativeDevices.SinglePayload([f], id, size));
        Assert.False(NativeDevices.SinglePayload([f], id, size + 1));
        Assert.False(NativeDevices.SinglePayload([f, f with { Report = 3 }], id, size));
        Assert.False(NativeDevices.SinglePayload([f with { IsAlias = 1 }], id, size));
        Assert.False(NativeDevices.SinglePayload([f with { IsRange = 1 }], id, size));
        Assert.False(NativeDevices.SinglePayload([f with { Bits = 1 }], id, size));
    }

    [Fact]
    public void OmittedConstantFieldsRequireTheExactUnnumberedMouseDescriptor()
    {
        var caps = new NativeDevices.HidCaps
            { Page = 1, Usage = 2, Input = 9, Feature = 91, InputValues = 3, InputButtons = 1 };
        Assert.True(NativeDevices.FixedMouseFeature(caps, 0xc1, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps, 0xc1, 0, null));
        Assert.False(NativeDevices.FixedMouseFeature(caps, 0xc1, 0, 10));
        Assert.False(NativeDevices.FixedMouseFeature(caps, 0xc1, 1, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps, 0xffff, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps with { FeatureValues = 1 }, 0xc1, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps with { FeatureButtons = 1 }, 0xc1, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps with { FeatureIndices = 1 }, 0xc1, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps with { Usage = 6 }, 0xc1, 0, 0));
        Assert.False(NativeDevices.FixedMouseFeature(caps with { Input = 14 }, 0xc1, 0, 0));
        Assert.True(NativeDevices.FixedMouseFeature(caps with { Input = 14 }, 0x7a, 0, 0));
    }
}
