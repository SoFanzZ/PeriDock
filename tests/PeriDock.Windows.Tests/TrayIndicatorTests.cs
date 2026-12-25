using System.Drawing;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TrayIndicatorTests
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

    [Theory]
    [InlineData(ChargeState.Unknown)]
    [InlineData(ChargeState.NotCharging)]
    [InlineData(ChargeState.Discharging)]
    public void ExternalPowerAndOneHundredPercentDoNotImplyAChargeState(ChargeState charge)
    {
        var (icon, tip) = TrayIndicator.Resolve([Card("耳机", Part(100, charge))], false);
        Assert.Equal(100, icon.Percent);
        Assert.Equal(TrayMark.None, icon.Mark);
        Assert.False(icon.HasSymbol);
        Assert.Equal(Color.Navy, icon.Background(Color.Navy));
        Assert.Contains("100% · 电量正常", tip);
        Assert.DoesNotContain("充电中", tip);
        Assert.DoesNotContain("已充满", tip);
    }

    [Fact]
    public void ExplicitStateChangesInvalidateTheIconEvenAtTheSamePercentage()
    {
        var charging = TrayIndicator.Resolve([Card("耳机", Part(98, ChargeState.Charging))], false);
        var full = TrayIndicator.Resolve([Card("耳机", Part(98, ChargeState.Full))], false);
        Assert.NotEqual(charging.Icon, full.Icon);
        Assert.Equal(TrayMark.Charging, charging.Icon.Mark);
        Assert.Equal(TrayMark.Full, full.Icon.Mark);
        Assert.True(charging.Icon.HasSymbol && full.Icon.HasSymbol);
        Assert.Contains("98% · 充电中", charging.Tip);
        Assert.Contains("98% · 已充满", full.Tip);
        var color = charging.Icon.Background(Color.Navy);
        Assert.True(color.G > color.R && color.G > color.B);
    }

    [Fact]
    public void SelectionAndChargeFollowThePinnedCardsLowestFreshPercentage()
    {
        var other = Card("其他", Part(1, ChargeState.Full));
        var tier = new RecordedCell(new Cell("case", null, BatteryTier.Full, Origin.Gatt, Now, Now, ChargeState.Full), Now);
        var pinned = Card("耳机", tier, Part(95, ChargeState.Full, "left"),
            Part(30, ChargeState.Charging, "right")) with { Pinned = true, Options = new(Low: 30, Critical: 15) };
        var low = TrayIndicator.Resolve([other, pinned], false);
        Assert.Equal(new TrayIndicator(30, AlertSeverity.Low, TrayMark.Charging), low.Icon);
        Assert.Contains("耳机  30% · 电量偏低 · 充电中", low.Tip);
        var critical = TrayIndicator.Resolve([pinned with { Options = new(Low: 35, Critical: 30) }], false);
        Assert.Equal(AlertSeverity.Critical, critical.Icon.Severity);
        Assert.Contains("电量紧急 · 充电中", critical.Tip);
        var red = low.Icon.Background(Color.Navy);
        var darkRed = critical.Icon.Background(Color.Navy);
        Assert.True(red.R > red.G && red.R > red.B);
        Assert.True(darkRed.R > darkRed.G && darkRed.R > darkRed.B);
        Assert.NotEqual(red, darkRed);
        var hidden = pinned with { Options = new(Hidden: true) };
        Assert.Equal(1, TrayIndicator.Resolve([hidden, other], false).Icon.Percent);
    }

    [Fact]
    public void ExplicitPartKeepsTheMinimumAndItsOwnChargingStateAcrossSurfaces()
    {
        var left = Part(6, ChargeState.Charging, "a");
        var right = Part(18, ChargeState.Discharging, "b");
        var sample = Card("耳机", left with { Value = left.Value with { Position = BatteryPosition.Left } },
            right with { Value = right.Value with { Position = BatteryPosition.Right } });
        var card = Assert.Single(DeviceLayout.Cards([sample.Active], new()));
        var tray = TrayIndicator.Resolve([card], false);
        Assert.Contains("左耳 6% · 电量紧急 · 充电中", tray.Tip);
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
        var paused = TrayIndicator.Resolve([pinned], true);
        Assert.Equal(TrayMark.Paused, paused.Icon.Mark);
        Assert.Null(paused.Icon.Percent);
        Assert.DoesNotContain("%", paused.Tip);
        foreach (var view in new[] { active with { Paused = true }, active with { State = LinkState.Offline },
            active with { Error = Failure.Disconnected }, active with { BusReleased = true },
            active with { Current = [] }, active with { Current = [active.Current[0] with { EvidenceAt = null }] } })
        {
            var (icon, tip) = TrayIndicator.Resolve([pinned with { Active = view, Channels = [view] }], false);
            Assert.Null(icon.Percent);
            Assert.Equal(AlertSeverity.None, icon.Severity);
            Assert.False(icon.HasSymbol);
            Assert.DoesNotContain("%", tip);
            Assert.DoesNotContain("充电中", tip);
        }
    }

    [Fact]
    public void LongDeviceTitlesNeverHideCriticalStatus()
    {
        var (icon, tip) = TrayIndicator.Resolve([Card(new string('长', 60), Part(0, ChargeState.Discharging))], false);
        Assert.True(icon.HasSymbol);
        Assert.Equal(AlertSeverity.Critical, icon.Severity);
        Assert.True(tip.Length <= 62);
        Assert.EndsWith("…  0% · 电量紧急", tip);
    }
}
