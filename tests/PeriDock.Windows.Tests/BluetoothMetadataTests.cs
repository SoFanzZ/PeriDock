using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class BluetoothMetadataTests
{
    [Theory]
    [InlineData(0x03C1, DeviceKind.Keyboard)]
    [InlineData(0x03C2, DeviceKind.Mouse)]
    [InlineData(0x03C3, DeviceKind.Other)]
    [InlineData(0x03C4, DeviceKind.Gamepad)]
    [InlineData(0x03C7, DeviceKind.Other)]
    [InlineData(0x0941, DeviceKind.Headset)]
    [InlineData(0x0943, DeviceKind.Headset)]
    [InlineData(0x094F, DeviceKind.Other)]
    [InlineData(0xFFFF, DeviceKind.Other)]
    public void AModelNumberDoesNotNeedAnEnglishProductType(int appearance, DeviceKind expected)
    {
        Assert.Equal(expected, DeviceNames.BluetoothKind("Model 1234", true, (ushort)appearance, 4, 1));
    }

    [Theory]
    [InlineData(4, 1, DeviceKind.Headset)]
    [InlineData(4, 6, DeviceKind.Headset)]
    [InlineData(4, 5, DeviceKind.Other)]
    [InlineData(4, 16, DeviceKind.Other)]
    [InlineData(5, 2, DeviceKind.Gamepad)]
    [InlineData(5, 16, DeviceKind.Keyboard)]
    [InlineData(5, 32, DeviceKind.Mouse)]
    [InlineData(5, 48, DeviceKind.Other)]
    [InlineData(1, 2, DeviceKind.Other)]
    public void AClassicMinorCodeIsScopedToItsMajorClass(int major, int minor, DeviceKind expected)
    {
        Assert.Equal(expected, DeviceNames.BluetoothKind("Model 1234", false, 0x03C1, (ushort)major, (ushort)minor));
    }

    [Fact]
    public void SpecificAppearanceWinsAndNamesRemainAFallback()
    {
        Assert.Equal(DeviceKind.Keyboard, DeviceNames.BluetoothKind("Mouse", true, 0x03C1, null, null));
        Assert.Equal(DeviceKind.Keyboard, DeviceNames.BluetoothKind("Node 75 LP-1", true, null, null, null));
        Assert.Equal(DeviceKind.Headset, DeviceNames.BluetoothKind("FreeClip 2", false, null, null, null));
        Assert.Equal(DeviceKind.Other, DeviceNames.Kind("AURA LED Controller"));
        Assert.Equal(DeviceKind.Gamepad, DeviceNames.Kind("Xbox Wireless Controller"));
        Assert.Equal(DeviceKind.Receiver, DeviceNames.Kind("Gamepad Dongle"));
    }

    [Fact]
    public void DirectEndpointLevelWorksWithoutPnPButDoesNotHideConflictingLevels()
    {
        const string address = "1234567890AB";
        LevelSnapshot empty = new([], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(0, Failure.None), BluetoothInventory.MatchLevel(null, null, empty, 0));
        Assert.Equal(new BluetoothInventory.BatteryMatch(100, Failure.None), BluetoothInventory.MatchLevel(null, null, empty with { Error = Failure.Timeout }, 100));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.None), BluetoothInventory.MatchLevel(null, null, empty, 255));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.Timeout), BluetoothInventory.MatchLevel(null, null, empty with { Error = Failure.Timeout }, 222));
        LevelSnapshot matched = new([new(address, null, 45)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(45, Failure.None), BluetoothInventory.MatchLevel(address, null, matched, 45));
        Assert.Equal(new BluetoothInventory.BatteryMatch(45, Failure.None), BluetoothInventory.MatchLevel(address, null, matched, 255));
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(address, null, matched, 40));
        LevelSnapshot ambiguous = new([new(address, null, 45), new(address, null, 60)], Failure.None);
        Assert.Equal(new BluetoothInventory.BatteryMatch(null, Failure.InvalidReport), BluetoothInventory.MatchLevel(address, null, ambiguous, 45));
    }
}
