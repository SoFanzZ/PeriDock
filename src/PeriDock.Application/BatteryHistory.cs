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
    private const int Bucket = 600;
    private const int Week = 7 * 24 * 3600;
    private const int MaxGap = 35 * 60;
    private readonly Dictionary<string, List<HistoryPoint>> history = [];
    private HashSet<string> continuous = [];

    public BatteryHistory(HistorySnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot == null) return;
        if (snapshot.Series is null || snapshot.Series.Count > MaxSeries) throw new InvalidDataException();
        long end = now.ToUnixTimeSeconds();
        foreach (var (key, points) in snapshot.Series)
        {
            if (key.Length != 32 || !key.All(char.IsAsciiHexDigit) ||
                points is null || points.Length > Week / Bucket + 1) throw new InvalidDataException();
            var kept = new List<HistoryPoint>();
            long previous = -1;
            foreach (var point in points)
            {
                if (point.Second < 0 || point.Second / Bucket <= previous ||
                    point.Percent > 100 || !Enum.IsDefined(point.Source) || point.Source == Origin.Windows ||
                    !Enum.IsDefined(point.Phase)) throw new InvalidDataException();
                previous = point.Second / Bucket;
                if (point.Second >= end - Week && point.Second <= end) kept.Add(point);
            }
            if (kept.Count > 0) history.Add(key, kept);
        }
    }

    // The archive stores neither channel names nor part labels. Routes of a merged device remain separate.
    private static string Key(string channel, string part) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"PeriDock/history/v1/{channel}\0{part}")))[..32];

    public HistorySnapshot Snapshot() => new(history.ToDictionary(x => x.Key, x => x.Value.ToArray()));

    public IReadOnlyList<HistoryPoint> For(string channel, string part, DateTimeOffset since) =>
        history.TryGetValue(Key(channel, part), out var series)
            ? series.Where(p => p.Second >= since.ToUnixTimeSeconds()).ToArray() : [];

    public bool Observe(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, int days = 7)
    {
        if (days is not (1 or 7)) throw new ArgumentOutOfRangeException(nameof(days));
        long end = now.ToUnixTimeSeconds();
        long cutoff = end - days * 86400;
        bool changed = false;
        foreach (var (key, series) in history.ToArray())
        {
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
                current.Add(key);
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

    private static Phase StateOf(Cell cell) => cell switch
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
                last.Second - left.Second > 24 * 3600) break;
            if (left.Percent > right.Percent) falls++;
            start--;
        }
        var first = points[start];
        var elapsed = last.Second - first.Second;
        var drop = first.Percent - last.Percent;
        if (points.Count - start < 6 || falls < 3 || elapsed < 2 * 3600 || drop < 5) return null;
        double seconds = (double)elapsed * last.Percent / drop;
        return seconds > 30 * 86400 ? null : TimeSpan.FromSeconds(seconds);
    }
}
