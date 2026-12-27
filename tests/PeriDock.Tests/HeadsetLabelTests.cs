using PeriDock.Adapters;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HeadsetLabelTests
{
    [Theory]
    [InlineData(" Left_Earbud-Battery Level ", "right  battery level", "Charging Case Battery Level")]
    [InlineData("Battery Level - Left", "BATTERY_RIGHT", "case battery level")]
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

    [Theory]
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
