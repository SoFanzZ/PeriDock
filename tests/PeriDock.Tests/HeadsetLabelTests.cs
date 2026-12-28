using PeriDock.Adapters;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HeadsetLabelTests
{
    [Theory]
    [InlineData(" Left_Earbud-Battery Level ", "right  battery level", "Charging Case Battery Level")]
    [InlineData("Battery Level - Left", "BATTERY_RIGHT", "case battery level")]
    [InlineData("Left earphone battery level", "Right earphone battery level", "Battery Level (Charging Case)")]
    [InlineData("Battery (Left)", "Battery (Right)", "Battery (Case)")]
    [InlineData("Battery level (left earbud)", "Battery level (right earbud)", "Battery Level (Case)")]
    [InlineData("左耳机电量", "右耳机电量", "充电仓电量")]
    [InlineData("左耳機電量", "右耳機電量", "充電艙電量")]
    [InlineData("左耳電量", "右耳機", "充電盒")]
    [InlineData("左イヤホン", "右イヤホン", "充電ケース")]
    [InlineData("왼쪽 이어버드", "오른쪽 이어버드", "충전 케이스")]
    public void WholeLabelsMustAgreeWithEveryAssignedRole(string left, string right, string box)
    {
        var positions = BatteryServiceCodec.HeadsetPositions([("3", null, box), ("2", 0x010e, right), ("1", null, left)]);
        Assert.Equal(BatteryPosition.Left, positions["1"]);
        Assert.Equal(BatteryPosition.Right, positions["2"]);
        Assert.Equal(BatteryPosition.Case, positions["3"]);
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("wrong", 0x010e, left)]));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("first", null, box), ("second", null, "Case")]));
    }

    [Fact]
    public void ARemainingBatteryCaptionNeitherAssignsNorContradictsASide()
    {
        var roles = BatteryServiceCodec.HeadsetRoles([
            ("a", 0x010e, "Battery left", null), ("b", null, "Battery left", "left earbud"),
            ("c", null, null, "Battery left")]);
        Assert.Equal(BatteryPosition.Right, roles["a"]);
        Assert.Equal(BatteryPosition.Left, roles["b"]);
        Assert.Equal(BatteryPosition.Unspecified, roles["c"]);
        Assert.Equal(BatteryPosition.Left,
            BatteryServiceCodec.HeadsetPositions([("a", null, "Battery - Left")])["a"]);
    }

    [Theory]
    [InlineData("Battery left")]
    [InlineData("Battery level left")]
    [InlineData("Battery-level left")]
    [InlineData("Battery Level (L)")]
    [InlineData("(left) right")]
    [InlineData("Left and right")]
    [InlineData("Left-Right")]
    [InlineData("Left earbud battery lifetime")]
    [InlineData("Battery Level _")]
    [InlineData("Case closed")]
    [InlineData("Case- ")]
    [InlineData("R")]
    [InlineData("耳机")]
    [InlineData("left\0")]
    [InlineData("\tright")]
    [InlineData("Not the CHARGING CASE")]
    public void AmbiguousOrMalformedDescriptionsRemainUnassigned(string label)
    {
        var positions = BatteryServiceCodec.HeadsetPositions([("1", null, label), ("2", null, "Case".PadRight(65))]);
        Assert.All(positions.Values, p => Assert.Equal(BatteryPosition.Unspecified, p));
        Assert.Equal(2, positions.Count);
    }
}
