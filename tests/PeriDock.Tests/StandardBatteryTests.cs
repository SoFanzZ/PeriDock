using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic descriptors only. This reader cannot access Windows, input streams or real hardware.
public sealed class StandardBatteryTests
{
    private sealed class Reader(uint raw, BatterySignals state = BatterySignals.None) : IStandardBatteryReader
    {
        public int Calls { get; private set; }
        public BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls++;
            return new(raw, state);
        }
    }
    private static readonly HidInterface Power = new("handle", 1, 2, 3, 0, 1, 6, 9, 2, 2)
    {
        BatteryFeature = new(4, 0, 8, 0, 100, true)
    };
    private static readonly Endpoint Usb = new(new("device", LinkKind.Usb), "keyboard", DeviceKind.Keyboard,
        LinkState.Unknown, Interfaces: [Power]);

    [Theory]
    [InlineData(0, 100, 0, 0)]
    [InlineData(0, 100, 55, 55)]
    [InlineData(0, 100, 100, 100)]
    [InlineData(1, 255, 128, 50)]
    [InlineData(0, 255, 255, 100)]
    [InlineData(20, 220, 70, 25)]
    [InlineData(0, 65535, 65534, 99)]
    public async Task DeclaredLimitsDefineTheScaleWithNoInventedCharge(int min, int max, int raw, int percent)
    {
        var input = Power with { FeatureLength = 3, BatteryFeature = new(1, 0, 16, min, max, true) };
        var device = StandardBatteryAdapter.Identify(Usb with { Interfaces = [input] });
        var clock = new Clock();
        var reader = new Reader((uint)raw);
        await using var adapter = new StandardBatteryAdapter(reader, clock);
        Assert.True(adapter.Matches(device));
        Assert.Equal(Capability.Percent | Capability.Tier, adapter.Capabilities(device));
        var cell = Assert.Single((await adapter.ReadAsync(device, default)).Cells);
        Assert.Equal(percent, cell.Percent);
        Assert.Equal(Origin.StandardHid, cell.Source);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        Assert.Equal(PowerSource.Unknown, cell.Power);
        Assert.Equal(clock.GetUtcNow(), cell.SampledAt);
        Assert.Equal(1, reader.Calls);
    }

    [Theory]
    [InlineData(2, 0, 3, 0, BatteryTier.Empty)]
    [InlineData(3, 0, 5, 1, BatteryTier.Low)]
    [InlineData(3, 0, 5, 3, BatteryTier.Medium)]
    [InlineData(4, 0, 10, 8, BatteryTier.High)]
    [InlineData(7, 1, 100, 100, BatteryTier.High)]
    [InlineData(8, 1, 6, 3, BatteryTier.Medium)]
    public async Task LowResolutionBatteryStrengthKeepsItsSteps(ushort bits, int minimum, int maximum, int raw, BatteryTier tier)
    {
        var gauge = Power with { BatteryFeature = new(2, 0, bits, minimum, maximum, false) };
        var device = StandardBatteryAdapter.Identify(Usb with { Interfaces = [gauge] });
        var reader = new Reader((uint)raw);
        await using var adapter = new StandardBatteryAdapter(reader, new Clock());
        Assert.Equal(Capability.Tier, adapter.Capabilities(device));
        var cell = Assert.Single((await adapter.ReadAsync(device, default)).Cells);
        Assert.Null(cell.Percent);
        Assert.Equal(tier, cell.Tier);
        Assert.Equal(new RawGauge(GaugeKind.HidStrength, raw, minimum, maximum), cell.Gauge);
        Assert.Equal(new BatterySteps(raw - minimum, maximum - minimum), cell.Steps);
        Assert.True(cell.IsValid);
        Assert.Equal(1, reader.Calls);
    }

    [Theory]
    [InlineData(1, 7, DeviceKind.Keyboard)]
    [InlineData(0x0c, 5, DeviceKind.Headset)]
    public async Task UnlistedStatusOnlyDevicesPreservePackedPercentageAndChargingOnOneRead(ushort page, ushort usage,
        DeviceKind kind)
    {
        var gauge = Power with { Page = page, Usage = usage, InputLength = 0, OutputLength = 0,
            BatteryFeature = new(1, 0, 7, 0, 100, true)
                { ButtonSignals = BatterySignals.Charging, Field = BatteryField.RelativeStateOfCharge } };
        var device = StandardBatteryAdapter.Identify(HidCatalog.Classify(Usb with
            { Kind = DeviceKind.Other, Name = "USB Power", Interfaces = [gauge] }));
        Assert.Equal(kind, device.Kind);
        Assert.True(device.AutoReadCandidate);
        var reader = new Reader(61, BatterySignals.Charging);
        await using var adapter = new StandardBatteryAdapter(reader, new Clock());
        var cell = Assert.Single((await adapter.ReadAsync(device, default)).Cells);
        Assert.Equal(61, cell.Percent);
        Assert.Equal(new RawGauge(GaugeKind.RelativePercent, 61, 0, 100), cell.Gauge);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal(1, reader.Calls);
        await using var invalid = new StandardBatteryAdapter(new Reader(127), new Clock());
        Assert.Equal(Failure.Unavailable, (await invalid.ReadAsync(device, default)).Error);
        Assert.Null(StandardBatteryAdapter.Select(device with
            { Interfaces = [gauge with { BatteryFeature = gauge.BatteryFeature! with { Bits = 6 } }] }));
    }

    [Theory]
    [InlineData(true, Failure.Unavailable)]
    [InlineData(false, Failure.InvalidReport)]
    public async Task OutOfRangeNullCodesAreNeverAnEmptyOrFullBattery(bool hasNull, Failure expected)
    {
        var device = StandardBatteryAdapter.Identify(Usb with
        {
            Interfaces = [Power with { BatteryFeature = Power.BatteryFeature! with { HasNull = hasNull } }]
        });
        await using var adapter = new StandardBatteryAdapter(new Reader(255), new Clock());
        var observation = await adapter.ReadAsync(device, default);
        Assert.Equal(expected, observation.Error);
        Assert.Empty(observation.Cells);
    }

    [Fact]
    public void LegacyFlagsKeepTheirSerializedIdentityAndMixedWidthsCannotChangeItSilently()
    {
        var legacy = new BatteryFeature(12, 5, 8, 0, 100, true) { ValueSignals = BatterySignals.Charging };
        const string expected = """{"ReportId":12,"Collection":5,"Bits":8,"Minimum":0,"Maximum":100,"HasNull":true,"Field":0,"ValueSignals":1,"ButtonSignals":0,"Signals":1,"MinimumBytes":3,"IsValid":true}""";
        Assert.Equal(expected, System.Text.Json.JsonSerializer.Serialize(legacy));
        var compact = legacy with { SignalWidths = new(Charging: 3) };
        Assert.True(compact.IsValid);
        Assert.Equal(legacy.MinimumBytes, compact.MinimumBytes);
        Assert.NotEqual(expected, System.Text.Json.JsonSerializer.Serialize(compact));
        Assert.NotEqual(compact, legacy);
        Assert.Equal(compact, System.Text.Json.JsonSerializer.Deserialize<BatteryFeature>(
            System.Text.Json.JsonSerializer.Serialize(compact)));
        foreach (var invalid in new BatterySignalWidths[] { new(1), new(8), new(33), new(0, 2), new(0, 0, 31) })
            Assert.False((legacy with { SignalWidths = invalid }).IsValid);
    }

    [Fact]
    public async Task MixedWidthStatusRequiresExactlyOneGaugeRequest()
    {
        var field = Power.BatteryFeature! with { ValueSignals = BatterySignals.Charging | BatterySignals.Discharging,
            SignalWidths = new(Charging: 4, Discharging: 16), ButtonSignals = BatterySignals.Full };
        Assert.Equal(5, field.MinimumBytes);
        var port = Power with { FeatureLength = 5, BatteryFeature = field };
        var device = StandardBatteryAdapter.Identify(Usb with { Interfaces = [port] });
        var reader = new Reader(38, BatterySignals.Charging);
        await using var adapter = new StandardBatteryAdapter(reader, new Clock());
        var sample = Assert.Single((await adapter.ReadAsync(device, default)).Cells);
        Assert.Equal(38, sample.Percent);
        Assert.Equal(ChargeState.Charging, sample.Charge);
        Assert.Equal(1, reader.Calls);
        var shortPort = port with { FeatureLength = 4 };
        Assert.False(StandardBatteryAdapter.Identify(Usb with { Interfaces = [shortPort] }).AutoReadCandidate);
        Assert.Null(StandardBatteryAdapter.Select(device with { Interfaces = [shortPort] }));
    }

    [Fact]
    public async Task DeclaredBatteryStatusAndLevelShareOneReadWithoutAssumingChargingOrFull()
    {
        var feature = Power.BatteryFeature! with { ValueSignals = BatterySignals.Charging,
            ButtonSignals = BatterySignals.Full | BatterySignals.Discharging };
        var device = StandardBatteryAdapter.Identify(Usb with
            { Interfaces = [Power with { FeatureLength = 4, BatteryFeature = feature }] });
        foreach (var (raw, on, expected) in new[]
        {
            (100u, BatterySignals.None, ChargeState.NotCharging),
            (100u, BatterySignals.Charging, ChargeState.Charging),
            (100u, BatterySignals.Full, ChargeState.Full),
            (37u, BatterySignals.Discharging, ChargeState.Discharging),
            (0u, BatterySignals.Charging, ChargeState.Charging)
        })
        {
            var reader = new Reader(raw, on);
            await using var adapter = new StandardBatteryAdapter(reader, new Clock());
            Assert.True(adapter.Capabilities(device).HasFlag(Capability.Charging));
            var result = Assert.Single((await adapter.ReadAsync(device, default)).Cells);
            Assert.Equal((int)raw, result.Percent);
            Assert.Equal(expected, result.Charge);
            Assert.Equal(1, reader.Calls);
        }
    }

    [Theory]
    [InlineData(BatterySignals.Full, 43)]
    [InlineData(BatterySignals.Discharging | BatterySignals.Charging, 50)]
    [InlineData(BatterySignals.Charging | BatterySignals.Full, 100)]
    [InlineData((BatterySignals)8, 50)]
    public async Task UndeclaredAndConflictingChargeStatesNeverYieldABattery(BatterySignals on, int percent)
    {
        var feature = Power.BatteryFeature! with { ButtonSignals = BatterySignals.Full | BatterySignals.Charging |
            BatterySignals.Discharging };
        var device = StandardBatteryAdapter.Identify(Usb with
            { Interfaces = [Power with { FeatureLength = 3, BatteryFeature = feature }] });
        await using var adapter = new StandardBatteryAdapter(new Reader((uint)percent, on), new Clock());
        var observation = await adapter.ReadAsync(device, default);
        Assert.Equal(Failure.InvalidReport, observation.Error);
        Assert.Empty(observation.Cells);
    }

    [Fact]
    public async Task BinaryStateMustBeDeclaredAndItsReportMustFitBeforeReading()
    {
        var on = new Reader(45, BatterySignals.Charging);
        await using var adapter = new StandardBatteryAdapter(on, new Clock());
        var feature = Power.BatteryFeature! with { ButtonSignals = BatterySignals.Charging };
        foreach (var wrong in new[] { feature, feature with { ValueSignals = BatterySignals.Charging },
            feature with { ButtonSignals = (BatterySignals)8 } })
        {
            Assert.Null(StandardBatteryAdapter.Select(Usb with { Interfaces = [Power with { BatteryFeature = wrong }] }));
        }
        var unadvertised = await adapter.ReadAsync(StandardBatteryAdapter.Identify(Usb), default);
        Assert.Equal(Failure.InvalidReport, unadvertised.Error);
        Assert.Equal(1, on.Calls);
    }

    [Fact]
    public async Task MissingAmbiguousOrAlreadySupportedInterfacesMakeZeroRequests()
    {
        var reader = new Reader(51);
        await using var adapter = new StandardBatteryAdapter(reader, new Clock());
        var other = Power with { HandleKey = "second", BatteryFeature = null };
        foreach (var device in new[]
        {
            Usb with { Name = "Keyboard receiver" }, Usb with { Name = "键盘接收器" }, Usb with { Name = "Dongle" },
            Usb with { Interfaces = [other] }, Usb with { Interfaces = [Power, Power] },
            Usb with { Interfaces = [Power, other with { Vid = 2 }] },
            Usb with { Interfaces = [Power, other with { Usage = 2 }] },
            Usb with { Interfaces = [Power with { Page = 0xff01 }] },
            Usb with { Interfaces = [Power with { FeatureLength = 1 }] },
            Usb with { Interfaces = [Power with { FeatureLength = 256 }] },
            Usb with { Interfaces = [Power with { BatteryFeature = new(1, 2, 8, 0, 256, false) }] },
            Usb with { SystemPercent = 70 }, Usb with { Connection = LinkState.Offline },
            Usb with { PreviewProtocol = true }, Usb with { Key = new("x", LinkKind.Receiver, 1) },
            Usb with { Key = new("x", LinkKind.BluetoothLE) }, Usb with { Kind = DeviceKind.Other }
        })
        {
            Assert.Same(device, StandardBatteryAdapter.Identify(device));
            Assert.False(adapter.Matches(device));
            Assert.Equal(Failure.Unsupported, (await adapter.ReadAsync(device, default)).Error);
        }
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public void StandardFeatureEligibilityExcludesCatalogConflictsAndKnownReceivers()
    {
        var normal = StandardBatteryAdapter.Identify(Usb);
        Assert.True(normal.AutoReadCandidate);
        Assert.True(normal.PreviewProtocol);
        Assert.Equal("StandardHid", normal.BatteryProtocol);
        foreach (var raw in new[]
        {
            Usb with { UsbProperty = UsbBatteryProperty.Conflicting }, Usb with { UsbProperty = UsbBatteryProperty.Invalid },
            Usb with { UsbMatch = UsbMatch.Ambiguous }, Usb with { UsbMatch = UsbMatch.LayoutMismatch },
            Usb with { PollSensitive = true }, Usb with { Interfaces = [Power with { Vid = 0x19f5, Pid = 0x2620 }] },
            Usb with { Interfaces = [Power with { Vid = 0x19f5, Pid = 0x3247 }] },
            Usb with { Interfaces = [Power with { Vid = 0x19f5, Pid = 0x1030 }] }
        })
            Assert.False(StandardBatteryAdapter.Identify(raw).AutoReadCandidate);
        Assert.Null(StandardBatteryAdapter.Identify(Usb with { SystemPercent = 0 }).BatteryProtocol);
    }

    [Fact]
    public async Task AnUnlistedHeadsetCanExposeAStandardFeatureOnConsumerControlsOnly()
    {
        var role = Power with { Page = 0x0b, Usage = 5, BatteryFeature = null };
        var power = Power with { HandleKey = "power", Page = 0x0c, Usage = 1,
            BatteryFeature = Power.BatteryFeature! with { Field = BatteryField.RelativeStateOfCharge } };
        var raw = Usb with { Name = "Generic USB", Kind = DeviceKind.Other, Interfaces = [role, power] };
        var identified = HidCatalog.Classify(raw);
        Assert.Equal(DeviceKind.Headset, identified.Kind);
        Assert.Null(HidCatalog.Match(identified));
        Assert.False(identified.PreviewProtocol);
        var endpoint = StandardBatteryAdapter.Identify(identified);
        Assert.True(endpoint.StandardBatteryPreview);
        var reader = new Reader(74);
        await using var adapter = new StandardBatteryAdapter(reader, new Clock());
        Assert.Equal(0, reader.Calls);
        Assert.Equal(Capability.Percent, adapter.Capabilities(endpoint));
        Assert.Equal(74, Assert.Single((await adapter.ReadAsync(endpoint, default)).Cells).Percent);
        Assert.Equal(1, reader.Calls);
        Assert.Equal(DeviceKind.Other, HidCatalog.Classify(raw with { Interfaces = [power] }).Kind);
        Assert.Null(StandardBatteryAdapter.Select(endpoint with { Kind = DeviceKind.Keyboard }));
        Assert.Null(StandardBatteryAdapter.Select(endpoint with { Interfaces = [role, power, Power] }));
        Assert.Null(StandardBatteryAdapter.Select(endpoint with { Name = "USB Receiver" }));
        Assert.Null(StandardBatteryAdapter.Select(endpoint with { Interfaces = [power with
            { BatteryFeature = power.BatteryFeature! with { Field = (BatteryField)99 } }] }));
    }

    private sealed class PassiveReader : IStandardBatteryInputReader
    {
        public int Inputs;
        public BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token) =>
            throw new InvalidOperationException("No feature queries");
        public Task<BatteryFeatureSample> ReadInputBatteryAsync(Endpoint endpoint, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Inputs++;
            return Task.FromResult(new BatteryFeatureSample(64));
        }
    }

    [Fact]
    public async Task IndependentBatteryInputUsesOnlyTheBoundedReaderAndNormalSchedule()
    {
        var gauge = Power with { Page = 6, Usage = 1, InputLength = 2, OutputLength = 0, FeatureLength = 0,
            BatteryFeature = Power.BatteryFeature! with { InputOnly = true } };
        var device = StandardBatteryAdapter.Identify(Usb with
        {
            Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32), Interfaces = [gauge]
        });
        Assert.True(device.AutoReadCandidate);
        var clock = new Clock();
        var feature = new Reader(30);
        await using var oldAdapter = new StandardBatteryAdapter(feature, clock);
        Assert.False(oldAdapter.Matches(device));
        Assert.Equal(Failure.Unsupported, (await oldAdapter.ReadAsync(device, default)).Error);
        Assert.Equal(0, feature.Calls);
        var reader = new PassiveReader();
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new StandardBatteryAdapter(reader, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(64, card.Percent);
        Assert.Equal(ChargeState.Unknown, card.ConfirmedBattery?.Charge);
        Assert.Equal(Origin.StandardHid, card.ConfirmedBattery?.Source);
        clock.Advance(14);
        await monitor.RefreshAsync();
        Assert.Equal(1, reader.Inputs);
        clock.Advance();
        await monitor.RefreshAsync();
        Assert.Equal(2, reader.Inputs);
        inventory.Items = [device with { Interfaces = [gauge with { InputLength = 3 }] }];
        await monitor.RefreshAsync(true);
        Assert.Equal(ReadingMode.Protected, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
        Assert.Equal(2, reader.Inputs);
    }

    [Fact]
    public async Task ReplacementBatteryCollectionCannotBorrowAnAutomaticReadingOrItsCachedLevel()
    {
        var port = Power with { BatteryProductKey = new string('C', 32) };
        var device = StandardBatteryAdapter.Identify(Usb with
        {
            Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32), Interfaces = [port]
        });
        var reader = new Reader(73);
        var inventory = new Inventory(device);
        var clock = new Clock();
        var settings = new Preferences();
        await using var monitor = new DeviceMonitor(inventory, [new StandardBatteryAdapter(reader, clock)],
            settings, clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [device with { Interfaces = [port with { BatteryProductKey = new string('D', 32) }] }];
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Null(card.Percent);
        Assert.Equal(ReadingMode.Protected, card.Active.ReadingMode);
        Assert.Equal(1, reader.Calls);
        Assert.DoesNotContain(port.BatteryProductKey!, System.Text.Json.JsonSerializer.Serialize(settings));
    }

    [Fact]
    public async Task DesktopReadsUnambiguousFieldAndStopsWhenDescriptorChanges()
    {
        var device = StandardBatteryAdapter.Identify(Usb with
        {
            Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32)
        });
        var reader = new Reader(73);
        var inventory = new Inventory(device);
        var clock = new Clock();
        await using var monitor = new DeviceMonitor(inventory, [new StandardBatteryAdapter(reader, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [device with { Interfaces = [Power with { BatteryFeature = new(7, 0, 8, 0, 100, true) }] }];
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reader.Calls);
        Assert.Equal(ReadingMode.Protected, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
    }

    [Fact]
    public async Task DiscoveryRefreshAndHotPlugInToolsAreNotConsentToRead()
    {
        var device = StandardBatteryAdapter.Identify(Usb);
        var reader = new Reader(73);
        var inventory = new Inventory(device);
        var clock = new Clock();
        await using var monitor = new DeviceMonitor(inventory, [new StandardBatteryAdapter(reader, clock)], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.Equal(Failure.PreviewDisabled, Assert.Single(monitor.Snapshot()).Active.Error);
        Assert.Equal(0, reader.Calls);
        monitor.SetPreview(device.Id, true);
        await monitor.RefreshAsync(true);
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, reader.Calls);
        inventory.Items = [device with { Interfaces = [Power with { BatteryFeature = new(7, 0, 8, 0, 100, true) }] }];
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, reader.Calls);
        monitor.SetPreview(device.Id, true);
        inventory.Remove(new("handle", true));
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reader.Calls);
        Assert.Equal(Failure.PreviewDisabled, Assert.Single(monitor.Snapshot()).Active.Error);
    }
}
