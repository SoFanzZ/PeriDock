using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record Trend(string Part, bool MultipleParts, bool Week, long Start, long End,
    IReadOnlyList<HistoryPoint> Points, string Caption, BatteryPosition Position = BatteryPosition.Unspecified,
    DeviceKind Kind = DeviceKind.Other)
{
    public int Days { get; init; } = Week ? 7 : 1;
    private string Duration => Days == 1 ? "24 小时" : $"{Days} 天";
    public string RangeLabel => $"近 {Duration}";
    public string StartLabel => $"{Duration}前";
    public string PartLabel => DeviceRow.PartName(Part, Position, Kind) + (MultipleParts ? "  ›" : "");
    public bool HasSamples => Points.Count != 0;
    public int? CurrentPercent { get; init; }
    public string CurrentLabel => CurrentPercent is int value ? $"{value}%" : "—";
    public string MinimumLabel => HasSamples ? $"{Points.Min(p => p.Percent)}%" : "—";
    public string MaximumLabel => HasSamples ? $"{Points.Max(p => p.Percent)}%" : "—";
    public string ChangeLabel => Points.Count < 2 ? "—" : $"{Points[^1].Percent - Points[0].Percent:+0;-0;0} 点";
    public string CountLabel => $"{Points.Count} 条记录";

    public static Trend Create(BatteryHistory history, DeviceRow row, DateTimeOffset now, int partIndex, bool week) =>
        Create(history, row, now, partIndex, week ? 7 : 1);

    public static Trend Create(BatteryHistory history, DeviceRow row, DateTimeOffset now, int partIndex, int days)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var active = row.Card.Active;
        var parts = active.Last.Select(c => c.Value.Part).Order(StringComparer.Ordinal).ToArray();
        var part = parts.Length == 0 ? Cell.Main : parts[partIndex % parts.Length];
        var start = now.AddDays(-days);
        var points = history.For(active.Device.Id, part, start);
        // Current is a live measurement for this part. Never substitute the last historical point.
        var current = row.Online && active.Error == Failure.None && !active.BusReleased
            ? active.Current.FirstOrDefault(x => x.Value.Part == part && x.EvidenceAt <= now &&
                x.Value is { IsValid: true, Percent: not null, Source: not Origin.Windows } &&
                x.Value.SampledAt <= now && x.Value.ReadAt <= now)?.Value : null;
        string caption = Describe(points, current, now);
        var position = active.Last.FirstOrDefault(x => x.Value.Part == part)?.Value.Position ?? BatteryPosition.Unspecified;
        return new(part, parts.Length > 1, days == 7, start.ToUnixTimeSeconds(), now.ToUnixTimeSeconds(), points, caption,
            position, active.Device.Kind) { Days = days, CurrentPercent = current?.Percent };
    }

    private static string Describe(IReadOnlyList<HistoryPoint> points, Cell? current, DateTimeOffset now)
    {
        if (points.Count == 0) return "这段时间还没有实测百分比。系统缓存不会记入曲线。";
        if (current == null) return "暂无当前实测电量，无法估算续航。";
        switch (BatteryHistory.StateOf(current))
        {
            case Phase.Charging: return "正在充电，暂不估算续航。";
            case Phase.Full: return "电池已充满，暂不估算续航。";
            case Phase.External: return "正在使用外接电源，暂不估算续航。";
            case Phase.Unknown: return "设备未确认放电状态，暂不估算续航。";
        }
        if (BatteryHistory.Estimate(points, current, now) is not { } remaining)
            return "连续放电记录不足，暂不估算续航。";
        string duration = remaining.TotalHours switch
        {
            < 1 => $"{Math.Max(1, Math.Round(remaining.TotalMinutes))} 分钟",
            >= 48 => $"{remaining.TotalDays:0.#} 天",
            _ => $"{remaining.TotalHours:0.#} 小时"
        };
        return $"按近期放电速度，预计还能使用约 {duration}。";
    }
}
