using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record Trend(string Part, bool MultipleParts, bool Week, long Start, long End,
    IReadOnlyList<HistoryPoint> Points, string Caption, BatteryPosition Position = BatteryPosition.Unspecified,
    DeviceKind Kind = DeviceKind.Other)
{
    public string RangeLabel => Week ? "近 7 天" : "近 24 小时";
    public string StartLabel => Week ? "7 天前" : "24 小时前";
    public string PartLabel => DeviceRow.PartName(Part, Position, Kind) + (MultipleParts ? "  ›" : "");
    public bool HasSamples => Points.Count != 0;

    public static Trend Create(BatteryHistory history, DeviceRow row, DateTimeOffset now, int partIndex, bool week)
    {
        var active = row.Card.Active;
        var parts = active.Last.Select(c => c.Value.Part).Order(StringComparer.Ordinal).ToArray();
        var part = parts.Length == 0 ? Cell.Main : parts[partIndex % parts.Length];
        var start = now.AddDays(week ? -7 : -1);
        var points = history.For(active.Device.Id, part, start);
        var current = active.Current.FirstOrDefault(x => x.Value.Part == part)?.Value;
        var remaining = BatteryHistory.Estimate(points, current, now);
        var caption = remaining is { } value
            ? $"按近期放电速度，预计还能使用约 {Math.Max(0.1, value.TotalHours):0.#} 小时"
            : points.Count == 0 ? "还没有实测百分比。系统缓存不记入曲线。" :
                "缺少连续放电样本，暂不估算续航。";
        var position = active.Last.FirstOrDefault(x => x.Value.Part == part)?.Value.Position ?? BatteryPosition.Unspecified;
        return new(part, parts.Length > 1, week, start.ToUnixTimeSeconds(), now.ToUnixTimeSeconds(), points, caption,
            position, active.Device.Kind);
    }
}
