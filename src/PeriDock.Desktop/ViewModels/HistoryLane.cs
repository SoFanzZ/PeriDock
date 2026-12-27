using System.ComponentModel;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

// Rows use a common clock and scale but never share samples, live values or estimates.
public sealed class HistoryLane : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Title { get; }
    public Trend Series { get; private set; }
    public string Summary => Series.Points switch
    {
        [] => "这段时间无记录",
        [var point] => $"一次记录 · {point.Percent}%",
        _ => $"{Series.MinimumLabel} – {Series.MaximumLabel}  ·  {Series.Points.Count} 条"
    };
    public string Source => Series.Points.Count == 0 ? "" :
        string.Join(" / ", Series.Points.Select(p => p.Source).Distinct().Select(DeviceRow.SourceName));
    public string AccessibleName => $"{Title} · {Summary} · {Source}";

    private HistoryLane(string title, Trend series) => (Title, Series) = (title, series);

    internal bool SameRow(HistoryLane other) => Title == other.Title &&
        Series.ChannelId == other.Series.ChannelId && Series.Part == other.Series.Part &&
        Series.Position == other.Series.Position;

    internal void Update(HistoryLane next)
    {
        Series = next.Series;
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    internal static IReadOnlyList<HistoryLane> Build(BatteryHistory book, IReadOnlyList<HistoryConnectionChoice> routes,
        DeviceKind kind, DateTimeOffset now, int days)
    {
        List<HistoryLane> result = [];
        foreach (var route in routes)
        {
            var parts = book.RecordedParts(route.Key);
            if (parts.Count == 0)
            {
                // The active connection may have just switched or have no direct meter.
                result.Add(new(route.ModeName, new Trend(Cell.Main, false, days == 7, now.AddDays(-days).ToUnixTimeSeconds(),
                    now.ToUnixTimeSeconds(), [], "", Kind: kind)
                    { Days = days, Archived = true, ChannelId = route.Key, Connection = route.Link }));
                continue;
            }
            foreach (var part in parts)
            {
                if (Trend.FromArchive(book, route, kind, now, days, part.Key) is not { } plot) continue;
                var label = parts.Count > 1 || plot.ShowSingleLabel ? route.ModeName + " · " + plot.PartLabel : route.ModeName;
                result.Add(new(label, plot));
            }
        }
        return result;
    }
}

public sealed partial class PanelViewModel
{
    private bool comparing;
    public IReadOnlyList<HistoryLane> Timeline { get; private set; } = [];
    public bool ShowTimeline => Timeline.Count > 0;
    public bool ShowSingleChart => !ShowTimeline;
    public string CompareAction => ShowTimeline ? "返回曲线" : "对照";
    public string TimelineMiddle => Chart == null ? "" :
        DateTimeOffset.FromUnixTimeSeconds(Chart.Start + (Chart.End - Chart.Start) / 2).ToLocalTime()
            .ToString(Chart.Days == 1 ? "HH:mm" : "MM/dd", System.Globalization.CultureInfo.InvariantCulture);

    internal void ToggleTimeline()
    {
        if (!CanChooseHistoryConnection || Chart == null) return;
        comparing = !comparing;
        DrawHistory();
    }

    private void UpdateTimeline()
    {
        if (!CanChooseHistoryConnection || Chart == null) comparing = false;
        if (!comparing && Timeline.Count == 0) return;
        IReadOnlyList<HistoryLane> next = comparing && history != null && Selected is { } row ?
            HistoryLane.Build(history, HistoryConnections, row.Card.Device.Kind, renderedAt, rangeDays) : [];
        // Do not destroy the user's focused plot on routine background repaints.
        if (next.Count == Timeline.Count && next.Select((lane, i) => Timeline[i].SameRow(lane)).All(match => match))
        {
            for (int i = 0; i < next.Count; i++) Timeline[i].Update(next[i]);
        }
        else
        {
            Timeline = next;
            Raise(nameof(Timeline)); Raise(nameof(ShowTimeline)); Raise(nameof(ShowSingleChart)); Raise(nameof(CompareAction));
        }
        if (comparing) Raise(nameof(TimelineMiddle));
    }
}
