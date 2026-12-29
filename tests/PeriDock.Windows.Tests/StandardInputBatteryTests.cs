using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Tests;

// Synthetic hidpi descriptors and in-memory streams. No device is opened.
public sealed class StandardInputBatteryTests
{
    private static HidCaps Caps => new() { Page = 6, Usage = 1, Input = 2, InputValues = 1, InputIndices = 1 };
    private static ValueCaps Gauge => new()
    {
        Page = 6, Usage = 0x20, Absolute = 1, Flags = 2, Bits = 8,
        Minimum = 0, Maximum = 100, Count = 1, Report = 12, Collection = 1
    };

    [Theory]
    [InlineData(6, 1, 8, 0, BatteryField.Strength)]
    [InlineData(12, 1, 16, 12, BatteryField.RelativeStateOfCharge)]
    [InlineData(6, 1, 32, 2, BatteryField.RelativeStateOfCharge)]
    public void DedicatedScalarCanBeDiscoveredWithoutActivatingTheInput(ushort page, ushort usage, ushort bits,
        byte id, BatteryField kind)
    {
        var caps = Caps with { Page = page, Usage = usage, Input = (ushort)(1 + bits / 8) };
        var field = Gauge with { Report = id, Bits = bits };
        if (kind == BatteryField.RelativeStateOfCharge) field = field with { Page = 0x85, Usage = 0x64 };
        var gauge = FindBatteryInput(caps, field);
        Assert.True(gauge is { IsValid: true, InputOnly: true });
        Assert.Equal(kind, gauge.Field);
        Assert.Equal(id, gauge.ReportId);
        var power = new HidInventory.Collection(new string('A', 32), "USB Controls", "unused",
            new("power", 0x1234, 0x9876, 1, 1, page, usage, caps.Input, 0, 0) { BatteryFeature = gauge },
            new string('B', 32), null, null);
        var device = HidInventory.Assemble([power]);
        Assert.True(device.AutoReadCandidate && device.StandardBatteryPreview);
        Assert.Equal(BatteryMethod.PassiveReport, device.Method);
        Assert.Equal("power", StandardBatteryAdapter.Select(device)?.HandleKey);
        var property = HidInventory.Assemble([power with { BatteryPercent = 43 }]);
        Assert.Equal(43, property.SystemPercent);
        Assert.False(property.PreviewProtocol);
        Assert.Null(StandardBatteryAdapter.Select(property));
        var keyboard = power with { Product = "Generic Keyboard",
            Info = new("typing", 0x1234, 0x9876, 1, 0, 1, 6, 9, 1, 0) };
        var composite = HidInventory.Assemble([keyboard, power]);
        Assert.Equal(DeviceKind.Keyboard, composite.Kind);
        Assert.Equal("power", StandardBatteryAdapter.Select(composite)?.HandleKey);
        Assert.False(HidInventory.Assemble([keyboard, power, keyboard with
            { Info = keyboard.Info with { HandleKey = "other" } }]).StandardBatteryPreview);
        Assert.False(HidInventory.Assemble([power with { Product = "USB Receiver" }]).StandardBatteryPreview);
        foreach (var name in new[] { "Second Keyboard", "Another Mouse" })
        {
            var conflict = HidInventory.Assemble([keyboard, power with { Product = name }]);
            Assert.False(conflict.StandardBatteryPreview);
            Assert.Null(StandardBatteryAdapter.Select(conflict));
        }
    }

    [Fact]
    public void NoSharedInputButtonsVendorFieldsPaddingOrOtherReportTypes()
    {
        foreach (var caps in new[]
        {
            Caps with { Page = 1, Usage = 2 }, Caps with { Page = 1, Usage = 6 }, Caps with { Page = 7 },
            Caps with { Page = 1, Usage = 5 }, Caps with { Page = 0xff00 }, Caps with { Usage = 2 },
            Caps with { InputButtons = 1 }, Caps with { InputValues = 2 }, Caps with { InputIndices = 2 },
            Caps with { Input = 3 }, Caps with { Output = 1 }, Caps with { OutputButtons = 1 },
            Caps with { OutputValues = 1 }, Caps with { Feature = 1 }, Caps with { FeatureValues = 1 },
            Caps with { FeatureButtons = 1 }, Caps with { FeatureIndices = 1 }, Caps with { OutputIndices = 1 }
        }) Assert.Null(FindBatteryInput(caps, Gauge));
        foreach (var bad in new[]
        {
            Gauge with { Page = 1, Usage = 0x30 }, Gauge with { Page = 7 }, Gauge with { Page = 0xff00 },
            Gauge with { IsAlias = 1 }, Gauge with { IsRange = 1 }, Gauge with { Absolute = 0 },
            Gauge with { Flags = 0 }, Gauge with { Flags = 6 }, Gauge with { DataIndex = 1 },
            Gauge with { Bits = 7 }, Gauge with { Count = 2 }, Gauge with { Maximum = 256 },
            Gauge with { Units = 2 }, Gauge with { UnitsExponent = 1 }, Gauge with { HasNull = 2 },
            Gauge with { Page = 0x85, Usage = 0x64, Maximum = 255 }
        }) Assert.Null(FindBatteryInput(Caps, bad));
    }

    private sealed class QuietInput : MemoryStream
    {
        public int Reads;
        public int Active;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            Active++;
            try { await Task.Delay(Timeout.Infinite, cancellationToken); return 0; }
            finally { Active--; }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationOrSilenceEndsTheOnlyRead(bool cancel)
    {
        var time = new FakeTimeProvider();
        using var input = new QuietInput();
        using var stop = new CancellationTokenSource();
        var pending = WindowsHid.SingleBatteryInputAsync(input, FindBatteryInput(Caps, Gauge)!, time, stop.Token);
        time.Advance(TimeSpan.FromMilliseconds(799));
        Assert.False(pending.IsCompleted);
        if (cancel)
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }
        else
        {
            time.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(Failure.Unavailable, (await Assert.ThrowsAsync<DeviceException>(() => pending)).Reason);
        }
        Assert.Equal(1, input.Reads);
        Assert.Equal(0, input.Active);
    }

    [Fact]
    public async Task ReadsOneCompleteReportAndNeverSearchesAnUnexpectedStream()
    {
        var feature = FindBatteryInput(Caps, Gauge)!;
        using var input = new MemoryStream([12, 68, 12, 69], writable: false);
        var report = await WindowsHid.SingleBatteryInputAsync(input, feature, TimeProvider.System, default);
        Assert.Equal(new byte[] { 12, 68 }, report);
        Assert.Equal(2, input.Position);
        foreach (var bytes in new byte[][] { [], [12], [11, 55, 12, 63] })
        {
            using var bad = new MemoryStream(bytes, writable: false);
            var error = await Assert.ThrowsAsync<DeviceException>(() =>
                WindowsHid.SingleBatteryInputAsync(bad, feature, TimeProvider.System, default));
            Assert.Equal(bytes.Length == 0 ? Failure.Disconnected : Failure.InvalidReport, error.Reason);
            Assert.True(bad.Position <= 2);
        }
    }
}
