using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record HistoryPartChoice(string Key, string Label);

public sealed record Trend(string Part, bool MultipleParts, bool Week, long Start, long End,
    IReadOnlyList<HistoryPoint> Points, string Caption, BatteryPosition Position = BatteryPosition.Unspecified,
    DeviceKind Kind = DeviceKind.Other)
{
    public int Days { get; init; } = Week ? 7 : 1;
    private string Duration => Days == 1 ? "24 小时" : $"{Days} 天";
    public string RangeLabel => $"近 {Duration}";
    public string StartLabel => $"{Duration}前";
    public string PartLabel => DeviceRow.PartName(Part, Position, Kind);
    internal string? ChannelId { get; init; }
    internal IReadOnlyList<HistoryPartChoice> Choices { get; init; } = [];
    public bool ShowSingleLabel => !MultipleParts && Kind == DeviceKind.Headset &&
        Position is BatteryPosition.Left or BatteryPosition.Right or BatteryPosition.Case;
    public bool HasSamples => Points.Count != 0;
    public int? CurrentPercent { get; init; }
    public bool IsLow { get; init; }
    public bool IsCritical { get; init; }
    public string CurrentLabel => CurrentPercent is int value ? $"{value}%" : "—";
    public string MinimumLabel => HasSamples ? $"{Points.Min(p => p.Percent)}%" : "—";
    public string MaximumLabel => HasSamples ? $"{Points.Max(p => p.Percent)}%" : "—";
    public string ChangeLabel => Points.Count < 2 ? "—" : $"{Points[^1].Percent - Points[0].Percent:+0;-0;0} 点";
    public string CountLabel => $"{Points.Count} 条记录";
    public LinkKind Connection { get; init; }
    public HistoryAnalysis Analysis { get; init; }
    public string RateLabel => Analysis.PointsPerHour is double rate ? $"平均每小时下降 {rate:0.##} 个百分点" : "";
    public string SpanLabel => Analysis.ContinuousDischarge switch
    {
        { TotalMinutes: < 1 } => "",
        { TotalHours: < 1 } span => $"连续放电记录 {span.Minutes} 分钟",
        { Minutes: 0 } span => $"连续放电记录 {(int)span.TotalHours} 小时",
        var span => $"连续放电记录 {(int)span.TotalHours} 小时 {span.Minutes} 分钟"
    };
    public string ChargingLabel => Analysis.LastCharging is { } charged ?
        $"上次记录到充电  {charged.ToLocalTime():MM/dd HH:mm}" : "所选时段内未记录到充电";
    public string Statistics
    {
        get
        {
            string discharge = string.Join("  ·  ", new[] { RateLabel, SpanLabel }.Where(x => x.Length != 0));
            return discharge.Length == 0 ? ChargingLabel : $"{discharge}\n{ChargingLabel}";
        }
    }

    public static Trend Create(BatteryHistory history, DeviceRow row, DateTimeOffset now, int days = 1,
        string? preferredPart = null)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var active = row.Card.Active;
        // Position comes from the device. Only presentation order is changed here.
        var parts = active.Last.Where(c => c.Value.Source != Origin.Windows)
            .OrderBy(c => c.Value.Position switch
            {
                BatteryPosition.Left => 0, BatteryPosition.Right => 1, BatteryPosition.Case => 2, _ => 3
            })
            .ThenBy(c => c.Value.Part, StringComparer.Ordinal)
            .Select(c => new HistoryPartChoice(c.Value.Part,
                DeviceRow.PartName(c.Value.Part, c.Value.Position, active.Device.Kind))).ToArray();
        var currentPart = row.Card.ConfirmedBattery?.Part;
        var part = parts.FirstOrDefault(c => c.Key == preferredPart)?.Key ??
            parts.FirstOrDefault(c => c.Key == currentPart)?.Key ?? parts.FirstOrDefault()?.Key ?? Cell.Main;
        var start = now.AddDays(-days);
        var points = history.For(active.Device.Id, part, start);
        // Current is a live measurement for this part. Never substitute the last historical point.
        var current = row.Online && active.Error == Failure.None && !active.BusReleased
            ? active.Current.FirstOrDefault(x => x.Value.Part == part && x.EvidenceAt <= now &&
                x.Value is { IsValid: true, Percent: not null, Source: not Origin.Windows } &&
                x.Value.SampledAt <= now && x.Value.ReadAt <= now)?.Value : null;
        var analysis = BatteryHistory.Analyze(points, history.CanAnalyze(active.Device.Id, current?.SampledAt) ? current : null, now);
        string caption = history.Paused ? "已暂停记录。恢复后从新的实测读数开始。" : Describe(analysis, current);
        var position = active.Last.FirstOrDefault(x => x.Value.Part == part)?.Value.Position ?? BatteryPosition.Unspecified;
        return new(part, parts.Length > 1, days == 7, start.ToUnixTimeSeconds(), now.ToUnixTimeSeconds(), points, caption,
            position, active.Device.Kind)
        { Days = days, CurrentPercent = current?.Percent, Connection = active.Device.Link, Analysis = analysis,
            ChannelId = active.Device.Id, Choices = parts,
            IsLow = current?.Percent <= row.Card.Options.Low, IsCritical = current?.Percent <= row.Card.Options.Critical };
    }

    private static string Describe(HistoryAnalysis analysis, Cell? current)
    {
        if (analysis.Status == EstimateStatus.Empty) return "这段时间还没有实测百分比。系统缓存不会记入曲线。";
        if (current == null) return "暂无当前实测电量，无法估算续航。";
        switch (BatteryHistory.StateOf(current))
        {
            case Phase.Charging: return "正在充电，暂不估算续航。";
            case Phase.Full: return "电池已充满，暂不估算续航。";
            case Phase.External: return "正在使用外接电源，暂不估算续航。";
            case Phase.Unknown: return "设备未确认放电状态，暂不估算续航。";
        }
        if (analysis.Remaining is not { } remaining)
            return analysis.Status switch
            {
                EstimateStatus.FewSamples => "需在一次连续放电中记录至少 6 个采样点。",
                EstimateStatus.ShortPeriod => "连续放电不足 2 小时，暂不估算续航。",
                EstimateStatus.SmallDrop => "需观测到至少 3 次下降，累计下降 5 个百分点。",
                EstimateStatus.TooLong => "推算结果超过 30 天，暂不显示。",
                EstimateStatus.Mismatch => "当前读数与曲线不连续，等待新的放电记录。",
                _ => "缺少近期有效的放电读数，暂不估算续航。"
            };
        string duration = remaining.TotalHours switch
        {
            < 1 => $"{Math.Max(1, Math.Round(remaining.TotalMinutes))} 分钟",
            >= 48 => $"{remaining.TotalDays:0.#} 天",
            _ => $"{remaining.TotalHours:0.#} 小时"
        };
        return $"按近期放电速度，预计还能使用约 {duration}。";
    }
}
