using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

internal readonly record struct TaskbarGap(PixelRect? Area, int? Background);

// Called by the UI dispatcher. UI Automation may block inside Explorer and
// cannot be cancelled. Permit a single replacement without queuing more work.
internal sealed class TaskbarScan(TimeProvider clock, Func<TaskbarFrame, bool, Task<TaskbarGap>> locate)
{
    private readonly List<Task<TaskbarGap>> workers = new(2);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(3);
    private long? failedAt;
    private long? startedAt;
    private int failures;

    internal bool Pending { get; private set; }
    internal bool CanRetry => !Pending && (failedAt is not long failed ||
        clock.GetElapsedTime(failed) >= TimeSpan.FromSeconds(1 << Math.Min(failures, 4)));

    // Foreground changes often arrive in bursts. Placement can be raised
    // immediately; only repeat the expensive accessibility query after settling.
    internal bool CanRescanOnFocus => startedAt is not long started ||
        clock.GetElapsedTime(started) >= TimeSpan.FromSeconds(2);

    internal static bool SameGeometry(TaskbarFrame? before, TaskbarFrame current) =>
        before is { } old && old with { Foreground = current.Foreground } == current;

    internal async Task<TaskbarGap?> ReadAsync(TaskbarFrame frame, bool sample)
    {
        if (!CanRetry) return null;
        workers.RemoveAll(static task => task.IsCompleted);
        if (workers.Count == 2) return Timeout();
        Pending = true;
        startedAt = clock.GetTimestamp();
        try
        {
            var task = locate(frame, sample);
            workers.Add(task);
            TaskbarGap found;
            try { found = await task.WaitAsync(Limit, clock); }
            catch (TimeoutException)
            {
                // A detached COM call may still fail after Explorer restarts.
                _ = task.ContinueWith(static t => { _ = t.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                return Timeout();
            }
            if (clock.GetElapsedTime(startedAt.Value) > Limit) return Timeout();
            failures = 0;
            failedAt = null;
            return found;
        }
        finally { Pending = false; }
    }

    private TaskbarGap? Timeout()
    {
        failedAt = clock.GetTimestamp();
        failures = Math.Min(failures + 1, 4);
        return null;
    }
}
