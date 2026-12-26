using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TrayTooltipTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static RecordedCell Part(int percent, ChargeState charge, string part = Cell.Main) =>
        new(new(part, percent, null, Origin.Gatt, Now, Now, charge, PowerSource.External), Now);

    private static DeviceCard Card(string name, params RecordedCell[] cells)
    {
        var device = new Endpoint(new(name, LinkKind.BluetoothLE), name, DeviceKind.Headset, LinkState.Online);
        var active = new ChannelView(device, LinkState.Online, Failure.None, cells, cells, false);
        return new(device.Id, name, new(), active, [active], false);
    }

    [Fact]
    public void EmptyTrayExplainsWhyNoReadingIsShown()
    {
        Assert.Equal("PeriDock · 等待设备连接", TrayTooltip.Resolve([], false));
        Assert.Equal("PeriDock · 监控已暂停", TrayTooltip.Resolve([], true));
    }

    [Theory]
    [InlineData(ChargeState.Unknown)]
    [InlineData(ChargeState.NotCharging)]
    [InlineData(ChargeState.Discharging)]
    public void ExternalPowerAndOneHundredPercentDoNotImplyAChargeState(ChargeState charge)
    {
        var tip = TrayTooltip.Resolve([Card("耳机", Part(100, charge))], false);
        Assert.Contains("100% · 电量正常", tip);
        Assert.DoesNotContain("充电中", tip);
        Assert.DoesNotContain("已充满", tip);
    }

    [Fact]
    public void StatusAndPercentageChangesAreReflectedInTheTooltip()
    {
        var charging = TrayTooltip.Resolve([Card("耳机", Part(98, ChargeState.Charging))], false);
        var full = TrayTooltip.Resolve([Card("耳机", Part(98, ChargeState.Full))], false);
        Assert.Contains("98% · 充电中", charging);
        Assert.Contains("98% · 已充满", full);
        for (int percent = 0; percent <= 100; ++percent)
            Assert.Contains($"  {percent}% · ", TrayTooltip.Resolve([Card("耳机", Part(percent, ChargeState.Unknown))], false));
    }

    [Fact]
    public void SelectionAndChargeFollowThePinnedCardsLowestFreshPercentage()
    {
        var other = Card("其他", Part(1, ChargeState.Full));
        var tier = new RecordedCell(new Cell("case", null, BatteryTier.Full, Origin.Gatt, Now, Now, ChargeState.Full), Now);
        var pinned = Card("耳机", tier, Part(95, ChargeState.Full, "left"),
            Part(30, ChargeState.Charging, "right")) with { Pinned = true, Options = new(Low: 30, Critical: 15) };
        var low = TrayTooltip.Resolve([other, pinned], false);
        Assert.Contains("耳机  30% · 电量偏低 · 充电中", low);
        var critical = TrayTooltip.Resolve([pinned with { Options = new(Low: 35, Critical: 30) }], false);
        Assert.Contains("电量紧急 · 充电中", critical);
        var hidden = pinned with { Options = new(Hidden: true) };
        Assert.Contains("其他  1%", TrayTooltip.Resolve([hidden, other], false));
        var row = new PeriDock.Desktop.ViewModels.DeviceRow(pinned, Now);
        Assert.Equal("取消固定", row.PinText);
        Assert.Contains("已固定托盘提示", row.AccessibleName);
        row.Update(pinned with { Pinned = false }, Now);
        Assert.Equal("固定托盘提示", row.PinText);
    }

    [Fact]
    public void ExplicitPartKeepsTheMinimumAndItsOwnChargingStateAcrossSurfaces()
    {
        var left = Part(6, ChargeState.Charging, "a");
        var right = Part(18, ChargeState.Discharging, "b");
        var sample = Card("耳机", left with { Value = left.Value with { Position = BatteryPosition.Left } },
            right with { Value = right.Value with { Position = BatteryPosition.Right } });
        var card = Assert.Single(DeviceLayout.Cards([sample.Active], new()));
        var tray = TrayTooltip.Resolve([card], false);
        Assert.Contains("左耳 6% · 电量紧急 · 充电中", tray);
        var row = new PeriDock.Desktop.ViewModels.DeviceRow(card, Now);
        Assert.Equal("左耳充电中", row.Status);
        Assert.Contains("右耳 18% 放电中", row.AccessibleName);
        Assert.Contains("右耳 · 低电提醒待发送", row.ReminderNote);
        Assert.DoesNotContain("暂停", row.ReminderNote);
    }

    [Fact]
    public void PausingOfflineOrLosingFreshEvidenceClearsThePercentageAndCharge()
    {
        var pinned = Card("耳机", Part(8, ChargeState.Charging)) with { Pinned = true };
        var active = pinned.Active;
        Assert.Equal("PeriDock · 监控已暂停", TrayTooltip.Resolve([pinned], true));
        foreach (var view in new[] { active with { Paused = true }, active with { State = LinkState.Offline },
            active with { Error = Failure.Disconnected }, active with { BusReleased = true },
            active with { Current = [] }, active with { Current = [active.Current[0] with { EvidenceAt = null }] } })
        {
            var tip = TrayTooltip.Resolve([pinned with { Active = view, Channels = [view] }], false);
            Assert.DoesNotContain("%", tip);
            Assert.DoesNotContain("充电中", tip);
        }
    }

    [Fact]
    public void LongDeviceTitlesNeverHideCriticalStatus()
    {
        var tip = TrayTooltip.Resolve([Card(new string('长', 60), Part(0, ChargeState.Discharging))], false);
        Assert.True(tip.Length <= 62);
        Assert.EndsWith("…  0% · 电量紧急", tip);
    }
}
