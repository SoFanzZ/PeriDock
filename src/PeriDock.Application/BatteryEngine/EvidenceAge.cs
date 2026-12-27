namespace PeriDock.Application.BatteryEngine;

// Process-local, per observation. Once the wall clock or elapsed time has
// exhausted the budget, only a different measurement can make it live again.
internal readonly record struct EvidenceAge(long Start, TimeSpan InitialAge, bool Expired = false)
{
    internal EvidenceAge Check(TimeProvider clock, long at, TimeSpan wallAge, TimeSpan limit)
    {
        if (Expired || wallAge <= limit && clock.GetElapsedTime(Start, at) <= limit - InitialAge)
            return this;
        return this with { Expired = true };
    }
}
