namespace PeriDock.Application;

public enum PauseCause { User, ScreenLock, Sleep }

/// <summary>Owned by the UI dispatcher. Resume only once all independent pause reasons have cleared.</summary>
public sealed class MonitoringGate
{
    private readonly HashSet<PauseCause> reasons = [];
    public bool Paused => reasons.Count > 0;
    public bool Manual => reasons.Contains(PauseCause.User);

    public bool Set(PauseCause cause, bool active)
    {
        bool before = Paused;
        if (active) reasons.Add(cause);
        else reasons.Remove(cause);
        return before != Paused;
    }
}
