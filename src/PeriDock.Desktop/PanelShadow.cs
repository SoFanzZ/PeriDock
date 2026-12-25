using System.Windows;
using System.Windows.Media;

namespace PeriDock.Desktop;

// Paint only the ten-pixel frame around the panel. A blur on the parent would rasterize
// the entire window again on a small change such as hovering a button or reading a graph.
public sealed class PanelShadow : FrameworkElement
{
    private const double Edge = 10;
    private const double Corner = 18 + Edge;
    private static readonly Brush Top = Fade(new(0, 1), new(0, 0));
    private static readonly Brush Bottom = Fade(new(0, 0), new(0, 1));
    private static readonly Brush Left = Fade(new(1, 0), new(0, 0));
    private static readonly Brush Right = Fade(new(0, 0), new(1, 0));
    private static readonly Brush UpperLeft = Fade(new(1, 1));
    private static readonly Brush UpperRight = Fade(new(0, 1));
    private static readonly Brush LowerLeft = Fade(new(1, 0));
    private static readonly Brush LowerRight = Fade(new(0, 0));

    private static GradientBrush Fade(Point start, Point? end = null)
    {
        GradientBrush brush = end is { } point
            ? new LinearGradientBrush { StartPoint = start, EndPoint = point }
            : new RadialGradientBrush { Center = start, GradientOrigin = start, RadiusX = 1, RadiusY = 1 };
        void Add(byte alpha, double offset)
        {
            double distance = end == null ? 1 - (1 - offset) * Edge / Corner : offset;
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(alpha, 16, 30, 47), distance));
        }
        Add(26, 0);
        Add(17, 0.2);
        Add(6, 0.55);
        Add(0, 1);
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        if (w <= 2 * Corner || h <= 2 * Corner) return;
        double x = w - Corner, y = h - Corner;
        drawingContext.DrawRectangle(Top, null, new Rect(Corner, 0, x - Corner, Edge));
        drawingContext.DrawRectangle(Bottom, null, new Rect(Corner, h - Edge, x - Corner, Edge));
        drawingContext.DrawRectangle(Left, null, new Rect(0, Corner, Edge, y - Corner));
        drawingContext.DrawRectangle(Right, null, new Rect(w - Edge, Corner, Edge, y - Corner));
        drawingContext.DrawRectangle(UpperLeft, null, new Rect(0, 0, Corner, Corner));
        drawingContext.DrawRectangle(UpperRight, null, new Rect(x, 0, Corner, Corner));
        drawingContext.DrawRectangle(LowerLeft, null, new Rect(0, y, Corner, Corner));
        drawingContext.DrawRectangle(LowerRight, null, new Rect(x, y, Corner, Corner));
    }
}
