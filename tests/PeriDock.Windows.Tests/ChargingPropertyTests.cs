using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class ChargingPropertyTests
{
    private const string Address = "0123456789AB";
    private static readonly Endpoint Usb = new(new("wired", LinkKind.Usb), "USB Keyboard", DeviceKind.Keyboard, LinkState.Unknown);

    [Fact]
    public void ChargingUsesTheSeparateBytePropertyFromTheWindowsDeviceCategory()
    {
        Assert.Equal(new Guid("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), NativeDevices.ChargingState.Type);
        Assert.Equal(11u, NativeDevices.ChargingState.Id);
        Assert.Contains("System.Devices.ChargingState", BluetoothInventory.Properties);
    }

    [Theory]
    [InlineData(0, ChargeState.NotCharging)]
    [InlineData(1, ChargeState.Charging)]
    [InlineData(2, ChargeState.Unknown)]
    [InlineData(255, ChargeState.Unknown)]
    [InlineData(null, ChargeState.Unknown)]
    public void UsbStateRequiresAValidPercentageOnTheSameCollection(int? raw, ChargeState expected)
    {
        var info = new BatteryProperties();
        info.Add(null, 1);
        info.Add(100, raw);
        var result = HidInventory.WithBatteryProperty(Usb, info);
        Assert.Equal(100, result.SystemPercent);
        Assert.Equal(expected, result.SystemCharge);
        info.Add(42, 1);
        result = HidInventory.WithBatteryProperty(result, info);
        Assert.Null(result.SystemPercent);
        Assert.Null(result.SystemCharging);
        Assert.Equal(UsbBatteryProperty.Conflicting, result.UsbProperty);
    }

    [Fact]
    public void ConsistentLevelsAndDisagreeingChargingBitsKeepOnlyThePercentage()
    {
        var info = new BatteryProperties();
        info.Add(41, 1);
        info.Add(41, 0);
        info.Add(41, 1);
        var usb = HidInventory.WithBatteryProperty(Usb, info);
        Assert.Equal(41, usb.SystemPercent);
        Assert.Null(usb.SystemCharging);
        var snapshot = new LevelSnapshot([new(Address, null, 41, 1)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(41, Failure.None),
            BluetoothInventory.MatchLevel(Address, null, snapshot, 41, 0));
    }

    [Fact]
    public void BluetoothNeverBorrowsChargeFromAnUnrelatedNodeOrAnEndpointWithoutBatteryLife()
    {
        var snapshot = new LevelSnapshot([new(Address, null, 32), new("000011112222", null, 32, 1)], Failure.None);
        Assert.Null(BluetoothInventory.MatchLevel(Address, null, snapshot, null, 1).Charging);
        Assert.True(BluetoothInventory.MatchLevel(Address, null, snapshot, 32, 1).Charging);
        Assert.False(BluetoothInventory.MatchLevel(Address, null, snapshot, 32, 0).Charging);
        Assert.Null(BluetoothInventory.MatchLevel(Address, null, snapshot, 32, 2).Charging);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport),
            BluetoothInventory.MatchLevel(Address, null, snapshot, 29, 1));
        Assert.True(BluetoothInventory.MatchLevel(Address, null, new([], Failure.Timeout), 0, 1).Charging);
    }

    [Theory]
    [InlineData(33, 33, 33, Failure.None)]
    [InlineData(33, 255, 33, Failure.None)]
    [InlineData(null, 78, 78, Failure.None)]
    [InlineData(33, 34, null, Failure.InvalidReport)]
    [InlineData(null, 255, null, Failure.None)]
    public void BothPropertiesOfTheSameBluetoothNodeParticipateInMatching(int? bluetooth, int? batteryLife,
        int? expected, Failure error)
    {
        var nodes = new List<BluetoothInventory.Node>();
        BluetoothInventory.AddNode(nodes, Address, null, bluetooth, batteryLife, 1);
        var reading = BluetoothInventory.MatchLevel(Address, null, new(nodes, Failure.None));
        Assert.Equal(expected, reading.Percent);
        Assert.Equal(error, reading.Error);
        Assert.Equal(expected.HasValue ? true : (bool?)null, reading.Charging);
    }
}
