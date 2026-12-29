namespace PeriDock.Windows.Transport;

// Allocated only for an explicit measurement. Count calls, including failed
// attempts, without retaining handles, endpoints, payloads or input events.
public sealed class HidTraffic
{
    private long writes, gets;
    public long Writes => Interlocked.Read(ref writes);
    public long FeatureGets => Interlocked.Read(ref gets);

    internal void Output() => Interlocked.Increment(ref writes);
    internal void Get() => Interlocked.Increment(ref gets);
}
