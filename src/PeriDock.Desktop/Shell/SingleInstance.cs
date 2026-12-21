namespace PeriDock.Desktop.Shell;

internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle show;
    private readonly EventWaitHandle exit;
    private readonly List<RegisteredWaitHandle> waits = [];
    public bool Owner { get; }

    public SingleInstance() : this(@"Local\PeriDock.Desktop.v1") { }

    internal SingleInstance(string prefix)
    {
        mutex = new Mutex(true, prefix, out bool created);
        Owner = created;
        show = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Show");
        exit = new EventWaitHandle(false, EventResetMode.AutoReset, prefix + ".Exit");
    }

    public void Signal(bool requestExit)
    {
        if (requestExit) exit.Set(); else show.Set();
    }

    public void Listen(Action<bool> action)
    {
        waits.Add(ThreadPool.RegisterWaitForSingleObject(show, (_, _) => action(false), null, -1, false));
        waits.Add(ThreadPool.RegisterWaitForSingleObject(exit, (_, _) => action(true), null, -1, false));
    }

    public void Dispose()
    {
        foreach (var wait in waits) wait.Unregister(null);
        show.Dispose();
        exit.Dispose();
        if (Owner) mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
