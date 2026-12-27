using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TaskbarScanTests
{
    private static readonly TaskbarFrame Bar = new(1, new(0, 1040, 1920, 40), null, 96, 2);
    private static readonly TaskbarGap Valid = new(new(500, 1040, 340, 40), null);

    [Fact]
    public async Task TimeoutDoesNotBlockRecoveryAndALateResponseCannotOverwriteTheNewGap()
    {
        var clock = new FakeTimeProvider();
        var first = new TaskCompletionSource<TaskbarGap>(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        var scan = new TaskbarScan(clock, (_, _) => ++attempts == 1 ? first.Task : Task.FromResult(Valid));
        var pending = scan.ReadAsync(Bar, true);
        Assert.True(scan.Pending);
        Assert.Null(await scan.ReadAsync(Bar, false));
        clock.Advance(TimeSpan.FromSeconds(3));
        Assert.Null(await pending);
        Assert.False(scan.Pending);
        Assert.False(scan.CanRetry);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(Valid, await scan.ReadAsync(Bar with { Handle = 5 }, false));
        first.SetResult(new(null, 0xffffff));
        Assert.Null(await pending);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task TwoBlockedCallsStayBoundedAndAFreeSlotEnablesRetry()
    {
        var clock = new FakeTimeProvider();
        var first = new TaskCompletionSource<TaskbarGap>(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource<TaskbarGap>(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var scan = new TaskbarScan(clock, (_, _) => ++calls switch
        {
            1 => first.Task, 2 => second.Task, _ => Task.FromResult(Valid)
        });
        for (int i = 0; i < 10; i++)
        {
            var pending = scan.ReadAsync(Bar, false);
            clock.Advance(TimeSpan.FromSeconds(3));
            Assert.Null(await pending);
            clock.Advance(TimeSpan.FromSeconds(20));
        }
        Assert.Equal(2, calls);
        first.SetException(new InvalidOperationException("Old provider"));
        Assert.Equal(Valid, await scan.ReadAsync(Bar, false));
        second.SetResult(default);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task ForegroundBurstsCoalesceButNewBarsAndDpiChangesNeedNewGeometry()
    {
        Assert.True(TaskbarScan.SameGeometry(Bar with { Foreground = 9 }, Bar));
        Assert.False(TaskbarScan.SameGeometry(null, Bar));
        Assert.False(TaskbarScan.SameGeometry(Bar with { Handle = 3 }, Bar));
        Assert.False(TaskbarScan.SameGeometry(Bar with { Dpi = 144 }, Bar));
        var clock = new FakeTimeProvider();
        int calls = 0;
        var scan = new TaskbarScan(clock, (_, _) => { calls++; return Task.FromResult(Valid); });
        for (int i = 0; i < 100; i++)
        {
            if (scan.CanRescanOnFocus) await scan.ReadAsync(Bar with { Foreground = i + 5 }, false);
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }
        Assert.Equal(5, calls);
    }

    [Fact]
    public void PreviouslySelectedScreenRemainsFixedWhenMadePrimary()
    {
        const string primary = @"\\.\DISPLAY2", secondary = @"\\.\DISPLAY1";
        var list = TaskbarEditor.ScreenChoices([(primary, true, 1920, 1080), (secondary, false, 1280, 720)],
            primary.ToLowerInvariant());
        Assert.Equal(3, list.Count);
        Assert.Null(list[0].Name);
        Assert.Equal("跟随主屏", list[0].Caption);
        Assert.Equal(primary, list[1].Name);
        Assert.Contains("主屏", list[1].Caption);
        var missing = TaskbarEditor.ScreenChoices([(secondary, true, 1280, 720)], primary);
        Assert.Equal(primary, missing[^1].Name);
        Assert.Contains("暂不可用", missing[^1].Caption);
    }
}
