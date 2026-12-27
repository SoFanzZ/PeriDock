using System.Runtime.InteropServices;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Tests;

public sealed class StandardDescriptorTests
{
    [Fact]
    public void NumberedCommandsNeedEnoughBitsForTheirOwnReport()
    {
        var field = new ValueCaps { Report = 0xb3, Count = 63, Bits = 8 };
        var unrelated = field with { Report = 0xb5 };
        Assert.True(HasStatusFields([unrelated, field], 0xb3, 64));
        Assert.True(HasStatusFields([field with { Count = 1 }, field with { Count = 62 }], 0xb3, 64));
        Assert.False(HasStatusFields([field, field], 0xb3, 64));
        Assert.False(HasStatusFields([unrelated], 0xb3, 64));
        Assert.False(HasStatusFields([field with { Count = 62 }, unrelated], 0xb3, 64));
        Assert.False(HasStatusFields([field with { IsAlias = 1 }], 0xb3, 64));
        Assert.False(HasStatusFields([field with { Count = ushort.MaxValue, Bits = ushort.MaxValue }], 0xb3, 64));
        Assert.False(HasStatusFields([], 0, 1));
    }

    private static HidCaps Caps => new() { Page = 1, Usage = 6, Feature = 2, FeatureValues = 1, FeatureIndices = 1 };
    private static ValueCaps Battery => new()
    {
        Page = 6, Usage = 0x20, Absolute = 1, Flags = 2, Bits = 8, Minimum = 0, Maximum = 100, Count = 1,
        HasNull = 1, Report = 12, Collection = 5
    };

