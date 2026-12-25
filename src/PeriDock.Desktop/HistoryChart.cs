using System.Windows;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public sealed class HistoryChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data),
        typeof(Trend), typeof(HistoryChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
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
        if (data == null || ActualHeight < 10 || ActualWidth < 10 || data.End <= data.Start) return;
        double width = ActualWidth - 8, height = ActualHeight - 8;
        var rule = CreatePen(Guide, 1);
        for (int i = 0; i <= 2; i++)
        {
            double y = 4 + i * height / 2;
            drawingContext.DrawLine(rule, new(4, y), new(4 + width, y));
        }
        if (data.Points.Count == 0) return;
        // A single streamed path per visual style keeps long ranges compact. Never bridge
        // a disconnect, a change of source or two different power states.
        var discharge = new StreamGeometry();
        var charge = new StreamGeometry();
        var other = new StreamGeometry();
        using (var draining = discharge.Open())
        using (var charging = charge.Open())
        using (var neutral = other.Open())
        {
            for (int i = 0; i < data.Points.Count; i++)
            {
                var point = data.Points[i];
                var x = Math.Clamp((point.Second - data.Start) / (double)(data.End - data.Start), 0, 1);
                var p = new Point(4 + x * width, 4 + (1 - point.Percent / 100.0) * height);
                var (path, ink) = point.Phase switch
                {
                    Phase.Charging => (charging, ChargingStroke),
                    Phase.Discharging => (draining, Stroke),
                    _ => (neutral, OtherStroke)
                };
                bool first = i == 0 || !Connected(data.Points[i - 1], point);
                if (first) path.BeginFigure(p, false, false);
                else path.LineTo(p, true, true);
                if (i == data.Points.Count - 1 || (first && !Connected(point, data.Points[i + 1])))
                    drawingContext.DrawEllipse(ink, null, p, 2.5, 2.5);
            }
        }
        discharge.Freeze();
        charge.Freeze();
        other.Freeze();
        drawingContext.DrawGeometry(null, CreatePen(OtherStroke, 1.5), other);
        drawingContext.DrawGeometry(null, CreatePen(Stroke, 2), discharge);
        drawingContext.DrawGeometry(null, CreatePen(ChargingStroke, 2, dashed: true), charge);
    }

    private static bool Connected(HistoryPoint left, HistoryPoint right) =>
        !right.BreakBefore && right.Second > left.Second && right.Phase == left.Phase && right.Source == left.Source;
}
