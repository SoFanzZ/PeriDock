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
        Assert.Equal(32, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.UnitsExponent)));
        Assert.Equal(36, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.Units)));
        Assert.Equal(40, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.Minimum)));
        Assert.Equal(56, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.Usage)));
        Assert.Equal(58, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.LastUsage)));
        Assert.Equal(68, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.DataIndex)));
        Assert.Equal(70, (int)Marshal.OffsetOf<ValueCaps>(nameof(ValueCaps.LastDataIndex)));
        Assert.Equal(72, Marshal.SizeOf<BinaryCaps>());
        Assert.Equal(56, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.First)));
        Assert.Equal(58, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.Last)));
        Assert.Equal(68, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.DataIndex)));
        Assert.Equal(70, (int)Marshal.OffsetOf<BinaryCaps>(nameof(BinaryCaps.LastDataIndex)));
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
        var other = Battery with { Page = 0xff05, Usage = 7, DataIndex = 1 };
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
    [InlineData(1, 7)]
    [InlineData(1, 5)]
    [InlineData(6, 1)]
    [InlineData(0x0b, 5)]
    [InlineData(0x0c, 1)]
    [InlineData(0x0c, 5)]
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
            Battery with { Bits = 7, Maximum = 128 }, Battery with { Bits = 0 }, Battery with { Bits = 1, Maximum = 1 },
            Battery with { Units = 0xF0D121 }, Battery with { UnitsExponent = 1 }, Battery with { HasNull = 2 }
        }) Assert.Null(FindBattery(Caps, [item]));
    }

    [Theory]
    [InlineData(2, 3, 2)]
    [InlineData(3, 5, 2)]
    [InlineData(4, 10, 2)]
    [InlineData(7, 100, 2)]
    [InlineData(9, 511, 3)]
    [InlineData(12, 4095, 3)]
    [InlineData(16, 65535, 3)]
    [InlineData(32, 100, 5)]
    public void StatusFieldsMustFitTheirDeclaredLogicalAndPhysicalBudget(ushort bits, int maximum, ushort length)
    {
        var caps = Caps with { Feature = length };
        var level = Battery with { Bits = bits, Maximum = maximum };
        Assert.Equal(length, FindBattery(caps, [level])!.MinimumBytes);
        Assert.Null(FindBattery(caps with { Feature = (ushort)(length - 1) }, [level]));
        Assert.Null(FindBattery(caps, [level with { Maximum = bits < 32 ? 1 << bits : 101 }]));
        Assert.Null(FindBattery(caps, [level with { Units = 1 }]));
        Assert.Null(FindBattery(caps, [level with { UnitsExponent = 0x0f }]));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(16)]
    [InlineData(24)]
    [InlineData(32)]
    public void ExplicitScalarFlagsRespectTheirActualWidth(ushort width)
    {
        var power = Battery with { DataIndex = 1, Page = 0x85, Usage = 0x44, Maximum = 1, HasNull = 0, Bits = width };
        ushort bytes = (ushort)(2 + (width + 7) / 8);
        var caps = Caps with { FeatureValues = 2, FeatureIndices = 2, Feature = bytes };
        var field = FindBattery(caps, [power, Battery]);
        Assert.NotNull(field);
        Assert.Equal(BatterySignals.Charging, field.ValueSignals);
        Assert.Equal(bytes, field.MinimumBytes);
        Assert.Equal(field, FindBattery(caps, [Battery, power]));
        Assert.Null(FindBattery(caps with { Feature = (ushort)(bytes - 1) }, [power, Battery]));
        foreach (var invalid in new[] { power with { Maximum = 2 }, power with { HasNull = 1 },
            power with { Count = 2 }, power with { Flags = 0x42 }, power with { Absolute = 0 },
            power with { Collection = 4 }, power with { DataIndex = 0 }, power with { Units = 4 } })
            Assert.Null(FindBattery(caps, [Battery, invalid]));
    }

    [Fact]
    public void DataIndicesAndSignalWidthsAreIndependentOfDescriptorOrder()
    {
        var gauge = Battery with { Bits = 7, DataIndex = 3 };
        var charging = Battery with { DataIndex = 1, Page = 0x85, Usage = 0x44, HasNull = 0, Maximum = 1 };
        var unplugged = charging with { DataIndex = 0, Usage = 0x45, Bits = 16 };
        var full = new BinaryCaps { Page = 0x85, First = 0x46, Report = Battery.Report, Collection = Battery.Collection,
            DataIndex = 2, Absolute = 1, Flags = 2 };
        for (ushort bits = 0; bits <= 34; bits++)
        {
            var power = charging with { Bits = bits };
            ushort length = (ushort)(4 + (bits + 7) / 8);
            var caps = Caps with { FeatureValues = 3, FeatureButtons = 1, FeatureIndices = 4, Feature = length };
            var feature = FindBattery(caps, [power, gauge, unplugged], [full]);
            if (bits is < 2 or > 32)
            {
                Assert.Null(feature);
                continue;
            }
            Assert.NotNull(feature);
            Assert.Equal(length, feature.MinimumBytes);
            Assert.Equal(new BatterySignalWidths(bits == 8 ? (byte)0 : (byte)bits, 16), feature.SignalWidths);
            Assert.Equal(feature, FindBattery(caps, [gauge, unplugged, power], [full]));
            Assert.Null(FindBattery(caps with { Feature = (ushort)(length - 1) }, [power, gauge, unplugged], [full]));
            Assert.Null(FindBattery(caps, [power, gauge, unplugged], [full with { DataIndex = 1 }]));
        }
    }

    [Fact]
    public void PackedLevelAndFlagsMustFitTheSameReportWithoutReadingAnotherOne()
    {
        var packed = Battery with { Bits = 7 };
        var charging = new BinaryCaps { Page = 0x85, First = 0x44, Report = Battery.Report,
            Collection = Battery.Collection, Absolute = 1, Flags = 2, DataIndex = 1 };
        var caps = Caps with { FeatureButtons = 1, FeatureIndices = 2 };
        var feature = FindBattery(caps, [packed], [charging]);
        Assert.Equal(BatterySignals.Charging, feature!.ButtonSignals);
        Assert.Equal(2, feature.MinimumBytes);
        Assert.Null(FindBattery(caps, [Battery], [charging]));
        var three = charging with { IsRange = 1, Last = 0x46, LastDataIndex = 3 };
        var bigger = caps with { FeatureIndices = 4 };
        Assert.Null(FindBattery(bigger, [packed], [three]));
        Assert.Equal(2, FindBattery(bigger, [packed with { Bits = 5, Maximum = 31 }], [three])!.MinimumBytes);
        var other = three with { Report = 6 };
        Assert.Equal(BatterySignals.None, FindBattery(bigger, [Battery], [other])!.Signals);
        Assert.Null(FindBattery(bigger, [Battery], [other with { Collection = 6 }]));
        Assert.Null(FindBattery(bigger, [Battery], [other with { First = 0x43, Last = 0x45 }]));
        Assert.Null(FindBattery(bigger, [Battery], [other with { Report = 0 }]));
        var scalar = Battery with { Page = 0x85, Usage = 0x44, Maximum = 1, HasNull = 0, DataIndex = 1 };
        var pair = Caps with { Feature = 3, FeatureIndices = 2, FeatureValues = 2 };
        Assert.Null(FindBattery(pair, [packed, scalar with { UnitsExponent = 2 }]));
        Assert.Null(FindBattery(pair, [packed, scalar with { Units = 2 }]));
        Assert.Equal(BatterySignals.Charging, FindBattery(pair, [packed, scalar])!.Signals);
    }

    [Fact]
    public void StatusOnlySameReportAndCollectionSupportsBinaryRangesAndByteFields()
    {
        var range = new BinaryCaps { Page = 0x85, First = 0x44, Last = 0x46, IsRange = 1, Report = Battery.Report,
            Collection = Battery.Collection, Flags = 2, Absolute = 1, DataIndex = 1, LastDataIndex = 3 };
        var caps = Caps with { Feature = 3, FeatureButtons = 1, FeatureIndices = 4 };
        var feature = FindBattery(caps, [Battery], [range]);
        Assert.Equal(BatterySignals.Charging | BatterySignals.Discharging | BatterySignals.Full, feature!.ButtonSignals);
        Assert.Equal(3, feature.MinimumBytes);
        Assert.NotNull(FindBattery(caps, [Battery with { Report = 0 }], [range with { Report = 0 }]));
        var normal = Battery with { Page = 0x85, Usage = 0x44, Maximum = 1, HasNull = 0, DataIndex = 1 };
        var mixed = caps with { Feature = 4, FeatureValues = 2 };
        var combined = FindBattery(mixed, [Battery, normal], [range with { First = 0x45, DataIndex = 2 }]);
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
            range with { Flags = 0 }, range with { Flags = 6 }, range with { Flags = 0x42 }, range with { Report = 0 },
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

    private static ValueCaps Controls => new()
    {
        Report = 8, Page = 0xff03, Usage = 1, LastUsage = 3, Flags = 2, Absolute = 1, Bits = 8,
        Count = 3, IsRange = 1, DataIndex = 1, LastDataIndex = 3
    };

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(0x0c)]
    [InlineData(0xff03)]
    public void ASeparateNumberedControlRangeNeverJoinsTheBatteryRead(ushort page)
    {
        var caps = Caps with { Feature = 4, FeatureValues = 2, FeatureIndices = 4 };
        var controls = Controls with { Page = page };
        var expected = FindBattery(Caps, [Battery]);
        Assert.NotNull(expected);
        Assert.Equal(expected, FindBattery(caps, [Battery, controls]));
        Assert.Equal(expected, FindBattery(caps, [controls, Battery]));
        Assert.Null(FindBattery(caps with { Feature = 3 }, [controls, Battery]));
        Assert.Null(FindBattery(caps with { FeatureIndices = 5 }, [controls, Battery]));
        Assert.Null(FindBattery(caps with { FeatureIndices = 3 }, [controls, Battery]));
        Assert.Null(FindBattery(caps, [Battery with { Report = 0 }, controls]));
    }

    [Fact]
    public void RangesNeverSupplyTheGaugeOrOverrideItsIdentity()
    {
        var caps = Caps with { Feature = 5, FeatureValues = 2, FeatureIndices = 4 };
        foreach (var bad in new[]
        {
            Controls with { Report = 0 }, Controls with { Report = Battery.Report },
            Controls with { DataIndex = 0, LastDataIndex = 2 }, Controls with { LastDataIndex = 2 },
            Controls with { DataIndex = 2, LastDataIndex = 4 }, Controls with { Usage = 0, LastUsage = 2 },
            Controls with { LastUsage = 1 }, Controls with { Page = 7 }, Controls with { Page = 6 },
            Controls with { Page = 0x85 }, Controls with { Count = 2 }, Controls with { Bits = 0 },
            Controls with { Bits = 65535 }, Controls with { IsAlias = 1 }, Controls with { Absolute = 0 },
            Controls with { IsRange = 2 }, Controls with { Flags = 3 }, Controls with { Flags = 6 }
        }) Assert.Null(FindBattery(caps, [Battery, bad]));
    }

    [Fact]
    public void ControlRangesAndStatusFlagsMustOwnDisjointIndicesAndFitPerReport()
    {
        var caps = Caps with { Feature = 4, FeatureValues = 2, FeatureIndices = 6, FeatureButtons = 1 };
        var power = new BinaryCaps { Page = 0x85, Report = Battery.Report, Collection = Battery.Collection,
            First = 0x44, Last = 0x45, IsRange = 1, Flags = 2, Absolute = 1, DataIndex = 4, LastDataIndex = 5 };
        var field = FindBattery(caps, [Battery, Controls], [power]);
        Assert.Equal(BatterySignals.Charging | BatterySignals.Discharging, field!.ButtonSignals);
        Assert.Null(FindBattery(caps, [Battery, Controls], [power with { DataIndex = 3, LastDataIndex = 4 }]));
        Assert.Null(FindBattery(caps, [Battery, Controls], [power with { LastDataIndex = 4 }]));
        var extra = power with { Report = Controls.Report, Page = 8, First = 1, Last = 2 };
        Assert.Null(FindBattery(caps, [Battery, Controls], [extra]));
        Assert.NotNull(FindBattery(caps with { Feature = 5 }, [Battery, Controls], [extra]));
    }

    [Theory]
    [InlineData(0, 1, 2, true)]
    [InlineData(2, 0, 1, true)]
    [InlineData(1, 2, 0, false)]
    [InlineData(1, 0, 1, false)]
    [InlineData(0, 1, 1, false)]
    [InlineData(0, 1, 3, false)]
    [InlineData(3, 1, 2, false)]
    public void BinaryStateRangesCannotOverlapTheGauge(ushort valueIndex, ushort start, ushort end, bool valid)
    {
        var caps = Caps with { Feature = 3, FeatureIndices = 3, FeatureButtons = 1 };
        var flags = new BinaryCaps { Page = 0x85, First = 0x44, Last = 0x45, IsRange = 1, Report = Battery.Report,
            Collection = Battery.Collection, Flags = 2, Absolute = 1, DataIndex = start, LastDataIndex = end };
        var field = Battery with { DataIndex = valueIndex };
        Assert.Equal(valid, FindBattery(caps, [field], [flags]) != null);
        Assert.Equal(valid, FindBattery(caps, [field], [flags with { Report = 7, Page = 8 }]) != null);
    }

    [Fact]
    public void ScalarAndButtonControlsShareOneIndexSpaceAcrossAllFeatureReports()
    {
        Assert.Null(FindBattery(Caps, [Battery with { DataIndex = 1 }]));
        var caps = Caps with { Feature = 3, FeatureIndices = 2, FeatureValues = 2 };
        var extra = Battery with { Page = 0xff11, Report = 13, Usage = 1 };
        Assert.Null(FindBattery(caps, [Battery, extra]));
        Assert.Null(FindBattery(caps, [extra with { DataIndex = 2 }, Battery]));
        Assert.NotNull(FindBattery(caps, [extra with { DataIndex = 1 }, Battery]));
        var status = new BinaryCaps { Page = 0x85, First = 0x44, Report = Battery.Report,
            Collection = Battery.Collection, Flags = 2, Absolute = 1 };
        var mixed = caps with { FeatureButtons = 1, FeatureValues = 1 };
        Assert.Null(FindBattery(mixed, [Battery], [status]));
        Assert.NotNull(FindBattery(mixed, [Battery], [status with { DataIndex = 1 }]));
    }

    [Fact]
    public void IndependentControlsMustFitTogetherWithinEachNumberedReport()
    {
        var binary = new BinaryCaps { Page = 0xff60, First = 1, Last = 8, Report = 6, IsRange = 1,
            Flags = 2, Absolute = 1, DataIndex = 1, LastDataIndex = 8 };
        var more = binary with { First = 9, Last = 17, DataIndex = 9, LastDataIndex = 17 };
        var caps = Caps with { Feature = 3, FeatureButtons = 2, FeatureIndices = 18 };
        Assert.Null(FindBattery(caps, [Battery], [binary, more]));
        Assert.NotNull(FindBattery(caps, [Battery], [binary, more with { Report = 7 }]));
        var scalar = Battery with { Page = 0xff60, Usage = 4, Report = 6, DataIndex = 9 };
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
            Collection = Battery.Collection, Flags = 2, Absolute = 1, DataIndex = 13 };
        var controls = charging with { Page = 0xff60, Report = 6, Collection = 7, IsRange = 1,
            First = 1, Last = 12, DataIndex = 1, LastDataIndex = 12 };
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
        Assert.NotNull(FindBattery(largest, [Battery], [controls with { Last = 64, LastDataIndex = 64 }]));
        Assert.Null(FindBattery(largest with { Feature = 10, FeatureIndices = 66 }, [Battery], [controls with { Last = 65, LastDataIndex = 65 }]));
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