    [Fact]
    public void HeaderOffsetsFollowTheWindowsHidParserAbi()
    {
        Assert.Equal(64, Marshal.SizeOf<HidCaps>());
        Assert.Equal(46, (int)Marshal.OffsetOf<HidCaps>(nameof(HidCaps.InputButtons)));
        Assert.Equal(48, (int)Marshal.OffsetOf<HidCaps>(nameof(HidCaps.InputValues)));
        Assert.Equal(52, (int)Marshal.OffsetOf<HidCaps>(nameof(HidCaps.OutputButtons)));
        Assert.Equal(54, (int)Marshal.OffsetOf<HidCaps>(nameof(HidCaps.OutputValues)));
        Assert.Equal(60, (int)Marshal.OffsetOf<HidCaps>(nameof(HidCaps.FeatureValues)));
        Assert.Equal(72, Marshal.SizeOf<ValueCaps>());
        Assert.Equal(40, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.Minimum)));
        Assert.Equal(56, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.Usage)));
        Assert.Equal(72, Marshal.SizeOf<BinaryCaps>());
        Assert.Equal(56, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.First)));
        Assert.Equal(58, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.Last)));
    }

    [Fact]
    public void CheckBothStatusDirectionsWithoutReadingAnyDeviceTraffic()
    {
        var caps = new HidCaps { Page = 0xff60, InputValues = 1, OutputValues = 1 };
        Assert.True(MayHaveStatusReports(caps));
        Assert.False(MayHaveStatusReports(caps with { Page = 1 }));
        Assert.False(MayHaveStatusReports(caps with { OutputButtons = 1 }));
        Assert.False(MayHaveStatusReports(caps with { InputButtons = 1 }));
        Assert.False(MayHaveStatusReports(caps with { InputValues = 0 }));
        Assert.False(MayHaveStatusReports(caps with { OutputValues = ushort.MaxValue }));
        var field = new ValueCaps { Report = 9 };
        Assert.True(MatchesReportFields([field, field], 9));
        Assert.False(MatchesReportFields([], 9));
        Assert.False(MatchesReportFields([field with { IsAlias = 1 }], 9));
        Assert.False(MatchesReportFields([field, field with { Report = 0 }], 9));
        Assert.False(MatchesReportFields([field], 8));
    }

    [Fact]
    public void OnlyAUniqueReadOnlyBatteryFieldInItsOwnFeatureReportQualifies()
    {
        Assert.Equal(new BatteryFeature(12, 5, 8, 0, 100, true), FindBattery(Caps, [Battery]));
        Assert.Equal(0, FindBattery(Caps, [Battery with { Report = 0 }])!.ReportId);
        var multiple = Caps with { FeatureValues = 2, FeatureIndices = 2 };
        var other = Battery with { Page = 0xff05, Usage = 7 };
        Assert.NotNull(FindBattery(multiple, [other with { Report = 6 }, Battery]));
        Assert.Null(FindBattery(multiple, [other, Battery]));
        Assert.Null(FindBattery(multiple, [Battery, Battery with { Report = 9 }]));
        Assert.Null(FindBattery(multiple, [Battery, other with { Report = 0 }]));
        Assert.Null(FindBattery(multiple, [Battery]));
        Assert.Null(FindBattery(Caps with { FeatureButtons = 1 }, [Battery]));
        Assert.Null(FindBattery(Caps with { FeatureIndices = 2 }, [Battery]));
        Assert.Null(FindBattery(Caps with { Page = 0xff00 }, [Battery]));
        Assert.Null(FindBattery(Caps with { Feature = 0 }, [Battery]));
        Assert.Null(FindBattery(Caps with { Feature = 66 }, [Battery]));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(1, 4)]
    [InlineData(1, 6)]
    [InlineData(1, 5)]
    [InlineData(6, 1)]
    [InlineData(0x0b, 5)]
    [InlineData(0x0c, 1)]
    public void StandardRelativeCapacityRequiresAnIndependentZeroToHundredPercentFeature(ushort page, ushort usage)
    {
        var caps = Caps with { Page = page, Usage = usage };
        var field = Battery with { Page = 0x85, Usage = 0x64 };
        Assert.Equal(BatteryField.RelativeStateOfCharge, FindBattery(caps, [field])!.Field);
        Assert.Null(FindBattery(caps, [field with { Maximum = 255 }]));
        Assert.Null(FindBattery(caps, [field with { Minimum = 1 }]));
        Assert.Null(FindBattery(caps, [field with { Usage = 0x65 }]));
        Assert.Null(FindBattery(caps, [field with { Usage = 0x66 }]));
        Assert.Null(FindBattery(caps with { FeatureIndices = 2, FeatureValues = 2 },
            [field, Battery with { Report = 2 }]));
        Assert.Null(FindBattery(caps with { Page = 0x84, Usage = 4 }, [field]));
        Assert.Null(FindBattery(caps with { Page = 0xff00 }, [field]));
    }

    [Fact]
    public void RefusesVendorsArraysRelativeValuesAndUnknownOrInvalidRanges()
    {
        foreach (var item in new[]
        {
            Battery with { Page = 0xff00 }, Battery with { Usage = 0x29 }, Battery with { IsRange = 1 },
            Battery with { Absolute = 0 }, Battery with { Count = 2 }, Battery with { IsAlias = 1 },
            Battery with { Maximum = 256 }, Battery with { Maximum = 0 }, Battery with { Minimum = -1 },
            Battery with { Flags = 3 }, Battery with { Flags = 6 }, Battery with { Bits = 16 },
            Battery with { Bits = 7 }, Battery with { Bits = 0 }
        }) Assert.Null(FindBattery(Caps, [item]));
    }

    [Fact]
    public void StatusOnlySameReportAndCollectionSupportsBinaryRangesAndByteFields()
    {
        var range = new BinaryCaps { Page = 0x85, First = 0x44, Last = 0x46, IsRange = 1, Report = Battery.Report,
            Collection = Battery.Collection, Flags = 2, Absolute = 1 };
        var caps = Caps with { Feature = 3, FeatureButtons = 1, FeatureIndices = 4 };
        var feature = FindBattery(caps, [Battery], [range]);
        Assert.Equal(BatterySignals.Charging | BatterySignals.Discharging | BatterySignals.Full, feature!.ButtonSignals);
        Assert.Equal(3, feature.MinimumBytes);
        Assert.NotNull(FindBattery(caps, [Battery with { Report = 0 }], [range with { Report = 0 }]));
        var normal = Battery with { Page = 0x85, Usage = 0x44, Maximum = 1, HasNull = 0 };
        var mixed = caps with { Feature = 4, FeatureValues = 2 };
        var combined = FindBattery(mixed, [Battery, normal], [range with { First = 0x45 }]);
        Assert.Equal(BatterySignals.Charging, combined!.ValueSignals);
        Assert.Equal(BatterySignals.Discharging | BatterySignals.Full, combined.ButtonSignals);
        Assert.Equal(4, combined.MinimumBytes);
        Assert.Equal(BatterySignals.Full, DecodeBatteryUsages(combined.ButtonSignals, [0x46]));
        Assert.Equal(BatterySignals.None, DecodeBatteryUsages(combined.ButtonSignals, []));
        Assert.Throws<DeviceException>(() => DecodeBatteryUsages(combined.ButtonSignals, [0x44]));
        Assert.Throws<DeviceException>(() => DecodeBatteryUsages(combined.ButtonSignals, [0x45, 0x45]));
        Assert.Throws<DeviceException>(() => DecodeBatteryUsages(combined.ButtonSignals, [0x48]));
        Assert.Null(FindBattery(mixed, [Battery, normal], [range]));
        Assert.Null(FindBattery(caps with { Feature = 2 }, [Battery], [range]));
        Assert.Null(FindBattery(caps with { FeatureIndices = 3 }, [Battery], [range]));
        Assert.Null(FindBattery(caps with { FeatureButtons = 2 }, [Battery], [range, range]));
        foreach (var invalid in new[]
        {
            range with { Page = 7 }, range with { Last = 0x47 }, range with { First = 0x46, Last = 0x44 },
            range with { Flags = 0 }, range with { Flags = 6 }, range with { Flags = 0x42 }, range with { Report = 5 },
            range with { Absolute = 0 }, range with { Collection = 4 }, range with { IsAlias = 1 }
        }) Assert.Null(FindBattery(caps, [Battery], [invalid]));
        var scalar = Caps with { FeatureIndices = 2, FeatureValues = 2, Feature = 3 };
        Assert.Equal(BatterySignals.Charging, FindBattery(scalar, [Battery, normal])!.ValueSignals);
        Assert.Equal(BatterySignals.Charging, FindBattery(scalar,
            [Battery with { Report = 0 }, normal with { Report = 0 }])!.ValueSignals);
        foreach (var invalid in new[]
        {
            normal with { Usage = 0x42 }, normal with { Maximum = 2 }, normal with { Minimum = 1 },
            normal with { Bits = 16 }, normal with { HasNull = 1 }, normal with { Count = 2 },
            normal with { Absolute = 0 }, normal with { Flags = 6 }, normal with { IsAlias = 1 },
            normal with { Page = 7 }, normal with { Collection = 3 }
        }) Assert.Null(FindBattery(scalar, [Battery, invalid]));
    }

    [Fact]
    public void IndependentControlsMustFitTogetherWithinEachNumberedReport()
    {
        var binary = new BinaryCaps { Page = 0xff60, First = 1, Last = 8, Report = 6, IsRange = 1,
            Flags = 2, Absolute = 1 };
        var more = binary with { First = 9, Last = 17 };
        var caps = Caps with { Feature = 3, FeatureButtons = 2, FeatureIndices = 18 };
        Assert.Null(FindBattery(caps, [Battery], [binary, more]));
        Assert.NotNull(FindBattery(caps, [Battery], [binary, more with { Report = 7 }]));
        var scalar = Battery with { Page = 0xff60, Usage = 4, Report = 6 };
        var mixed = caps with { FeatureValues = 2, FeatureButtons = 1, FeatureIndices = 10 };
        Assert.NotNull(FindBattery(mixed, [scalar, Battery], [binary]));
        Assert.Null(FindBattery(mixed, [scalar with { Count = 2 }, Battery], [binary]));
        Assert.Null(FindBattery(mixed, [scalar with { Count = 0 }, Battery], [binary]));
        Assert.Null(FindBattery(mixed, [scalar with { Count = 65535, Bits = 65535 }, Battery], [binary]));
        Assert.NotNull(FindBattery(mixed, [scalar with { Count = 2, Report = 7 }, Battery], [binary]));
    }

    [Fact]
    public void IndependentNumberedSettingsDoNotDisqualifyOrJoinTheBatteryReport()
    {
        var charging = new BinaryCaps { Page = 0x85, First = 0x44, Report = Battery.Report,
            Collection = Battery.Collection, Flags = 2, Absolute = 1 };
        var controls = charging with { Page = 0xff60, Report = 6, Collection = 7, IsRange = 1, First = 1, Last = 12 };
        var caps = Caps with { Feature = 3, FeatureButtons = 2, FeatureIndices = 14 };
        foreach (ushort page in new ushort[] { 8, 9, 0x0c, 0xff60 })
        {
            var feature = FindBattery(caps, [Battery], [controls with { Page = page }, charging]);
            Assert.Equal(Battery.Report, feature!.ReportId);
            Assert.Equal(BatterySignals.Charging, feature.Signals);
            Assert.Equal(3, feature.MinimumBytes);
        }
        var independent = caps with { FeatureButtons = 1, FeatureIndices = 13 };
        Assert.Equal(BatterySignals.None, FindBattery(independent, [Battery], [controls])!.Signals);
        Assert.Null(FindBattery(independent with { Feature = 2 }, [Battery], [controls]));
        Assert.Null(FindBattery(independent with { FeatureIndices = 12 }, [Battery], [controls]));
        Assert.Null(FindBattery(independent, [Battery with { Report = 0 }], [controls]));
        foreach (var bad in new[]
        {
            controls with { Report = 0 }, controls with { Report = Battery.Report }, controls with { Page = 7 },
            controls with { Page = 0x85 }, controls with { Page = 6 }, controls with { IsAlias = 1 },
            controls with { Absolute = 0 }, controls with { First = 0 }, controls with { First = 13 },
            controls with { Flags = 0 }, controls with { Flags = 6 }, controls with { IsRange = 2 }
        }) Assert.Null(FindBattery(independent, [Battery], [bad]));
        var largest = independent with { Feature = 9, FeatureIndices = 65 };
        Assert.NotNull(FindBattery(largest, [Battery], [controls with { Last = 64 }]));
        Assert.Null(FindBattery(largest with { Feature = 10, FeatureIndices = 66 }, [Battery], [controls with { Last = 65 }]));
    }

    [Fact]
    public async Task NativeReadCannotStartWithoutAHealthyWatcher()
    {
        await using var source = new WindowsDiscovery();
        var hid = new WindowsHid(source);
        var device = new Endpoint(new("dummy", LinkKind.Usb), "test", DeviceKind.Keyboard, LinkState.Unknown,
            PreviewProtocol: true) { StandardBatteryPreview = true };
        var denied = Assert.Throws<DeviceException>(() => hid.ReadBattery(device, default));
        Assert.Equal(Failure.PreviewDisabled, denied.Reason);
        Assert.Throws<OperationCanceledException>(() => hid.ReadBattery(device, new CancellationToken(true)));
    }
}
