using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public sealed partial class HistoryChart
{
    // Mouse movement redraws just the marker, even when the curve covers a full month.
    private readonly DrawingVisual marker = new();
    private const double Side = 6, Inset = 8;
    private int inspected = -1;
    private static readonly DependencyPropertyKey InspectionKey = DependencyProperty.RegisterReadOnly(
        nameof(Inspection), typeof(string), typeof(HistoryChart), new PropertyMetadata(""));
    public static readonly DependencyProperty InspectionProperty = InspectionKey.DependencyProperty;
    public string Inspection => (string)GetValue(InspectionProperty);

    public HistoryChart()
    {
        AddVisualChild(marker);
        SetResourceReference(LowStrokeProperty, "LowPower");
        Focusable = true;
        Cursor = Cursors.Cross;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) =>
        index == 0 ? marker : throw new ArgumentOutOfRangeException(nameof(index));

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        InspectAt(e.GetPosition(this).X);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsKeyboardFocused) Inspect(-1);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (inspected < 0 && Data is { HasSamples: true } trend) Inspect(trend.Points.Count - 1);
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (!IsMouseOver) Inspect(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Keyboard.Modifiers == ModifierKeys.None && Step(e.Key)) e.Handled = true;
    }

    internal bool Step(Key key)
    {
        if (Data is not { HasSamples: true } data) return false;
        int last = data.Points.Count - 1;
        switch (key)
        {
            case Key.Left: Inspect(inspected < 0 ? last : Math.Max(0, inspected - 1)); break;
            case Key.Right: Inspect(Math.Min(last, inspected + 1)); break;
            case Key.Home: Inspect(0); break;
            case Key.End: Inspect(last); break;
            default: return false;
        }
        return true;
    }

    internal void InspectAt(double x)
    {
        if (Data is not { HasSamples: true } trend || ActualWidth <= Side * 2 || trend.End <= trend.Start)
        {
            Inspect(-1);
            return;
        }
        var samples = trend.Points;
        double pixelsPerSecond = (ActualWidth - Side * 2) / (trend.End - trend.Start);
        double second = trend.Start + (x - Side) / pixelsPerSecond;
        int low = LowerBound(samples, second);
        int index = low == samples.Count || (low > 0 &&
            second - samples[low - 1].Second < samples[low].Second - second) ? low - 1 : low;
        bool line = low > 0 && low < samples.Count && Connected(trend, low);
        // In gaps and outside the series the pointer must touch an actual dot.
        double distance = Math.Abs(samples[index].Second - second) * pixelsPerSecond;
        Inspect(distance <= (line ? 14 : 3) ? index : -1);
    }

    private static int LowerBound(IReadOnlyList<HistoryPoint> samples, double second)
    {
        int low = 0, high = samples.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (samples[mid].Second < second) low = mid + 1;
            else high = mid;
        }
        return low;
    }

    private void RestoreInspection(Trend? previous)
    {
        if (inspected < 0) return;
        int next = -1;
        if (previous != null && inspected < previous.Points.Count && Data is { } current &&
            current.Combined == previous.Combined && current.ChannelId == previous.ChannelId &&
            current.Part == previous.Part && current.Position == previous.Position && current.Days == previous.Days)
        {
            long second = previous.Points[inspected].Second;
            int index = LowerBound(current.Points, second);
            if (index < current.Points.Count && current.Points[index].Second == second &&
                current.LinkAt(index) == previous.LinkAt(inspected)) next = index;
        }
        // A sample can be replaced at the same timestamp. Re-read its text and coordinates.
        Inspect(next, refresh: true);
    }

    private void Inspect(int index, bool refresh = false)
    {
        if (inspected == index && !refresh) return;
        inspected = index;
        string text = "";
        if (index >= 0 && Data is { } data && index < data.Points.Count)
        {
            var point = data.Points[index];
            var phase = point.Phase switch
            {
                Phase.Discharging => "放电", Phase.Charging => "充电", Phase.Full => "充满",
                Phase.External => "外接电源", _ => "状态未知"
            };
            var time = DateTimeOffset.FromUnixTimeSeconds(point.Second).ToLocalTime();
            text = $"{time:MM/dd HH:mm} · {point.Percent}% · {phase} · {DeviceRow.LinkName(data.LinkAt(index))} · {DeviceRow.SourceName(point.Source)}";
        }
        SetValue(InspectionKey, text);
        DrawMarker();
    }

    private void DrawMarker()
    {
        using var drawing = marker.RenderOpen();
        if (inspected < 0 || Data is not { } data || inspected >= data.Points.Count ||
            ActualWidth <= Side * 2 || ActualHeight <= Inset * 2 || data.End <= data.Start) return;
        var point = data.Points[inspected];
        var ink = PointInk(point, data.LowThreshold);
        double x = Side + (ActualWidth - Side * 2) * (point.Second - data.Start) / (data.End - data.Start);
        double y = Inset + (ActualHeight - Inset * 2) * (1 - point.Percent / 100d);
        drawing.PushOpacity(0.6);
        drawing.DrawLine(CreatePen(ink, 1, dashed: true), new(x, Inset), new(x, ActualHeight - Inset));
        drawing.Pop();
        drawing.DrawEllipse(ink, CreatePen(Brushes.White, 1), new(x, y), 4.5, 4.5);
    }
}
