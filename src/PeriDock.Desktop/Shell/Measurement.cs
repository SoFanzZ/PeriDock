using System.IO;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Shell;
using PeriDock.Windows.Transport;

namespace PeriDock.Desktop.Shell;

// Explicit local test mode. No device IDs, names, levels, credentials or paths in sample data.
internal sealed class Measurement(string directory, TimeProvider clock, Func<long>? readHeap = null, bool normal = false)
{
    private readonly string path = Path.Combine(directory, "monitor.json");
    private readonly string temporary = Path.Combine(directory, $"monitor.json.tmp-{Guid.NewGuid():N}");
    private readonly bool? elevated = WindowsIntegration.IsElevated();
    private DateTimeOffset last;
    private bool panelVisible;
    private int panelTransitions;
    private (int Count, int Bluetooth, int Receiver, int Measured, bool Paused, long? Bt, long? Radio, int Panel)? previous;
    private readonly long started = clock.GetTimestamp();
    private long? firstFreshMs;
    private long? firstSampleMs;
    private long acceptedWakeHints;
    internal HidTraffic Traffic { get; } = new();
    internal bool Normal { get; } = normal;
    internal void AcceptWakeHint() => acceptedWakeHints++;
    internal static Measurement? FromArguments(string[] args) => args.Contains("--measure")
        ? new(Environment.CurrentDirectory, TimeProvider.System, normal: args.Contains("--measure-normal")) : null;

    // Two hidden samples can bracket an open/close cycle. Count changes without recording UI activity.
    public void SetPanelVisible(bool visible)
    {
        if (panelVisible == visible) return;
        panelVisible = visible;
        panelTransitions++;
    }

    private static long? Latest(IEnumerable<DeviceCard> cards) => cards.SelectMany(c => c.Active.Current)
        .Max(cell => cell.EvidenceAt)?.ToUnixTimeSeconds();

    public void Sample(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        var now = clock.GetUtcNow();
        var fresh = cards.Where(c => c.Active.Current.Count > 0).ToList();
        var bluetooth = fresh.Count(c => c.Device.IsBluetooth);
        var receiver = fresh.Count(c => c.Device.Link == LinkKind.Receiver);
        var measured = fresh.Count(c => c.Active.Current.Any(x => x.Value.SampledAt.HasValue));
        if (fresh.Count > 0) firstFreshMs ??= (long)clock.GetElapsedTime(started).TotalMilliseconds;
        if (measured > 0) firstSampleMs ??= (long)clock.GetElapsedTime(started).TotalMilliseconds;
        var bluetoothEvidence = Latest(fresh.Where(c => c.Device.IsBluetooth));
        var receiverEvidence = Latest(fresh.Where(c => c.Device.Link == LinkKind.Receiver));
        var status = (fresh.Count, bluetooth, receiver, measured, paused, bluetoothEvidence, receiverEvidence, panelTransitions);
        if (previous == status && now >= last && now - last < TimeSpan.FromSeconds(4)) return;
        // A transient nonpositive estimate is unavailable. Keep all other independent counters.
        var bytes = readHeap?.Invoke() ?? GC.GetTotalMemory(forceFullCollection: false);
        var metrics = new
        {
            utc = now,
            normalMonitoring = Normal,
            firstFreshMs,
            firstSampleMs,
            acceptedWakeHints,
            hidWrites = Traffic.Writes,
            hidFeatureGets = Traffic.FeatureGets,
            paused,
            elevated,
            panelVisible,
            panelTransitions,
            fresh = fresh.Count,
            bluetooth,
            receiver,
            measured,
            bluetoothEvidence,
            receiverEvidence,
            managedBytes = bytes > 0 ? bytes : (long?)null,
            gen0 = GC.CollectionCount(0),
            gen2 = GC.CollectionCount(2),
            poolThreads = ThreadPool.ThreadCount,
            utcSeconds = now.ToUnixTimeSeconds()
        };
        try
        {
            if (previous == null && File.Exists(path)) return;
            File.WriteAllText(temporary, JsonSerializer.Serialize(metrics));
            File.Move(temporary, path, overwrite: previous != null);
            last = now;
            previous = status;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
