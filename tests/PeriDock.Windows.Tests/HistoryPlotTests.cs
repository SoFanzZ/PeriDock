using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

// Synthetic, in-memory samples only. The chart is 300 DIPs wide between its
// margins, spanning 1,500 seconds, and one vertical DIP is one percentage point.
public sealed class HistoryPlotTests
{
    private static Trend Example() => new(Cell.Main, false, false, 0, 1500,
    [
        new(0, 30, Phase.Discharging, Origin.VendorHid, true),
        new(200, 10, Phase.Discharging, Origin.VendorHid, false),
        new(400, 10, Phase.Discharging, Origin.VendorHid, true),
        new(600, 30, Phase.Discharging, Origin.VendorHid, false),
        new(800, 12, Phase.Charging, Origin.VendorHid, true),
        new(1000, 16, Phase.Charging, Origin.VendorHid, false),
        new(1200, 18, Phase.Unknown, Origin.Gatt, true),
        new(1210, 17, Phase.Unknown, Origin.VendorHid, true),
        new(1400, 14, Phase.External, Origin.VendorHid, true),
        new(1500, 12, Phase.External, Origin.VendorHid, false)
    ], "")
    {
        Combined = true,
        PointLinks = [LinkKind.Receiver, LinkKind.Receiver, LinkKind.Cable, LinkKind.Cable, LinkKind.Cable,
            LinkKind.Cable, LinkKind.BluetoothLE, LinkKind.Receiver, LinkKind.Receiver, LinkKind.Receiver],
        LowThreshold = 20
    };

    private static HistoryChart Layout(ThemePalette palette)
    {
        var resources = palette.CreateResources();
        var chart = new HistoryChart
        {
            Resources = resources,
            Stroke = (Brush)resources["Bolt"],
            OtherStroke = (Brush)resources["Secondary"],
            ChargingStroke = (Brush)resources["Charging"],
            Data = Example()
        };
        chart.Measure(new Size(312, 116));
        chart.Arrange(new Rect(0, 0, 312, 116));
        chart.UpdateLayout();
        new RenderTargetBitmap(312, 116, 96, 96, PixelFormats.Pbgra32).Render(chart);
        return chart;
    }

    [Fact]
    public void ThresholdInkFollowsSegmentsAndSwitchFlagsStayReadableAcrossThemes() => OnSta(() =>
    {
        foreach (var palette in ThemePalette.All)
        {
            var chart = Layout(palette);
            var drawing = VisualTreeHelper.GetDrawing(chart);
            Assert.NotNull(drawing);
            var shapes = drawing.Children.OfType<GeometryDrawing>().ToArray();
            var low = Assert.IsType<SolidColorBrush>(chart.Resources["LowPower"]).Color;
            var warning = Assert.Single(shapes, d => d.Geometry is StreamGeometry &&
                d.Pen?.Brush is SolidColorBrush ink && ink.Color == low);
            bool Red(double x, double y) => warning.Geometry.StrokeContains(warning.Pen, new Point(x, y));
            Assert.True(Red(36, 93));
            Assert.True(Red(96, 93));
            Assert.False(Red(16, 83));
            Assert.False(Red(66, 98));   // Transport switch, both sides read 10%.
            Assert.False(Red(186, 94));  // Charging while below the threshold.
            Assert.False(Red(296, 95));  // External power.
            var flags = Assert.Single(shapes, d => d.Geometry is StreamGeometry &&
                d.Pen == null && d.Brush is SolidColorBrush);
            Assert.Equal(2, PathGeometry.CreateFromGeometry(flags.Geometry).Figures.Count);
        }
    });

    [Fact]
    public void InspectionUsesTheSelectedSampleAndRejectsAnOldPointAfterRebinding() => OnSta(() =>
    {
        var chart = Layout(ThemePalette.All[0]);
        chart.InspectAt(55);
        Assert.Empty(chart.Inspection);
        chart.InspectAt(46);
        Assert.Contains("2.4G", chart.Inspection);
        Assert.Contains("10%", chart.Inspection);
        Assert.True(chart.Step(Key.Right));
        Assert.Contains("有线", chart.Inspection);
        Assert.Contains("厂商 HID", chart.Inspection);
        chart.InspectAt(166);
        Assert.Contains("充电", chart.Inspection);
        chart.InspectAt(246);
        Assert.Contains("蓝牙", chart.Inspection);
        Assert.Contains("蓝牙电池服务", chart.Inspection);
        Assert.True(chart.Step(Key.Right)); // A clustered switch is still keyboard accessible.
        Assert.Contains("2.4G", chart.Inspection);
        var trend = Assert.IsType<Trend>(chart.Data);
        var links = trend.PointLinks.ToArray();
        links[7] = LinkKind.Cable;
        chart.Data = trend with { PointLinks = links };
        Assert.Empty(chart.Inspection);
    });

    private static void OnSta(Action check)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { check(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
