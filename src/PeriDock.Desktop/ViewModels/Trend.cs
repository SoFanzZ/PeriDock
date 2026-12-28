using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record HistoryPartChoice(string Key, string Label, bool Historical = false);

internal readonly record struct CardEstimate(TimeSpan Minimum, TimeSpan Maximum, bool UntilFull)
{
    internal string Label
    {
        get
        {
            if (Minimum == Maximum) return $"预计可用 {Trend.FormatDuration(Minimum)}";
            // Round outwards. Avoid false precision on coarse gauges and
            // ambiguous units when the two endpoints straddle an hour.
            var (unit, step) = Minimum.TotalHours switch
            {
                < 2 => ("分钟", 5d),
                < 48 => ("小时", 30d),
                _ => ("天", 720d)
            };
            double factor = step == 5 ? 5d : .5d;
            double low = Math.Floor(Minimum.TotalMinutes / step) * factor;
            double high = Math.Ceiling(Maximum.TotalMinutes / step) * factor;
            string duration = low > 0 ? $"{low:0.#}–{high:0.#} {unit}" : $"{high:0.#} {unit}内";
            return UntilFull ? $"预计 {duration}充满" : $"预计可用 {duration}";
        }
    }
}

public sealed record Trend(string Part, bool MultipleParts, bool Week, long Start, long End,
    IReadOnlyList<HistoryPoint> Points, string Caption, BatteryPosition Position = BatteryPosition.Unspecified,
    DeviceKind Kind = DeviceKind.Other)
{
    public int Days { get; init; } = Week ? 7 : 1;
    public const string CombinedKey = "all-connections";
    public bool Combined { get; init; }
    public int LowThreshold { get; init; } = 20;
    public IReadOnlyList<LinkKind> PointLinks { get; init; } = [];
    public LinkKind LinkAt(int index) => Combined && PointLinks.Count == Points.Count ? PointLinks[index] : Connection;
    public bool SwitchAt(int index) => Combined && index > 0 && LinkAt(index) != LinkAt(index - 1);
    private string Duration => Days == 1 ? "24 小时" : $"{Days} 天";
    public string RangeLabel => $"近 {Duration}";
    public string StartLabel => $"{Duration}前";
    public string Heading { get; init; } = "电量历史";
    public string FirstDate => DateAtThird(1);
    public string SecondDate => DateAtThird(2);
    private string DateAtThird(int index) => Days == 1 ? "" :
        DateTimeOffset.FromUnixTimeSeconds(Start + (End - Start) * index / 3).ToLocalTime()
            .ToString("MM/dd", System.Globalization.CultureInfo.InvariantCulture);
    public string Coverage
    {
        get
        {
            if (Days == 1 || !HasSamples) return "";
            if (Points.Count == 1) return "只有一次采样，空白处无记录。";
            long seconds = Points[^1].Second - Points[0].Second;
            if (seconds >= (End - Start) / 2) return "";
            var span = TimeSpan.FromSeconds(seconds);
            string text = span.TotalMinutes < 1 ? "不足 1 分钟" :
                span.TotalHours < 1 ? $"{span.Minutes} 分钟" :
                span.TotalDays < 1 ? $"{span.Hours} 小时" + (span.Minutes == 0 ? "" : $" {span.Minutes} 分钟") :
                $"{span.Days} 天" + (span.Hours == 0 ? "" : $" {span.Hours} 小时");
            return $"首末记录相隔 {text}，空白处无记录。";
        }
    }
    public string PartLabel => Combined ? Choices.FirstOrDefault(choice => choice.Key == Part)?.Label ?? "电池" :
        DeviceRow.PartName(Part, Position, Kind);
    internal string? ChannelId { get; init; }
    internal IReadOnlyList<HistoryPartChoice> Choices { get; init; } = [];
    public bool ShowSingleLabel => !MultipleParts && Kind == DeviceKind.Headset &&
        Position is BatteryPosition.Left or BatteryPosition.Right or BatteryPosition.Case;
    public bool HasSamples => Points.Count != 0;
    public int? CurrentPercent { get; init; }
    public bool IsLow { get; init; }
    public bool IsCritical { get; init; }
    public string CurrentLabel => CurrentPercent is int value ? $"{value}%" : "—";
    public bool Archived { get; init; }
    public string MetricTitle => !Archived ? "当前" : HasSamples ? "末次记录" : "暂无记录";
    public string MetricValue => Archived && HasSamples ? $"{Points[^1].Percent}%" : CurrentLabel;
    public string PlotName => Combined ? "全部连接电量曲线" :
        $"{DeviceRow.LinkName(Connection)}{(Archived ? "历史记录" : "当前连接")}电量曲线";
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
    public string ChargeSummary
    {
        get
        {
            if (Analysis.LastCharging == null || BatteryHistory.LastCharge(Points) is not { } run) return "";
            var start = DateTimeOffset.FromUnixTimeSeconds(run.Start).ToLocalTime();
            var end = DateTimeOffset.FromUnixTimeSeconds(run.End).ToLocalTime();
            var elapsed = end - start;
            string duration = elapsed.TotalMinutes < 1 ? "不足 1 分钟" : elapsed.TotalHours < 1 ?
                $"{elapsed.Minutes} 分钟" : $"{(int)elapsed.TotalHours} 小时" + (elapsed.Minutes == 0 ? "" : $" {elapsed.Minutes} 分钟");
            string through = end.Date == start.Date ? $"{end:HH:mm}" : $"{end:MM/dd HH:mm}";
            return $"最近充电记录  {start:MM/dd HH:mm}–{through}\n观测 {duration}  ·  增加 {run.Gain} 个百分点";
        }
    }
    public string Statistics
    {
        get
        {
            if (Archived && HasSamples && Analysis.LastCharging?.ToUnixTimeSeconds() == Points[^1].Second)
                return "末次采样时正在充电";
            string discharge = string.Join("  ·  ", new[] { RateLabel, SpanLabel }.Where(x => x.Length != 0));
            if (Combined && discharge.Length > 0) discharge = $"{DeviceRow.LinkName(Connection)}  ·  {discharge}";
            if (ChargeSummary.Length != 0) return discharge;
            return discharge.Length == 0 ? ChargingLabel : $"{discharge}\n{ChargingLabel}";
        }
    }

    public static Trend Create(BatteryHistory history, DeviceRow row, DateTimeOffset now, int days = 1,
        string? preferredPart = null) => Create(history, row.Card, now, days, preferredPart);

    // Home always follows the percentage on the card, regardless of the part,
    // archived connection or time range selected in the history viewer.
    internal static CardEstimate? ForCard(BatteryHistory? history, DeviceCard card, DateTimeOffset now)
    {
        if (history == null || !card.Online || card.Active.DisplayReading is not { } sample ||
            !card.Active.IsMeasuredAt(sample, now) || sample.Value.Percent is not > 0 ||
            BatteryHistory.StateOf(sample.Value) is not (Phase.Discharging or Phase.Charging)) return null;
        var analysis = history.AnalyzeDeviceLive(card, sample, now);
        return analysis.Remaining is { } duration ? new(duration, duration, false) : RangeEstimate(analysis);
    }

    private static CardEstimate? RangeEstimate(HistoryAnalysis analysis) =>
        analysis.Range is { } range ? new(range.Minimum, range.Maximum, analysis.Status == EstimateStatus.UntilFull) : null;

    internal static Trend? ForHover(BatteryHistory? history, DeviceCard? card, TaskbarDevice tile, DateTimeOffset now)
    {
        if (history == null || history.Paused || card == null || card.Id != tile.Id ||
            !card.Options.ShowOnTaskbar || card.Options.Hidden || card.Device.Id != tile.HistoryChannel ||
            card.ConfirmedBattery is not { Source: not Origin.Windows, SampledAt: { } at } current ||
            current.Part != tile.HistoryPart || current.Percent != tile.Percent || current.Charge != tile.Charge ||
            (HeadsetLevels.From(card)?.PositionOf(current) ?? BatteryPosition.Unspecified) != tile.Position ||
            at > now || !history.CanAnalyze(card.Device.Id, at)) return null;
        var result = card.CanSplit ? ForDevice(history, card, now, 1, null) : Create(history, card, now, 1, current.Part);
        return result.CurrentPercent == tile.Percent && result.Points.Count >= 2 &&
            (!result.Combined || result.Points[^1].Percent == tile.Percent) &&
            result.Points[^1].Second <= result.End ? result : null;
    }

    internal static Trend ForDevice(BatteryHistory history, DeviceCard card, DateTimeOffset now, int days, string? preferredPart)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var series = history.ForDevice(card, now.AddDays(-days), now, preferredPart);
        var choices = series.Choices.Select(component =>
        {
            var name = DeviceRow.PartName(component.Part, component.Position, card.Device.Kind);
            if (component.SeparateLink is { } link) name += $" · {DeviceRow.LinkName(link)}";
            return new HistoryPartChoice(component.Key, name);
        }).ToArray();
        return Plot(history, card, now, days, choices, series.Selected.Key, series.Selected.Position,
            series.ActivePart, series.Points, series);
    }

    private static Trend Create(BatteryHistory history, DeviceCard card, DateTimeOffset now, int days, string? preferredPart)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var active = card.Active;
        // Position comes from the device. Only presentation order is changed here.
        var available = active.Last.Where(c => c.Value.Source != Origin.Windows)
            .Select(c => new RecordedPart(c.Value.Part, c.Value.Position))
            .Concat(history.RecordedParts(active.Device.Id)).DistinctBy(c => c.Key)
            .OrderBy(c => c.Position switch
            {
                BatteryPosition.Left => 0, BatteryPosition.Right => 1, BatteryPosition.Case => 2, _ => 3
            })
            .ThenBy(c => c.Key, StringComparer.Ordinal).ToArray();
        var parts = available.Select(c =>
        {
            bool historical = !active.Last.Any(x => x.Value.Part == c.Key && x.Value.Source != Origin.Windows);
            var label = DeviceRow.PartName(c.Key, c.Position, active.Device.Kind);
            return new HistoryPartChoice(c.Key, historical ? label + " · 历史" : label, historical);
        }).ToArray();
        var currentPart = card.ConfirmedBattery?.Part;
        var part = parts.FirstOrDefault(c => c.Key == preferredPart)?.Key ??
            parts.FirstOrDefault(c => c.Key == currentPart)?.Key ?? parts.FirstOrDefault()?.Key ?? Cell.Main;
        var points = history.For(active.Device.Id, part, now.AddDays(-days), now);
        return Plot(history, card, now, days, parts, part, available.FirstOrDefault(p => p.Key == part).Position,
            part, points, null);
    }

    private static Trend Plot(BatteryHistory history, DeviceCard card, DateTimeOffset now, int days,
        HistoryPartChoice[] parts, string part, BatteryPosition position, string? activePart,
        IReadOnlyList<HistoryPoint> points, DeviceHistory? series)
    {
        var active = card.Active;
        var start = now.AddDays(-days);
        // Current is a live measurement for this part. Never substitute the last historical point.
        var live = card.Online && active.Error == Failure.None && !active.BusReleased
            ? active.Current.FirstOrDefault(x => x.Value.Part == activePart && active.IsMeasuredAt(x, now)) : null;
        var current = live?.Value;
        var analysis = history.AnalyzeDeviceLive(card, live, now, points);
        // A few hours of data must not look like a week/month forecast. Keep
        // the measured rate and let the 24-hour view show a qualified estimate.
        long span = series?.ActiveSpanSeconds ?? (points.Count > 1 ? points[^1].Second - points[0].Second : 0);
        if (days > 1 && span < 86400 && (analysis.Remaining != null || analysis.Status == EstimateStatus.DischargeRange))
            analysis = analysis with { Remaining = null, Range = null, CrossMode = false, Status = EstimateStatus.SparseRange };
        string caption = history.Paused ? "已暂停记录。恢复后从新的实测读数开始。" : Describe(analysis, current);
        if (series is { Conflicts: > 0 })
            caption = (points.Count == 0 ? "" : caption + "\n") +
                $"有 {series.Conflicts} 处同时上报的读数不一致，已留空。可按连接查看原记录。";
        return new(part, parts.Length > 1, days == 7, start.ToUnixTimeSeconds(), now.ToUnixTimeSeconds(), points, caption,
            position, active.Device.Kind)
        { Days = days, CurrentPercent = current?.Percent, Connection = active.Device.Link, Analysis = analysis,
            LowThreshold = card.Options.Low, Combined = series != null, PointLinks = series?.Links ?? [],
            ChannelId = active.Device.Id, Choices = parts,
            IsLow = current is { Charge: not (ChargeState.Full or ChargeState.Charging) } && current.Percent <= card.Options.Low,
            IsCritical = current is { Charge: not (ChargeState.Full or ChargeState.Charging) } && current.Percent <= card.Options.Critical };
    }

    // Archived modes are intentionally built without a live Cell. In particular the
    // last recorded percentage must never become a reading, warning or runtime estimate.
    internal static Trend? FromArchive(BatteryHistory history, HistoryConnectionChoice route, DeviceKind kind,
        DateTimeOffset now, int days, string? preferredPart)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        var parts = history.RecordedParts(route.Key);
        if (parts.Count == 0) return null;
        var chosen = parts.FirstOrDefault(p => p.Key == preferredPart, parts[0]);
        var start = now.AddDays(-days);
        var points = history.For(route.Key, chosen.Key, start, now);
        var caption = points.Count == 0 ? "所选连接在这段时间没有记录，可切换时段查看。" :
            $"历史记录 · 最后采样 {DateTimeOffset.FromUnixTimeSeconds(points[^1].Second).ToLocalTime():MM/dd HH:mm}";
        return new(chosen.Key, parts.Count > 1, days == 7, start.ToUnixTimeSeconds(), now.ToUnixTimeSeconds(),
            points, caption, chosen.Position, kind)
        {
            Days = days, Archived = true, Connection = route.Link, ChannelId = route.Key,
            Heading = route.ModeName + (points.Count == 0 ? " · 历史记录" : " · 末次记录"),
            Choices = parts.Select(p => new HistoryPartChoice(p.Key, DeviceRow.PartName(p.Key, p.Position, kind))).ToArray(),
            Analysis = BatteryHistory.Analyze(points, null, now)
        };
    }

    private static string Describe(HistoryAnalysis analysis, Cell? current)
    {
        if (analysis.Status == EstimateStatus.Empty) return "这段时间还没有实测百分比。系统缓存不会记入曲线。";
        if (current == null) return "暂无当前实测电量，无法估算续航。";
        if (RangeEstimate(analysis) is { } estimate)
            return estimate.UntilFull ? $"{estimate.Label}，临近充满时速度可能放慢。" :
                analysis.CrossMode ? $"{estimate.Label}，参考耗电速度相近的两段无线放电记录。" :
                analysis.BetweenDrops ? $"{estimate.Label}，参考近 7 天内 {analysis.Runs} 段放电记录的下降间隔。" :
                $"{estimate.Label}，参考近 7 天内 {analysis.Runs} 段放电记录。";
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
                EstimateStatus.SparseRange => "当前连接记录不足一天，可切换到 24 小时查看近期变化。",
                EstimateStatus.SmallDrop => "需观测到至少 3 次下降，累计下降 5 个百分点。",
                EstimateStatus.TooLong => "推算结果超过 30 天，暂不显示。",
                EstimateStatus.Coarse => $"这段放电共下降 {analysis.Drops} 次，每次至少 {analysis.MinimumFall} 点。读数跨度大，暂不估算续航。",
                EstimateStatus.Unsteady => "单次跳变占总降幅一半以上，等待放电趋势稳定。",
                EstimateStatus.Mismatch => "当前读数与曲线不连续，等待新的放电记录。",
                _ => "缺少近期有效的放电读数，暂不估算续航。"
            };
        return $"预计还能使用约 {FormatDuration(remaining)}，基于本段 {analysis.Drops} 次电量下降。";
    }

    internal static string FormatDuration(TimeSpan remaining) => remaining.TotalHours switch
    {
        < 1 => $"{Math.Max(1, Math.Round(remaining.TotalMinutes))} 分钟",
        >= 48 => $"{remaining.TotalDays:0.#} 天",
        _ => $"{remaining.TotalHours:0.#} 小时"
    };
}
