using PeriDock.Core;

namespace PeriDock.Application;

// Selection keys are view-local. A protocol's opaque service key must never be
// treated as a cross-transport component ID or included in a CSV.
public sealed record HistoryComponent(string Key, string Part, BatteryPosition Position, LinkKind? SeparateLink);

public sealed record DeviceHistory(HistoryComponent Selected, IReadOnlyList<HistoryComponent> Choices,
    string? ActivePart, long ActiveSpanSeconds, IReadOnlyList<HistoryPoint> Points, IReadOnlyList<LinkKind> Links, int Conflicts);

public sealed partial class BatteryHistory
{
    // Resolve the current membership at read time. No new archive, ownership
    // transfer, resampling or dependency on the settings owner's channel ID.
    public DeviceHistory ForDevice(DeviceCard card, DateTimeOffset since, DateTimeOffset until,
        string? preferredPart = null)
    {
        var sources = DeviceParts(card);
        var choices = sources.Select(s => s.Component).DistinctBy(c => c.Key)
            .OrderBy(c => c.Position switch
            {
                BatteryPosition.Left => 0, BatteryPosition.Right => 1, BatteryPosition.Case => 2,
                BatteryPosition.Main => 3, _ => 4
            }).ThenBy(c => c.Key, StringComparer.Ordinal).ToArray();
        var selected = choices.FirstOrDefault(c => c.Key == preferredPart) ??
            sources.FirstOrDefault(s => s.Active && s.Part == preferredPart)?.Component ??
            sources.FirstOrDefault(s => s.Active && s.Part == card.ConfirmedBattery?.Part)?.Component ??
            choices.FirstOrDefault() ?? new HistoryComponent(Cell.Main, Cell.Main, BatteryPosition.Main, null);
        var cursors = new List<HistoryCursor>();
        string? activePart = null;
        long activeSpan = 0;
        foreach (var source in sources)
        {
            if (source.Component.Key != selected.Key) continue;
            if (source.Active) activePart = source.Part;
            var points = For(source.Channel, source.Part, since, until);
            if (source.Active && points.Count > 1) activeSpan = points[^1].Second - points[0].Second;
            if (points.Count != 0) cursors.Add(new(source.Link, points));
        }
        var result = MergeSamples(cursors);
        return new(selected, choices, activePart, activeSpan, result.Points, result.Links, result.Conflicts);
    }

    private sealed record PartSource(string Channel, LinkKind Link, string Part, bool Active, HistoryComponent Component);

    private List<PartSource> DeviceParts(DeviceCard card)
    {
        var sources = new List<PartSource>();
        var channels = card.Channels.Select(c => (c.Device.Id, c.Device.Link, c.Device.Kind))
            .Concat(card.BoundConnections.Select(c => (c.Id, c.Link, c.Kind)))
            .DistinctBy(c => c.Id).OrderBy(c => c.Id, StringComparer.Ordinal).ToArray();
        // A manually reviewed mixed-kind group must not become one battery
        // simply because its currently active USB endpoint has no classification.
        bool differentKind = channels.Where(c => c.Kind is not (DeviceKind.Other or DeviceKind.Receiver))
            .Select(c => c.Kind).Distinct().Skip(1).Any();
        foreach (var (channel, link, _) in channels)
        {
            bool active = channel == card.Device.Id;
            var parts = RecordedParts(channel);
            if (active)
            {
                // A new mode can have a measurement before the first history write.
                // Never infer a meter from Windows' cached battery property.
                parts = card.Active.Current.Concat(card.Active.Last)
                    .Where(c => c.Value is { IsValid: true, Source: not Origin.Windows, Percent: not null })
                    .Select(c => new RecordedPart(c.Value.Part, c.Value.Position))
                    .Concat(parts).DistinctBy(p => p.Key).ToArray();
            }
            foreach (var part in parts)
            {
                var position = PositionOf(part);
                // Two services with the same position on one transport are
                // ambiguous. Keep each separately inspectable, even if another
                // device uses an identical GATT handle.
                bool isolate = differentKind || position == BatteryPosition.Unspecified ||
                    parts.Any(other => other.Key != part.Key && PositionOf(other) == position);
                string key = isolate ? "part-" + Key(channel, part.Key) : position switch
                {
                    BatteryPosition.Left => "left", BatteryPosition.Right => "right",
                    BatteryPosition.Case => "case", _ => Cell.Main
                };
                sources.Add(new(channel, link, part.Key, active, new(key, part.Key, position, isolate ? link : null)));
            }
        }
        return sources;
    }

