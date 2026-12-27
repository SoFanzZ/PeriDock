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
        Assert.EndsWith("耳机  30% · 充电中", low);
        var critical = TrayTooltip.Resolve([pinned with { Options = new(Low: 35, Critical: 30) }], false);
        Assert.EndsWith("耳机  30% · 充电中", critical);
        Assert.DoesNotContain("紧急", critical);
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
        Assert.Contains("左耳 6% · 充电中", tray);
        Assert.DoesNotContain("紧急", tray);
        Assert.Contains("右耳 18% 偏低", tray);
        var row = new PeriDock.Desktop.ViewModels.DeviceRow(card, Now);
        Assert.Equal("左耳充电中", row.Status);
        Assert.True(row.IsLow);
        Assert.False(row.IsCritical);
        Assert.False(Assert.Single(row.Parts, p => p.Charging).IsLow);
        var model = new PeriDock.Desktop.ViewModels.PanelViewModel();
        model.Working(false);
        model.Display([card], Now, false);
        Assert.Contains("1 台低电量", model.Summary);
        Assert.Equal(6, model.Lowest?.Percent);
        Assert.DoesNotContain("台充电中", model.Summary);
        Assert.Contains("右耳 18% 放电中", row.AccessibleName);
        Assert.Contains("右耳 · 低电提醒待发送", row.ReminderNote);
        Assert.DoesNotContain("暂停", row.ReminderNote);
    }

    [Fact]
    public void EqualLevelsPreferTheUnpoweredEarAcrossArrivalOrdersAndShellSurfaces()
    {
        var charging = Part(8, ChargeState.Charging, "a");
        charging = charging with { Value = charging.Value with { Position = BatteryPosition.Left } };
        var draining = Part(8, ChargeState.Discharging, "b");
        draining = draining with { Value = draining.Value with { Position = BatteryPosition.Right } };
        foreach (var input in new[] { new[] { charging, draining }, [draining, charging] })
        {
            var card = Card("耳机", input) with { Options = new(ShowOnTaskbar: true) };
            Assert.Same(draining, card.Active.DisplayReading);
            Assert.Same(draining.Value, card.ConfirmedBattery);
            var row = new PeriDock.Desktop.ViewModels.DeviceRow(card, Now);
            Assert.Equal("右耳", row.MinimumPart);
            Assert.False(row.Charging);
            var tip = TrayTooltip.Resolve([card], false);
            Assert.Contains("右耳 8% · 电量紧急", tip);
            Assert.DoesNotContain("充电中", tip);
            Assert.Equal(BatteryPosition.Right, Assert.Single(TaskbarDevices.Select([card], false)).Position);
            Assert.True(Assert.Single(TaskbarDevices.ForGlance([card], false)).CriticalWarning);
        }
    }

    [Fact]
    public void TrayPreservesTwoStatusesAndNeverSplitsAnAliasGrapheme()
    {
        var box = Part(0, ChargeState.Charging, "box");
        var ear = Part(7, ChargeState.NotCharging, "right");
        const string element = "👩‍💻";
        var sample = Card(string.Concat(Enumerable.Repeat(element, 10)),
            box with { Value = box.Value with { Position = BatteryPosition.Case } },
            ear with { Value = ear.Value with { Position = BatteryPosition.Right } });
        var text = TrayTooltip.Resolve([sample], false);
        Assert.True(text.Length <= 62);
        Assert.Contains(element + "…", text);
        Assert.EndsWith("充电盒 0% · 充电中 / 右耳 7% 紧急", text);
        var missing = sample.Active with { Current = [sample.Active.Current[0]] };
        Assert.DoesNotContain("右耳", TrayTooltip.Resolve([sample with { Active = missing, Channels = [missing] }], false));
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
    public void DisappearanceBeatsATransientOnlineStatusAndPinnedTrayReading()
    {
        var sample = Card("键盘", Part(18, ChargeState.Charging));
        var missing = sample.Active with { Discovered = false };
        var card = sample with { Active = missing, Channels = [missing], Pinned = true };
        var row = new PeriDock.Desktop.ViewModels.DeviceRow(card, Now);
        Assert.False(row.Online);
        Assert.False(row.HasReading);
        Assert.Equal("", row.Value);
        Assert.Equal("未连接", row.Status);
        Assert.EndsWith("键盘  未连接", TrayTooltip.Resolve([card], false));
    }

    [Fact]
    public void LongDeviceTitlesNeverHideCriticalStatus()
    {
        var tip = TrayTooltip.Resolve([Card(new string('长', 60), Part(0, ChargeState.Discharging))], false);
        Assert.True(tip.Length <= 62);
        Assert.EndsWith("…  0% · 电量紧急", tip);
    }
}
