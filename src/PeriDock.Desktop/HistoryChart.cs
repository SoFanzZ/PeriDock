using System.Windows;
using System.Windows.Media;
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
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public Brush Guide { get => (Brush)GetValue(GuideProperty); set => SetValue(GuideProperty, value); }

    private static Pen CreatePen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
            { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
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
        var graph = new StreamGeometry();
        List<Point> markers = [];
        Point? last = null;
        using (var context = graph.Open())
        {
            foreach (var point in data.Points)
            {
                var x = Math.Clamp((point.Second - data.Start) / (double)(data.End - data.Start), 0, 1);
                var p = new Point(4 + x * width, 4 + (1 - point.Percent / 100.0) * height);
                if (last is null || point.BreakBefore)
                {
                    if (last != null) markers.Add(last.Value);
                    markers.Add(p);
                    context.BeginFigure(p, false, false);
                }
                else context.LineTo(p, true, true);
                last = p;
            }
        }
        graph.Freeze();
        drawingContext.DrawGeometry(null, CreatePen(Stroke, 2), graph);
        if (last != null) markers.Add(last.Value);
        foreach (var p in markers) drawingContext.DrawEllipse(Stroke, null, p, 2.5, 2.5);
    }
}
