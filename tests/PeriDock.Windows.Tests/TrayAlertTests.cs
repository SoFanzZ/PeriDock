using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TrayAlertTests
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long GetTimestamp() => ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private static readonly Alert First = new("one", "模拟鼠标", Cell.Main, 9, AlertSeverity.Critical);
    private static readonly Alert Next = new("two", "模拟键盘", Cell.Main, 15, AlertSeverity.Low);

    [Fact]
    public void OneBalloonAtATimeAndOnlyTheAcceptedDeviceIsTheClickTarget()
    {
        var clock = new Clock();
        var sent = new List<Alert>();
        var tray = new TrayAlerts(clock, () => true, sent.Add);
        Assert.True(tray.TryNotify(First));
        Assert.False(tray.TryNotify(Next));
        clock.Advance(15);
        Assert.False(tray.MayInterrupt);
        Assert.Equal(First.DeviceId, tray.Finish());
        Assert.Null(tray.Finish());
        Assert.True(tray.TryNotify(Next));
        Assert.Equal(Next.DeviceId, tray.Finish());
        Assert.False(tray.MayInterrupt);
        clock.Advance(10);
        Assert.True(tray.MayInterrupt);
        Assert.Equal([First, Next], sent);
    }

    [Fact]
    public void MissingCloseCannotStarveFutureAlertsAndDoesNotBypassQuietMode()
    {
        var clock = new Clock();
        bool allowed = true;
        var tray = new TrayAlerts(clock, () => allowed, _ => { });
        Assert.True(tray.TryNotify(First));
        clock.Advance(59);
        Assert.False(tray.TryNotify(Next));
        clock.Advance(1);
        allowed = false;
        Assert.False(tray.TryNotify(Next));
        allowed = true;
        Assert.True(tray.TryNotify(Next));
        Assert.Equal(Next.DeviceId, tray.Finish());
    }

    [Fact]
    public void ShellFailureDoesNotConsumeAnAlertOrLeaveAWrongClickTarget()
    {
        bool fail = true;
        var tray = new TrayAlerts(new Clock(), () => true, _ =>
        {
            if (fail) throw new InvalidOperationException("Synthetic shell failure");
        });
        Assert.False(tray.TryNotify(First));
        Assert.Null(tray.Finish());
        fail = false;
        Assert.True(tray.TryNotify(Next));
        Assert.Equal(Next.DeviceId, tray.Finish());
    }
}
