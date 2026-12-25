using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Application;

public enum Phase { Unknown, Discharging, Charging, External, Full }

public readonly record struct HistoryPoint(long Second, byte Percent, Phase Phase, Origin Source, bool BreakBefore);
public sealed record HistorySnapshot(Dictionary<string, HistoryPoint[]> Series);

/// <summary>Optional history. Owned by the UI dispatcher and persisted as immutable copies by a worker.</summary>
public sealed class BatteryHistory
{
    public const int MaxSeries = 24;
    public const int DefaultDays = 7;
    public const int MaxDays = 30;
    private const int Bucket = 600;
    private const int Day = 24 * 3600;
    // Both boundaries can be sampled, e.g. 09:00 on day one and exactly 09:00 thirty days later.
    internal const int MaxPointsPerSeries = MaxDays * Day / Bucket + 1;
    private const int MaxGap = 35 * 60;
    private readonly Dictionary<string, List<HistoryPoint>> history = [];
    private HashSet<string> continuous = [];
    private bool prunedOnLoad;

    public static bool SupportsRetention(int days) => days is 1 or DefaultDays or MaxDays;

    public BatteryHistory(HistorySnapshot? snapshot, DateTimeOffset now, int days = DefaultDays)
    {
        if (!SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        if (snapshot == null) return;
        Validate(snapshot);
        long end = now.ToUnixTimeSeconds();
        long cutoff = end - days * Day;
        foreach (var (key, points) in snapshot.Series)
        {
            var kept = points.Where(p => p.Second >= cutoff && p.Second <= end).ToList();
            prunedOnLoad |= kept.Count != points.Length;
            if (kept.Count > 0) history.Add(key, kept);
        }
    }

    internal static void Validate(HistorySnapshot snapshot)
    {
        if (snapshot.Series is null || snapshot.Series.Count > MaxSeries) throw new InvalidDataException();
        foreach (var (key, points) in snapshot.Series)
        {
            if (key.Length != 32 || !key.All(char.IsAsciiHexDigit) ||
                points is null || points.Length > MaxPointsPerSeries) throw new InvalidDataException();
            long previous = -1;
            foreach (var point in points)
            {
                if (point.Second < 0 || point.Second > DateTimeOffset.MaxValue.ToUnixTimeSeconds() ||
                    point.Second / Bucket <= previous ||
                    point.Percent > 100 || !Enum.IsDefined(point.Source) || point.Source == Origin.Windows ||
                    !Enum.IsDefined(point.Phase)) throw new InvalidDataException();
                previous = point.Second / Bucket;
            }
        }
    }

    // The archive stores neither channel names nor part labels. Routes of a merged device remain separate.
    private static string Key(string channel, string part) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"PeriDock/history/v1/{channel}\0{part}")))[..32];

    public HistorySnapshot Snapshot() => new(history.ToDictionary(x => x.Key, x => x.Value.ToArray()));

    public IReadOnlyList<HistoryPoint> For(string channel, string part, DateTimeOffset since) =>
        history.TryGetValue(Key(channel, part), out var series)
            ? series.Where(p => p.Second >= since.ToUnixTimeSeconds()).ToArray() : [];

    public bool Observe(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, int days = DefaultDays)
    {
        if (!SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        long end = now.ToUnixTimeSeconds();
        long cutoff = end - days * Day;
        // Persist startup pruning on the next background write, even with all devices offline.
        bool changed = prunedOnLoad;
        prunedOnLoad = false;
        foreach (var (key, series) in history.ToArray())
        {
            // Most renders only need the two boundaries of each ordered series.
            if (series[0].Second >= cutoff && series[^1].Second <= end) continue;
            changed |= series.RemoveAll(p => p.Second < cutoff || p.Second > end) != 0;
            if (series.Count == 0) history.Remove(key);
        }
        var current = new HashSet<string>();
        foreach (var channel in cards.SelectMany(c => c.Channels))
        {
            if (channel.Paused || channel.State != LinkState.Online || channel.Error != Failure.None) continue;
            foreach (var sample in channel.Current)
            {
                var cell = sample.Value;
                if (cell.SampledAt is not { } at || cell.Percent is not int level || at > now ||
                    at.ToUnixTimeSeconds() < cutoff || cell.Source == Origin.Windows || !cell.IsValid) continue;
                long second = at.ToUnixTimeSeconds();
                var key = Key(channel.Device.Id, cell.Part);
                if (!history.TryGetValue(key, out var list))
                {
                    if (history.Count >= MaxSeries)
                    {
                        var oldest = history.Keys.Where(x => !current.Contains(x) && !continuous.Contains(x))
                            .MinBy(x => history[x][^1].Second);
                        if (oldest is null) continue;
                        history.Remove(oldest);
                    }
                    history.Add(key, list = []);
                }
                current.Add(key);
                var phase = StateOf(cell);
                var point = new HistoryPoint(second, (byte)level, phase, cell.Source, false);
                if (list.Count > 0)
                {
                    var previous = list[^1];
                    if (second <= previous.Second) continue;
                    bool gap = !continuous.Contains(key) || second - previous.Second > MaxGap ||
                        previous.Source != cell.Source || phase != previous.Phase;
                    if (second / Bucket == previous.Second / Bucket)
                    {
                        if (!gap && previous.Percent == level) continue;
                        list.RemoveAt(list.Count - 1);
                        gap |= previous.BreakBefore;
                    }
                    point = point with { BreakBefore = gap };
                }
                list.Add(point);
                changed = true;
            }
        }
        continuous = current;
        return changed;
    }

    public static Phase StateOf(Cell cell) => cell switch
    {
        { Charge: ChargeState.Charging } => Phase.Charging,
        { Charge: ChargeState.Full } => Phase.Full,
        { Power: PowerSource.External } => Phase.External,
        { Charge: ChargeState.Discharging } => Phase.Discharging,
        { Charge: ChargeState.NotCharging, Power: PowerSource.Battery } => Phase.Discharging,
        _ => Phase.Unknown
    };

    // Extrapolate only a sustained, monotone discharge with several genuine steps. Never bridge interruptions.
    public static TimeSpan? Estimate(IReadOnlyList<HistoryPoint> points, Cell? current, DateTimeOffset now)
    {
        if (points.Count < 6 || current?.Percent is not > 0 || current.SampledAt is not { } time ||
            time > now || now - time > TimeSpan.FromMinutes(35) || current.Source == Origin.Windows ||
            StateOf(current) != Phase.Discharging) return null;
        var last = points[^1];
        if (last.Phase != Phase.Discharging || last.Source != current.Source || last.Percent != current.Percent ||
            last.Second > time.ToUnixTimeSeconds() || time.ToUnixTimeSeconds() - last.Second >= Bucket) return null;
        int start = points.Count - 1, falls = 0;
        while (start > 0)
        {
            var right = points[start];
            var left = points[start - 1];
            if (right.BreakBefore || left.Phase != Phase.Discharging || left.Source != last.Source ||
                left.Percent < right.Percent || right.Second - left.Second is <= 0 or > MaxGap ||
                last.Second - left.Second > Day) break;
            if (left.Percent > right.Percent) falls++;
            start--;
        }
        var first = points[start];
        var elapsed = last.Second - first.Second;
        var drop = first.Percent - last.Percent;
        if (points.Count - start < 6 || falls < 3 || elapsed < 2 * 3600 || drop < 5) return null;
        double seconds = (double)elapsed * last.Percent / drop;
        return seconds > 30 * Day ? null : TimeSpan.FromSeconds(seconds);
    }
}
