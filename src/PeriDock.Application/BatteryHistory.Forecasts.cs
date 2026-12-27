namespace PeriDock.Application;

public sealed partial class BatteryHistory
{
    // History is stored per channel and part. Sum no time or change between
    // runs. Only corroborate an already qualified, live five-point decline.
    private static ForecastRange? CoarseForecast(IReadOnlyList<HistoryPoint> points, int start, long cutoff,
        bool betweenDrops, out int runs)
    {
        var last = points[^1];
        var first = points[start];
        double slow = (first.Percent - last.Percent) / (double)(last.Second - first.Second);
        double fast = slow;
        runs = 1;
        long sinceDrop = 0;
        if (betweenDrops && !IntervalRates(points, start, points.Count - 1, out slow, out fast, out sinceDrop)) return null;
        // A truncated tail of one long discharge cannot corroborate itself.
        while (start > 0 && points[start - 1].Second >= cutoff && Connected(points[start - 1], points[start]))
            start--;
        int end = start - 1;
        while (end >= 0 && runs < 6)
        {
            var tail = points[end];
            if (tail.Second < cutoff || tail.Second >= points[end + 1].Second || tail.Source != last.Source) break;
            if (tail.Phase != Phase.Discharging)
            {
                end--;
                continue;
            }
            bool consistent = tail.Percent % 5 == 0;
            int head = end;
            while (head > 0 && points[head - 1].Second >= cutoff && Connected(points[head - 1], points[head]))
            {
                if (points[head - 1].Percent - points[head].Percent is not (0 or 5)) consistent = false;
                head--;
            }
            var initial = points[head];
            long seconds = tail.Second - initial.Second;
            int drop = initial.Percent - tail.Percent;
            if (consistent && end - head >= 5 && seconds >= 2 * 3600 && drop >= (betweenDrops ? 10 : 15))
            {
                double low = drop / (double)seconds, high = low;
                if (betweenDrops && !IntervalRates(points, head, end, out low, out high, out _)) return null;
                slow = Math.Min(slow, low);
                fast = Math.Max(fast, high);
                runs++;
                if (fast > 1.5 * slow) return null;
            }
            end = head - 1;
        }
        if (runs < (betweenDrops ? 3 : 2) || !StableCadence(points, first, slow, fast)) return null;
        // Bracket the observed rates with a full reporting step of allowance.
        // This is a rough projection, never a measured or statistical bound.
        double minimum = (last.Percent - 5) / fast - sinceDrop;
        double maximum = Math.Min(100, last.Percent + 5) / slow - sinceDrop;
        return minimum > 0 && maximum <= MaxDays * Day
            ? new(TimeSpan.FromSeconds(minimum), TimeSpan.FromSeconds(maximum)) : null;
    }

    // For slow devices a session may contain only two decreases. Never
    // divide its partial first or last plateau by a whole reporting step.
    private static bool IntervalRates(IReadOnlyList<HistoryPoint> points, int start, int end,
        out double slow, out double fast, out long sinceDrop)
    {
        long? previous = null;
        slow = double.PositiveInfinity;
        fast = 0;
        sinceDrop = 0;
        for (int i = start + 1; i <= end; i++)
        {
            if (points[i].Percent == points[i - 1].Percent) continue;
            if (previous is long at)
            {
                long elapsed = points[i].Second - at;
                if (elapsed < 2 * 3600) return false;
                double rate = 5d / elapsed;
                slow = Math.Min(slow, rate);
                fast = Math.Max(fast, rate);
            }
            previous = points[i].Second;
            sinceDrop = points[end].Second - points[i].Second;
        }
        return fast > 0 && fast <= 1.5 * slow;
    }

    // A long stable session can mask a recent surge in use or a stuck gauge.
    // Compare complete intervals between changes, excluding partial plateaus
    // at either end. Do not infer a rate from an individual jump.
    private static bool StableCadence(IReadOnlyList<HistoryPoint> points, HistoryPoint first, double slow, double fast)
    {
        long latest = 0;
        int drops = 0;
        for (int i = points.Count - 1; i > 0 && points[i].Second > first.Second; i--)
        {
            if (points[i].Percent == points[i - 1].Percent) continue;
            if (++drops == 1)
            {
                latest = points[i].Second;
                if ((points[^1].Second - latest) * slow > 10) return false;
            }
            if (drops == 4)
            {
                double recent = 15d / (latest - points[i].Second);
                return recent <= 1.5 * slow && fast <= 1.5 * recent;
            }
        }
        return true;
    }

    // Charging speed often changes near full. Compare the whole recent
    // charging window to its last two intervals, never to a previous cycle.
    private static ForecastRange? ChargeForecast(IReadOnlyList<HistoryPoint> points, long cutoff)
    {
        var last = points[^1];
        if (last.Percent >= 100) return null;
        int start = points.Count - 1, rises = 0, largest = 0;
        while (start > 0)
        {
            var previous = points[start - 1];
            var next = points[start];
            if (previous.Second < cutoff || last.Second - previous.Second > 90 * 60 || !Connected(previous, next)) break;
            int delta = next.Percent - previous.Percent;
            if (delta < 0 || delta > 20) return null;
            if (delta > 0) rises++;
            largest = Math.Max(delta, largest);
            start--;
        }
        long elapsed = last.Second - points[start].Second;
        int gained = last.Percent - points[start].Percent;
        if (rises < 3 || gained < 10 || elapsed < 30 * 60 || largest * 2 >= gained) return null;
        var recent = points[^3];
        double average = gained / (double)elapsed;
        double rate = (last.Percent - recent.Percent) / (double)(last.Second - recent.Second);
        double slow = Math.Min(average, rate), fast = Math.Max(average, rate);
        if (slow <= 0 || fast > 1.5 * slow) return null;
        // Allow one additional sampling interval for slower top-off. Hide
        // estimates whose long extrapolation or coarse changes dominate.
        int remaining = 100 - last.Percent;
        if (remaining < largest || remaining > 4 * gained) return null;
        double minimum = remaining / fast;
        double maximum = remaining / slow + Math.Min(15 * 60, elapsed / (points.Count - start - 1));
        return maximum <= 6 * 3600
            ? new(TimeSpan.FromSeconds(minimum), TimeSpan.FromSeconds(maximum)) : null;
    }
}
