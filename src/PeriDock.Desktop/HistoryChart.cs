using System.Windows;
using System.Windows.Media;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public sealed class HistoryChart : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data),
        typeof(Trend), typeof(HistoryChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Trend? Data { get => (Trend?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    private static Pen CreatePen(byte r, byte g, byte b, double thickness)
    {
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(r, g, b)), thickness)
            { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }
    private static readonly Pen Rule = CreatePen(222, 231, 235, 1);
    private static readonly Pen Line = CreatePen(0, 120, 100, 2);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var data = Data;
        if (data == null || ActualHeight < 10 || ActualWidth < 10 || data.End <= data.Start) return;
        double width = ActualWidth - 8, height = ActualHeight - 8;
        for (int i = 0; i <= 2; i++)
        {
            double y = 4 + i * height / 2;
            drawingContext.DrawLine(Rule, new(4, y), new(4 + width, y));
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
        drawingContext.DrawGeometry(null, Line, graph);
        if (last != null) markers.Add(last.Value);
        foreach (var p in markers) drawingContext.DrawEllipse(Line.Brush, null, p, 2.5, 2.5);
    }
}
