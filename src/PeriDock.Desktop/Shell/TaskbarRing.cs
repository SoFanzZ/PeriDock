using System.Windows;
using System.Windows.Media;

namespace PeriDock.Desktop.Shell;

// Draw once per reading in the same 28 DIP coordinate space as the track.
// No animation clock or rendering loop is required.
internal static class TaskbarRing
{
    private const double Center = 14;
    private const double Thickness = 2.5;
    private const double Radius = Center - Thickness / 2;

    // At the extremes round tips would consume the whole arc or close the last gap.
    internal static PenLineCap Cap(int percent) => percent is <= 3 or >= 97 ? PenLineCap.Flat : PenLineCap.Round;

    internal static Geometry Arc(int percent)
    {
        if (percent <= 0) return Geometry.Empty;
        if (percent >= 100)
        {
            var circle = new EllipseGeometry(new Point(Center, Center), Radius, Radius);
            circle.Freeze();
            return circle;
        }

        static Point PointAt(double angle) =>
            new(Center + Radius * Math.Sin(angle), Center - Radius * Math.Cos(angle));

        double sweep = Math.Tau * percent / 100;
        double inset = Cap(percent) == PenLineCap.Round ? Thickness / (2 * Radius) : 0;
        var arc = new StreamGeometry();
        using (var path = arc.Open())
        {
            path.BeginFigure(PointAt(inset), false, false);
            path.ArcTo(PointAt(sweep - inset), new Size(Radius, Radius), 0,
                sweep - 2 * inset > Math.PI, SweepDirection.Clockwise, true, false);
        }
        arc.Freeze();
        return arc;
    }
}
