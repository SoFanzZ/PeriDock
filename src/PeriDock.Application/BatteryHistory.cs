using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Application;

// Both phase and source fit a byte. Keep a complete 30-day series under
// the large-object allocation threshold without narrowing timestamps.
public enum Phase : byte { Unknown, Discharging, Charging, External, Full }

public readonly record struct HistoryPoint(long Second, byte Percent, Phase Phase, Origin Source, bool BreakBefore);
public sealed record HistoryOwner(string Series, string Channel);
public sealed record HistorySnapshot(Dictionary<string, HistoryPoint[]> Series, HistoryOwner[]? Owners = null);
public readonly record struct RecordedPart(string Key, BatteryPosition Position);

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
    private Dictionary<string, long> continuous = [];
    private readonly Dictionary<string, string> owners = [];
    // Transient lookup only. Neither names, channel IDs nor part keys are added to the archive.
    private readonly Dictionary<string, (string Channel, RecordedPart Part)> components = [];
    private readonly Dictionary<string, DateTimeOffset> cleared = [];
    private DateTimeOffset recordAfter;
    private bool prunedOnLoad;
    private long visibleFrom, visibleThrough;
    private readonly TimeProvider? clock;
    private long lastTick, lastWall;
    private long? checkSince;
    private bool holdSamples;
    private int retentionDays;

    public bool Paused { get; private set; }

    public void SetPaused(bool paused, DateTimeOffset now)
    {
        if (Paused == paused) return;
        Paused = paused;
        continuous.Clear();
        // A render on resume can include readings obtained during the pause.
        if (!paused) recordAfter = now;
    }

    public bool CanAnalyze(string channel, DateTimeOffset? at) =>
        !Paused && at > recordAfter && at > cleared.GetValueOrDefault(channel);

    public static bool Connected(HistoryPoint left, HistoryPoint right) =>
        !right.BreakBefore && right.Second - left.Second is > 0 and <= MaxGap &&
        left.Phase == right.Phase && left.Source == right.Source;

    public static bool SupportsRetention(int days) => days is 1 or DefaultDays or MaxDays;

    // Only for destructive edits. Keep the live chart and all per-session
    // continuity/clear guards untouched until the new archive has been committed.
    public BatteryHistory CopyForEdit() => new(this);

    private BatteryHistory(BatteryHistory source)
    {
        foreach (var (key, points) in source.history) history.Add(key, new(points));
        continuous = new(source.continuous);
        owners = new(source.owners);
        components = new(source.components);
        cleared = new(source.cleared);
        recordAfter = source.recordAfter;
        Paused = source.Paused;
        prunedOnLoad = source.prunedOnLoad;
        (visibleFrom, visibleThrough) = (source.visibleFrom, source.visibleThrough);
        (clock, lastTick, lastWall) = (source.clock, source.lastTick, source.lastWall);
        (checkSince, holdSamples, retentionDays) = (source.checkSince, source.holdSamples, source.retentionDays);
    }

    public BatteryHistory(HistorySnapshot? snapshot, DateTimeOffset now, int days = DefaultDays, TimeProvider? clock = null)
    {
        if (!SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        this.clock = clock;
        retentionDays = days;
        lastTick = clock?.GetTimestamp() ?? 0;
        long end = now.ToUnixTimeSeconds();
        long cutoff = end - days * Day;
        visibleThrough = lastWall = end;
        visibleFrom = cutoff;
        if (snapshot == null) return;
        Validate(snapshot);
        // After a power loss Windows may start ahead of UTC and correct itself
        // shortly afterwards. Hide out-of-window points immediately but defer
        // *any* age-based deletion, even if just one part looks a minute too old.
        if (clock != null && snapshot.Series.Count > 0)
        {
            holdSamples = snapshot.Series.Values.All(points => points.Length == 0 || points[^1].Second < cutoff);
            checkSince = lastTick;
        }
        foreach (var (key, points) in snapshot.Series)
        {
            // Points ahead of UTC after a rollback stay in the archive, never in a query.
            var kept = points.Where(p => checkSince != null || p.Second >= cutoff).ToList();
            prunedOnLoad |= kept.Count != points.Length;
            // Older imports may not mark every break. Keep exports, inspections
            // and the chart consistent even if the next point lacks its gap flag.
            for (int i = 1; i < kept.Count; i++)
                if (!kept[i].BreakBefore && !Connected(kept[i - 1], kept[i]))
                {
                    kept[i] = kept[i] with { BreakBefore = true };
                    prunedOnLoad = true;
                }
            if (kept.Count > 0) history.Add(key, kept);
        }
        foreach (var owner in snapshot.Owners ?? [])
            if (history.ContainsKey(owner.Series)) owners[owner.Series] = owner.Channel;
    }

    internal static void Validate(HistorySnapshot snapshot)
    {
        if (snapshot.Series is null || snapshot.Series.Count > MaxSeries ||
            snapshot.Owners is { Length: > MaxSeries }) throw new InvalidDataException();
        HashSet<string> indexed = [];
        foreach (var owner in snapshot.Owners ?? [])
            if (owner is not { Series: { Length: 32 }, Channel: { Length: 32 } } ||
                !snapshot.Series.ContainsKey(owner.Series) || !owner.Channel.All(char.IsAsciiHexDigit) ||
                !indexed.Add(owner.Series)) throw new InvalidDataException();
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

    private static string OwnerKey(string channel) => Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes($"PeriDock/history/channel/v1/{channel}")))[..32];

    public HistorySnapshot Snapshot() => new(history.ToDictionary(x => x.Key, x => x.Value.ToArray()),
        owners.Select(p => new HistoryOwner(p.Key, p.Value)).ToArray());

    // Rebuild only exact matches from the existing settings. Never infer a part from
    // another device's name, mode or array index, even for identically named models.
    public void RestoreParts(Preferences settings)
    {
        if (history.Count == 0) return;
        foreach (var (channel, samples) in settings.Last)
        {
            foreach (var recorded in samples)
            {
                if (recorded.Value is not { Source: not Origin.Windows, IsValid: true } value) continue;
                var key = Key(channel, value.Part);
                if (history.ContainsKey(key))
                    components[key] = (channel, new(value.Part, value.Position));
            }
        }
    }

    public bool HasRecordedParts(string channel) => components.Values.Any(record => record.Channel == channel);

    public IReadOnlyList<RecordedPart> RecordedParts(string channel) =>
        components.Values.Where(record => record.Channel == channel).Select(record => record.Part)
            .OrderBy(part => part.Position).ThenBy(part => part.Key, StringComparer.Ordinal).ToArray();

    private bool RemoveSeries(string key)
    {
        owners.Remove(key);
        components.Remove(key);
        continuous.Remove(key);
        return history.Remove(key);
    }

    // A logical device can include disconnected transports. New archives retain a
    // pseudonymous channel index. Older archives are matched by known part keys.
    public int ClearDevice(DeviceCard card, Preferences settings, DateTimeOffset now)
    {
        var channels = card.Channels.Select(x => x.Device.Id)
            .Concat(settings.Groups.Where(x => x.Value == card.Id).Select(x => x.Key))
            .Distinct(StringComparer.Ordinal).ToArray();
        var keys = new HashSet<string>();
        foreach (var channel in channels)
        {
            var owner = OwnerKey(channel);
            foreach (var pair in owners)
                if (pair.Value == owner) keys.Add(pair.Key);
            foreach (var pair in components)
                if (pair.Value.Channel == channel) keys.Add(pair.Key);
            var known = card.Channels.Where(x => x.Device.Id == channel).SelectMany(x => x.Last)
                .Concat(settings.Last.GetValueOrDefault(channel) ?? []).Select(x => x.Value.Part)
                .Concat([Cell.Main, "left", "right", "case"]);
            foreach (var part in known) keys.Add(Key(channel, part));
            cleared[channel] = now;
        }
        int count = 0;
        foreach (var key in keys)
            if (RemoveSeries(key)) count++;
        return count;
    }

    public IReadOnlyList<HistoryPoint> For(string channel, string part, DateTimeOffset since, DateTimeOffset? until = null)
    {
        if (!history.TryGetValue(Key(channel, part), out var series)) return [];
        long start = Math.Max(visibleFrom, since.ToUnixTimeSeconds());
        long end = Math.Min(visibleThrough, until?.ToUnixTimeSeconds() ?? long.MaxValue);
        if (series.Count == 0 || start > end || end < series[0].Second || start > series[^1].Second) return [];
        // Series are strictly ordered on load and append. Bound both ends before
        // allocating the immutable-in-time snapshot for a chart or export.
        int first = start <= series[0].Second ? 0 : LowerBound(series, start);
        int stop = end >= series[^1].Second ? series.Count : LowerBound(series, end + 1);
        if (first >= stop) return [];
        var result = new HistoryPoint[stop - first];
        series.CopyTo(first, result, 0, result.Length);
        return result;
    }

    private static int LowerBound(List<HistoryPoint> series, long second)
    {
        int lo = 0, hi = series.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (series[mid].Second < second) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private bool ProtectArchive(long end)
    {
        if (clock == null) return false;
        long tick = clock.GetTimestamp();
        double drift = end - lastWall - clock.GetElapsedTime(lastTick, tick).TotalSeconds;
        (lastWall, lastTick) = (end, tick);
        if (history.Count > 0 && Math.Abs(drift) > Bucket)
        {
            continuous.Clear();
            checkSince = tick;
            holdSamples = drift > 0 && history.Values.All(points => end - points[^1].Second > Bucket);
        }
        if (history.Count > 0 && checkSince is { } start &&
            clock.GetElapsedTime(start, tick) < TimeSpan.FromMinutes(2)) return true;
        holdSamples = false;
        checkSince = null;
        return false;
    }

    public bool Observe(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, int days = DefaultDays)
    {
        if (!SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        long end = now.ToUnixTimeSeconds();
        long cutoff = end - days * Day;
        (visibleFrom, visibleThrough) = (cutoff, end);
        bool protect = ProtectArchive(end) && days >= retentionDays;
        retentionDays = days;
        // Persist startup pruning on the next background write, even with all devices offline.
        bool changed = prunedOnLoad;
        prunedOnLoad = false;
        if (!protect)
        {
            foreach (var (key, series) in history.ToArray())
            {
                // Most renders only need the two boundaries of each ordered series.
                if (series[0].Second >= cutoff) continue;
                changed |= series.RemoveAll(p => p.Second < cutoff) != 0;
                if (series.Count == 0) RemoveSeries(key);
            }
        }
        if (Paused || holdSamples) return changed;
        var current = new Dictionary<string, long>();
        foreach (var channel in cards.SelectMany(c => c.Channels))
        {
            if (!channel.CanUseReadings || channel.Device.FixedReceiverRoles) continue;
            var channelId = channel.Device.Id;
            var after = cleared.GetValueOrDefault(channelId);
            foreach (var sample in channel.Current)
            {
                var cell = sample.Value;
                // A later power notification overlays the gauge for display.
                // Do not backdate the new phase to the older percentage.
                if (sample.PowerObservedAt.HasValue)
                {
                    var measured = channel.Last.FirstOrDefault(c => c.Value.Part == cell.Part &&
                        c.EvidenceAt == sample.EvidenceAt && c.Value.SampledAt == cell.SampledAt);
                    if (measured == null) continue;
                    cell = measured.Value;
                }
                if (sample.EvidenceAt is not { } evidence || evidence > now || cell.ReadAt > now ||
                    cell.SampledAt is not { } at || cell.Percent is not int level || at > now || at <= recordAfter || at <= after ||
                    at.ToUnixTimeSeconds() < cutoff || cell.Source == Origin.Windows || !cell.IsValid) continue;
                long second = at.ToUnixTimeSeconds();
                var key = Key(channelId, cell.Part);
                if (!history.TryGetValue(key, out var list))
                {
                    if (history.Count >= MaxSeries)
                    {
                        if (protect) continue;
                        var oldest = history.Keys.Where(x => history[x][^1].Second <= end &&
                            !current.ContainsKey(x) && !continuous.ContainsKey(x))
                            .MinBy(x => history[x][^1].Second);
                        if (oldest is null) continue;
                        RemoveSeries(oldest);
                    }
                    history.Add(key, list = []);
                }
                // After a clock correction a preserved future tail must not block
                // new readings for hours. Fill only vacant, ordered buckets before
                // that tail. Never overwrite an old bucket or join across the jump.
                bool hasFuture = list.Count != 0 && list[^1].Second > end;
                int index = hasFuture ? LowerBound(list, end + 1) : list.Count;
                if (hasFuture && (second / Bucket >= list[index].Second / Bucket ||
                    index > 0 && second / Bucket <= list[index - 1].Second / Bucket)) continue;
                // Do not evict a protected point or write an unloadable archive
                // at the absolute 30-day limit. Try the next sample after grace.
                if (list.Count >= MaxPointsPerSeries && (hasFuture || second / Bucket > list[^1].Second / Bucket)) continue;
                if (!owners.ContainsKey(key))
                {
                    owners.Add(key, OwnerKey(channelId));
                    changed = true;
                }
                current[key] = sample.HistoryRun;
                if (index == 0 || second >= list[index - 1].Second)
                    components[key] = (channelId, new(cell.Part, cell.Position));
                var phase = StateOf(cell);
                var point = new HistoryPoint(second, (byte)level, phase, cell.Source, false);
                if (index > 0)
                {
                    var previous = list[index - 1];
                    bool continuing = continuous.TryGetValue(key, out var run);
                    bool interrupted = continuing && run != sample.HistoryRun;
                    if (second < previous.Second || second == previous.Second && !interrupted) continue;
                    bool gap = !continuing || interrupted || second - previous.Second > MaxGap ||
                        previous.Source != cell.Source || phase != previous.Phase ||
                        phase == Phase.Discharging && sample.LastDischargeBreak is { } stopped &&
                        stopped <= at && stopped.ToUnixTimeSeconds() >= previous.Second;
                    if (second / Bucket == previous.Second / Bucket)
                    {
                        if (!gap && previous.Percent == level) continue;
                        list.RemoveAt(--index);
                        gap |= previous.BreakBefore;
                    }
                    point = point with { BreakBefore = gap };
                }
                if (hasFuture)
                {
                    list[index] = list[index] with { BreakBefore = true };
                    list.Insert(index, point);
                }
                else list.Add(point);
                changed = true;
            }
        }
        continuous = current;
        return changed;
    }

    public static Phase StateOf(Cell cell) => StateOf(cell.Charge, cell.Power);

    // A status without a percentage must break a discharge estimate under
    // exactly the same conditions as a measurement with those power flags.
    internal static Phase StateOf(ChargeState charge, PowerSource power) => (charge, power) switch
    {
        (ChargeState.Charging, _) => Phase.Charging,
        (ChargeState.Full, _) => Phase.Full,
        (_, PowerSource.External) => Phase.External,
        (ChargeState.Discharging, _) or (ChargeState.NotCharging, PowerSource.Battery) => Phase.Discharging,
        _ => Phase.Unknown
    };

    public static TimeSpan? Estimate(IReadOnlyList<HistoryPoint> points, Cell? current, DateTimeOffset now) =>
        Analyze(points, current, now).Remaining;

    // Only the uninterrupted tail of a measured discharge can support a rate or
    // estimate. Single measurements, changes of source and clock jumps stop it.
    public static HistoryAnalysis Analyze(IReadOnlyList<HistoryPoint> points, Cell? current, DateTimeOffset now)
    {
        DateTimeOffset? charged = null;
        for (int i = points.Count - 1; i >= 0; i--)
            if (points[i] is { Phase: Phase.Charging } sample && sample.Second <= now.ToUnixTimeSeconds())
            {
                charged = DateTimeOffset.FromUnixTimeSeconds(sample.Second);
                break;
            }
        TimeSpan span = TimeSpan.Zero;
        HistoryAnalysis Result(EstimateStatus reason, double? rate = null, TimeSpan? remaining = null) =>
            new(reason, charged, span, rate, remaining);

        if (points.Count == 0) return Result(EstimateStatus.Empty);
        if (current?.Percent is not > 0 || current.SampledAt is not { } time ||
            time > now || now - time > TimeSpan.FromMinutes(35) || current.Source == Origin.Windows ||
            !current.IsValid || current.ReadAt > now) return Result(EstimateStatus.NoReading);
        if (StateOf(current) != Phase.Discharging) return Result(EstimateStatus.NotDischarging);
        var last = points[^1];
        if (last.Phase != Phase.Discharging || last.Source != current.Source || last.Percent != current.Percent ||
            last.Second > time.ToUnixTimeSeconds() || time.ToUnixTimeSeconds() - last.Second >= Bucket)
            return Result(EstimateStatus.Mismatch);
        int start = points.Count - 1, falls = 0, smallestFall = 101, largestFall = 0;
        while (start > 0)
        {
            var right = points[start];
            var left = points[start - 1];
            if (!Connected(left, right) || left.Percent < right.Percent || last.Second - left.Second > Day) break;
            if (left.Percent > right.Percent)
            {
                int change = left.Percent - right.Percent;
                smallestFall = Math.Min(smallestFall, change);
                largestFall = Math.Max(largestFall, change);
                falls++;
            }
            start--;
        }
        var first = points[start];
        long elapsed = last.Second - first.Second;
        int drop = first.Percent - last.Percent;
        span = TimeSpan.FromSeconds(elapsed);
        if (points.Count - start < 6) return Result(EstimateStatus.FewSamples);
        if (elapsed < 2 * 3600) return Result(EstimateStatus.ShortPeriod);
        if (falls < 3 || drop < 5) return Result(EstimateStatus.SmallDrop);
        // This describes the observed range only. A series of large jumps
        // can reflect a sparse sample cadence as well as a coarse gauge.
        // Neither case justifies a precise forecast or a claimed device step.
        if (smallestFall >= 5)
            return Result(EstimateStatus.Coarse) with { MinimumFall = smallestFall, Drops = falls };
        if (largestFall >= 10 && 2 * largestFall >= drop)
            return Result(EstimateStatus.Unsteady) with { Drops = falls };
        double rate = 3600d * drop / elapsed;
        double seconds = (double)elapsed * last.Percent / drop;
        return seconds > 30 * Day ? Result(EstimateStatus.TooLong, rate)
            : Result(EstimateStatus.Available, rate, TimeSpan.FromSeconds(seconds)) with { Drops = falls, MinimumFall = smallestFall };
    }
}

public enum EstimateStatus { Empty, NoReading, NotDischarging, Mismatch, FewSamples, ShortPeriod, SmallDrop, TooLong, Available, SparseRange, Coarse, Unsteady }

public readonly record struct HistoryAnalysis(EstimateStatus Status, DateTimeOffset? LastCharging,
    TimeSpan ContinuousDischarge, double? PointsPerHour, TimeSpan? Remaining)
{
    public int Drops { get; init; }
    public int MinimumFall { get; init; }
}
