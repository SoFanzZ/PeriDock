using System.Windows;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public sealed partial class HistoryChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data),
        typeof(Trend), typeof(HistoryChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender,
            (owner, change) => ((HistoryChart)owner).RestoreInspection(change.OldValue as Trend)));
    public Trend? Data { get => (Trend?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke),
        typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty GuideProperty = DependencyProperty.Register(nameof(Guide),
        typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.LightGray, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ChargingStrokeProperty = DependencyProperty.Register(nameof(ChargingStroke),
        typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.Green, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty OtherStrokeProperty = DependencyProperty.Register(nameof(OtherStroke),
        typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Guide { get => (Brush)GetValue(GuideProperty); set => SetValue(GuideProperty, value); }
    public Brush ChargingStroke { get => (Brush)GetValue(ChargingStrokeProperty); set => SetValue(ChargingStrokeProperty, value); }
    public Brush OtherStroke { get => (Brush)GetValue(OtherStrokeProperty); set => SetValue(OtherStrokeProperty, value); }

    private static readonly DependencyProperty LowStrokeProperty = DependencyProperty.Register(nameof(LowStroke),
        typeof(Brush), typeof(HistoryChart), new FrameworkPropertyMetadata(Brushes.Firebrick, FrameworkPropertyMetadataOptions.AffectsRender));
    private Brush LowStroke => (Brush)GetValue(LowStrokeProperty);
    private static bool Low(HistoryPoint point, int threshold) =>
        point.Phase is Phase.Discharging or Phase.Unknown && point.Percent <= threshold;

    private Brush PointInk(HistoryPoint point, int threshold) => point.Phase switch
    {
        Phase.Charging => ChargingStroke,
        _ when Low(point, threshold) => LowStroke,
        Phase.Discharging => Stroke,
        _ => OtherStroke
    };

    private static Pen CreatePen(Brush brush, double thickness, bool dashed = false)
    {
        var pen = new Pen(brush, thickness)
            { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (dashed) pen.DashStyle = DashStyles.Dash;
        if (brush.IsFrozen) pen.Freeze();
        return pen;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var data = Data;
        // Each end label occupies 16 DIPs. Center the guides on their baselines' visual midpoints.
        const double left = Side, top = Inset;
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double width = ActualWidth - 2 * left, height = ActualHeight - 2 * top;
        if (data == null || width <= 0 || height <= 0 || data.End <= data.Start) return;
        double bottom = top + height;
        var guide = CreatePen(Guide, 1, dashed: true);
        drawingContext.DrawLine(guide, new(left, top), new(left + width, top));
        drawingContext.DrawLine(guide, new(left, top + height / 2), new(left + width, top + height / 2));
        drawingContext.DrawLine(CreatePen(Guide, 1), new(left, bottom), new(left + width, bottom));
        if (data.Points.Count == 0) return;
        if (data.Days > 1)
        {
            for (int i = 1; i <= 2; i++)
            {
                double x = left + i * width / 3;
                drawingContext.DrawLine(guide, new(x, top), new(x, bottom));
            }
        }
        // A single streamed path per visual style keeps long ranges compact. Never bridge
        // a disconnect, a change of source or two different power states.
        var discharge = new StreamGeometry();
        var charge = new StreamGeometry();
        var other = new StreamGeometry();
        var low = new StreamGeometry();
        var switches = data.Combined ? new StreamGeometry() : null;
        double lastSwitch = double.NegativeInfinity;
        Point previous = default;
        bool wasLow = false;
        Point latest = default;
        Brush latestInk = Stroke;
        using (var draining = discharge.Open())
        using (var charging = charge.Open())
        using (var neutral = other.Open())
        using (var warning = low.Open())
        using (var flags = switches?.Open())
        {
            for (int i = 0; i < data.Points.Count; i++)
            {
                var point = data.Points[i];
                var x = Math.Clamp((point.Second - data.Start) / (double)(data.End - data.Start), 0, 1);
                var p = new Point(left + x * width, top + (1 - point.Percent / 100.0) * height);
                if (flags != null && i > 0 && data.SwitchAt(i) && p.X - lastSwitch >= 12)
                {
                    // One triangle per visible cluster. Keep all transitions in the
                    // inspection sequence, even on a compact 30-day timeline.
                    flags.BeginFigure(new(p.X - 3, 0.5), true, true);
                    flags.LineTo(new(p.X + 3, 0.5), false, false);
                    flags.LineTo(new(p.X, 5), false, false);
                    lastSwitch = p.X;
                }
                var path = point.Phase switch
                {
                    Phase.Charging => charging,
                    Phase.Discharging => draining,
                    _ => neutral
                };
                bool first = i == 0 || !Connected(data, i);
                bool last = i == data.Points.Count - 1 || !Connected(data, i + 1);
                bool isLow = Low(point, data.LowThreshold);
                // Reuse the line's path for the wash. Its vertical edges have no stroke and
                // every discontinuity starts a separate figure, leaving gaps transparent.
                if (point.Phase == Phase.Discharging && first && !last)
                {
                    path.BeginFigure(new(p.X, bottom), true, false);
                    path.LineTo(p, false, false);
                }
                else if (first) path.BeginFigure(p, false, false);
                else
                {
                    // Split only the ink at the exact crossing. The sample list
                    // and hit testing still contain the two real reports only.
                    if (wasLow != isLow)
                    {
                        int from = data.Points[i - 1].Percent;
                        double fraction = (data.LowThreshold - from) / (double)(point.Percent - from);
                        var crossing = previous + (p - previous) * fraction;
                        path.LineTo(crossing, !wasLow, true);
                        if (wasLow) warning.LineTo(crossing, true, true);
                        else warning.BeginFigure(crossing, false, false);
                    }
                    path.LineTo(p, !isLow, true);
                }
                if (isLow)
                {
                    if (first) warning.BeginFigure(p, false, false);
                    else warning.LineTo(p, true, true);
                }
                (previous, wasLow) = (p, isLow);
                if (point.Phase == Phase.Discharging && last && !first)
                    path.LineTo(new(p.X, bottom), false, false);
                if (i == data.Points.Count - 1) (latest, latestInk) = (p, PointInk(point, data.LowThreshold));
                else if (first && last)
                    drawingContext.DrawEllipse(PointInk(point, data.LowThreshold), null, p, 2.5, 2.5);
            }
        }
        discharge.Freeze();
        charge.Freeze();
        other.Freeze();
        low.Freeze();
        LinearGradientBrush? wash = null;
        if (Stroke is SolidColorBrush solid && !discharge.IsEmpty())
        {
            var tint = solid.Color;
            tint.A = 34;
            var clear = tint;
            clear.A = 0;
            wash = new LinearGradientBrush(tint, clear, new Point(0, 0), new Point(0, 1));
            wash.Freeze();
        }
        drawingContext.DrawGeometry(wash, CreatePen(Stroke, 2), discharge);
        drawingContext.DrawGeometry(null, CreatePen(OtherStroke, 1.5), other);
        if (!low.IsEmpty()) drawingContext.DrawGeometry(null, CreatePen(LowStroke, 2), low);
        drawingContext.DrawGeometry(null, CreatePen(ChargingStroke, 2, dashed: true), charge);
        if (switches != null && !double.IsNegativeInfinity(lastSwitch))
        {
            switches.Freeze();
            drawingContext.DrawGeometry(OtherStroke, null, switches);
        }
        drawingContext.PushOpacity(0.16);
        drawingContext.DrawEllipse(latestInk, null, latest, 5.5, 5.5);
        drawingContext.Pop();
        drawingContext.DrawEllipse(latestInk, null, latest, 3, 3);
        DrawMarker();
    }

    private static bool Connected(Trend data, int right) =>
        !data.SwitchAt(right) && BatteryHistory.Connected(data.Points[right - 1], data.Points[right]);
}
