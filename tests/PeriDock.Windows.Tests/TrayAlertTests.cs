using System.IO;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;
using PeriDock.Windows.Shell;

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
    public void TestBalloonCannotConsumeOrMisdirectARealReminder()
    {
        bool allowed = false;
        int attempts = 0;
        var clock = new Clock();
        var tray = new TrayAlerts(clock, () => allowed, _ => { });
        Assert.False(tray.TryTest(() => attempts++));
        allowed = true;
        Assert.False(tray.TryTest(() => throw new InvalidOperationException()));
        Assert.True(tray.TryTest(() => attempts++));
        Assert.False(tray.TryTest(() => attempts++));
        Assert.True(tray.TryNotify(First));
        Assert.False(tray.TryTest(() => attempts++));
        Assert.Equal(1, attempts);
        Assert.Null(tray.Finish());
        clock.Advance(121);
        Assert.True(tray.TryNotify(Next));
        Assert.Equal(Next.DeviceId, tray.Finish());
    }

    [Fact]
    public void CloseFollowedByAnotherDeviceRoutesDelayedClicksToOverview()
    {
        var clock = new Clock();
        var tray = new TrayAlerts(clock, () => true, _ => { });
        Assert.True(tray.TryNotify(First));
        Assert.Null(tray.Finish(closed: true));
        clock.Advance(11);
        Assert.True(tray.TryNotify(Next));
        Assert.Null(tray.Finish());
    }

    [Fact]
    public void LateClickCannotOpenAnExpiredTarget()
    {
        var clock = new Clock();
        var tray = new TrayAlerts(clock, () => true, _ => { });
        Assert.True(tray.TryNotify(First));
        clock.Advance(60);
        Assert.Null(tray.Finish());
        Assert.True(tray.MayInterrupt);
    }

    [Theory]
    [InlineData(null, null, NotificationBlock.None)]
    [InlineData(0, null, NotificationBlock.User)]
    [InlineData(0, 0, NotificationBlock.User)]
    [InlineData(1, 0, NotificationBlock.None)]
    [InlineData(1, 1, NotificationBlock.Policy)]
    [InlineData(0, 1, NotificationBlock.Policy)]
    [InlineData("0", "1", NotificationBlock.None)]
    public void OnlyExplicitDisabledSettingsBlockTheShell(object? enabled, object? policy, NotificationBlock expected)
    {
        Assert.Equal(expected, WindowsIntegration.ReadNotificationBlock((_, name) => name switch
        {
            "ToastEnabled" => enabled,
            "NoToastApplicationNotification" => policy,
            _ => throw new InvalidOperationException(name)
        }));
    }

    [Fact]
    public void InaccessibleRegistryValuesDoNotOverrideOtherSettingsOrCrashReview()
    {
        Assert.Equal(NotificationBlock.User, WindowsIntegration.ReadNotificationBlock((_, name) =>
            name == "ToastEnabled" ? 0 : throw new UnauthorizedAccessException()));
        Assert.Equal(NotificationBlock.None, WindowsIntegration.ReadNotificationBlock((_, _) => throw new IOException()));
    }

    [Fact]
    public void DisabledSystemNotificationsDoNotConsumeTheLowReminder()
    {
        var now = DateTimeOffset.UnixEpoch;
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "模拟鼠标", DeviceKind.Mouse, LinkState.Online);
        var sample = new RecordedCell(new(Cell.Main, 15, null, Origin.Gatt, now, now, ChargeState.NotCharging), now);
        var channel = new ChannelView(device, LinkState.Online, Failure.None, [sample], [sample], false);
        var prefs = new Preferences();
        var card = Assert.Single(DeviceLayout.Cards([channel], prefs));
        int master = 0;
        var clock = new Clock();
        var requests = new List<Alert>();
        var tray = new TrayAlerts(clock, () => WindowsIntegration.ReadNotificationBlock((_, key) => key == "ToastEnabled" ? master : null)
            == NotificationBlock.None, requests.Add);
        Assert.True(card.IsLow);
        Assert.False(Alerts.Review(card, prefs, tray, now));
        Assert.Empty(prefs.Alerts);
        Assert.Empty(requests);
        Assert.Null(tray.Finish());
        master = 1;
        Assert.True(Alerts.Review(card, prefs, tray, now));
        Assert.Equal(card.Id, tray.Finish());
        clock.Advance(30);
        Assert.False(Alerts.Review(card, prefs, tray, now.AddSeconds(30)));
        Assert.Equal(AlertSeverity.Low, Assert.Single(requests).Severity);
    }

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
        // There was no close or click event for the previous device.
        Assert.Null(tray.Finish());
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