    private static BatteryPosition PositionOf(RecordedPart part) =>
        part.Position != BatteryPosition.Unspecified ? part.Position : part.Key switch
        {
            Cell.Main => BatteryPosition.Main, "left" => BatteryPosition.Left, "right" => BatteryPosition.Right,
            "case" => BatteryPosition.Case, _ => BatteryPosition.Unspecified
        };

    private sealed class HistoryCursor(LinkKind link, IReadOnlyList<HistoryPoint> points)
    {
        public LinkKind Link { get; } = link;
        public IReadOnlyList<HistoryPoint> Points { get; } = points;
        public int Index { get; set; }
        public long Next => Index < Points.Count ? Points[Index].Second : long.MaxValue;
    }

    // Independent reads can finish a second or two apart. Collapse only a
    // short, anchored window, never the whole 10-minute storage bucket.
    private const int SimultaneousSeconds = 2;

    private static (IReadOnlyList<HistoryPoint> Points, IReadOnlyList<LinkKind> Links, int Conflicts)
        MergeSamples(List<HistoryCursor> sources)
    {
        if (sources.Count == 0) return ([], [], 0);
        if (sources.Count == 1)
        {
            var single = sources[0];
            var modes = new LinkKind[single.Points.Count];
            Array.Fill(modes, single.Link);
            return (single.Points, modes, 0);
        }
        int capacity = sources.Sum(s => s.Points.Count);
        var points = new List<HistoryPoint>(capacity);
        var links = new List<LinkKind>(capacity);
        HistoryCursor? previous = null;
        int conflicts = 0;
        bool gap = false;
        while (true)
        {
            long first = long.MaxValue;
            foreach (var cursor in sources) first = Math.Min(first, cursor.Next);
            if (first == long.MaxValue) break;
            long stop = first + SimultaneousSeconds;
            // A single source may have points either side of a bucket edge.
            // Never consume past its next sample or reorder the output.
            foreach (var cursor in sources)
                if (cursor.Next <= stop && cursor.Index + 1 < cursor.Points.Count)
                    stop = Math.Min(stop, cursor.Points[cursor.Index + 1].Second - 1);
            HistoryCursor? winner = null;
            HistoryPoint chosen = default;
            bool conflict = false;
            foreach (var cursor in sources)
            {
                if (cursor.Next > stop) continue;
                var point = cursor.Points[cursor.Index++];
                // Direct reports have finer resolution than nearby broadcasts.
                if (winner == null || chosen.Source == Origin.BluetoothAdvert && point.Source != Origin.BluetoothAdvert)
                {
                    (chosen, winner, conflict) = (point, cursor, false);
                    continue;
                }
                if (point.Source == Origin.BluetoothAdvert && chosen.Source != Origin.BluetoothAdvert) continue;
                if (chosen.Percent != point.Percent ||
                    chosen.Phase != Phase.Unknown && point.Phase != Phase.Unknown && chosen.Phase != point.Phase)
                    conflict = true;
                // Stable ordering independent of which mode is active today.
                if (chosen.Phase == Phase.Unknown && point.Phase != Phase.Unknown ||
                    chosen.Phase == point.Phase && (cursor == previous || winner != previous && point.Second > chosen.Second))
                    (chosen, winner) = (point, cursor);
            }
            if (conflict)
            {
                conflicts++;
                gap = true;
                continue;
            }
            if (gap || previous != null && (winner != previous || !Connected(points[^1], chosen)))
                chosen = chosen with { BreakBefore = true };
            points.Add(chosen);
            links.Add(winner!.Link);
            previous = winner;
            gap = false;
        }
        return (points, links, conflicts);
    }
}
