using PeriDock.Application;
using PeriDock.Desktop.ViewModels;
using PeriDock.Desktop.Shell;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TaskbarLayoutTests
{
    private const string TaskButton = "Taskbar.TaskListButtonAutomationPeer";
    private static readonly TaskbarFrame Frame = new(1, new(0, 1040, 1920, 40), new(1600, 1040, 320, 40), 96, 2);
    private static readonly TaskbarElement TaskList = new(new(200, 1040, 1400, 40), "MSTaskListWClass", false);

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void ExtraCounterTextNeverRemovesADeviceOrSpillsOutsideTheGap(int dpi)
    {
        foreach (int width in Enumerable.Range(78, 820))
        foreach (TaskbarStyle style in Enum.GetValues<TaskbarStyle>())
        foreach (bool numbers in new[] { true, false })
        {
            var options = new TaskbarPreferences { Style = style, ShowPercentage = numbers };
            var gap = new PixelRect(-1250, 12, width, 82);
            if (TaskbarLayout.Fit(gap, (uint)dpi, 9, options) is not { } fit) continue;
            Assert.InRange(fit.Bounds.Width, 1, width);
            int capacity = (int)Math.Floor(width * 96d / dpi);
            int expected = capacity / fit.ItemWidth >= 9 ? 9 :
                (capacity - TaskbarLayout.CounterWidth) / fit.ItemWidth;
            if (expected == 0)
            {
                Assert.True(fit.InlineOverflow);
                Assert.Equal(1, fit.VisibleCount);
                Assert.Equal(0, TaskbarLayout.HoverTarget(fit, (uint)dpi, fit.Bounds.Width - 1, 9));
                continue;
            }
            Assert.Equal(expected, fit.VisibleCount);
            if (expected == 9) continue;
            if (!numbers) Assert.Equal(TaskbarLayout.CounterWidth, fit.CounterSize);
            Assert.Equal(expected, TaskbarLayout.HoverTarget(fit, (uint)dpi, fit.Bounds.Width - 1, 9));
            Assert.Null(TaskbarLayout.HoverTarget(fit, (uint)dpi, fit.Bounds.Width, 9));
        }
    }

    [Fact]
    public void Windows10UsesTheLastButtonInsideTheTaskListInsteadOfTheContainerEdge()
    {
        var gap = TaskbarLayout.FindGap(Frame,
        [
            new(new(430, 1040, 50, 40), "Button", true),
            TaskList,
            new(new(200, 1040, 50, 40), "Button", true)
        ]);
        Assert.Equal(new PixelRect(486, 1040, 1108, 40), gap);
    }

    [Fact]
    public void Windows11UsesAutomationTrayAndAvoidsIntersectingControls()
    {
        var gap = TaskbarLayout.FindGap(Frame with { Tray = null },
        [
            new(new(1600, 1040, 320, 40), "SystemTray.OmniButton", true),
            new(new(1250, 1044, 100, 32), "Button", true),
            new(new(550, 1040, 50, 40), TaskButton, true),
            new(new(1200, 1044, 100, 32), "Custom", true),
            new(new(500, 1040, 50, 40), TaskButton, true)
        ]);
        // The wider free interval is [600, 1200). Both sides reserve 6 DIP.
        Assert.Equal(new PixelRect(606, 1040, 588, 40), gap);
    }

    [Fact]
    public void ScaledTaskbarLeftOfPrimaryKeepsPhysicalMarginsAndFindsTheWiderRightGap()
    {
        var frame = new TaskbarFrame(1, new(-1920, 0, 1920, 60), new(-300, 0, 300, 60), 144, 2);
        var gap = TaskbarLayout.FindGap(frame,
        [
            new(new(-1520, 0, 60, 60), TaskButton, true),
            new(new(-1350, 0, 150, 60), "Button", true)
        ]);
        Assert.Equal(new PixelRect(-1191, 0, 882, 60), gap);
    }

    [Fact]
    public void HoverHonorsDpiAndIgnoresTheOverflowCounterAndOutsideEdges()
    {
        var strip = TaskbarLayout.Fit(new(0, 1040, 231, 60), 144, 4)!.Value;
        Assert.Null(TaskbarLayout.HitTest(strip, 144, null));
        Assert.Null(TaskbarLayout.HitTest(strip, 144, -1));
        Assert.Equal(0, TaskbarLayout.HitTest(strip, 144, 86));
        Assert.Equal(1, TaskbarLayout.HitTest(strip, 144, 87));
        Assert.Equal(1, TaskbarLayout.HitTest(strip, 144, 173));
        Assert.Null(TaskbarLayout.HitTest(strip, 144, 174));
        Assert.Null(TaskbarLayout.HitTest(strip, 144, 231));
        Assert.Equal(1, TaskbarLayout.HoverTarget(strip, 144, 173, 4));
        Assert.Equal(2, TaskbarLayout.HoverTarget(strip, 144, 174, 4));
        Assert.Equal(2, TaskbarLayout.HoverTarget(strip, 144, 230, 4));
        Assert.Null(TaskbarLayout.HoverTarget(strip, 144, 231, 4));
        Assert.Null(TaskbarLayout.HoverTarget(strip, 144, 174, 2));
    }

    [Theory]
    [InlineData(TaskbarStyle.Bar, true, 66, 58)]
    [InlineData(TaskbarStyle.Ring, true, 76, 68)]
    [InlineData(TaskbarStyle.Bar, false, 46, 40)]
    [InlineData(TaskbarStyle.Ring, false, 46, 40)]
    public void TilesUseTheSameWidthForFittingAndDragging(TaskbarStyle style, bool numbers, int regular, int compact)
    {
        var gap = new PixelRect(-1400, 0, 740, 80);
        var settings = new TaskbarPreferences(Position: 500) { Style = style, ShowPercentage = numbers };
        foreach (var density in new[] { TaskbarDensity.Regular, TaskbarDensity.Compact })
        {
            var layout = TaskbarLayout.Fit(gap, 192, 3, settings with { Density = density })!.Value;
            int item = density == TaskbarDensity.Compact ? compact : regular;
            Assert.Equal(style, layout.Style);
            Assert.Equal(numbers, layout.ShowPercentage);
            Assert.Equal(item, layout.ItemWidth);
            Assert.Equal(3 * item * 2, layout.Bounds.Width);
            Assert.Equal(500, TaskbarLayout.DragPosition(gap, layout.Bounds, layout.Bounds.X, 0));
        }
    }

    [Fact]
    public void SwitchingBetweenEqualWidthStylesRebuildsTilesButMovingTheStripDoesNot()
    {
        var gap = new PixelRect(400, 1040, 500, 40);
        var settings = new TaskbarPreferences { ShowPercentage = false };
        var bar = TaskbarLayout.Fit(gap, 96, 3, settings)!.Value;
        var ring = TaskbarLayout.Fit(gap, 96, 3, settings with { Style = TaskbarStyle.Ring })!.Value;
        var moved = TaskbarLayout.Fit(gap, 96, 3, settings with { Position = 0 })!.Value;
        Assert.Equal(bar.Bounds, ring.Bounds);
        Assert.False(bar.SameTileLayout(ring));
        Assert.NotEqual(bar.Bounds, moved.Bounds);
        Assert.True(bar.SameTileLayout(moved));
        Assert.False(bar.SameTileLayout(TaskbarLayout.Fit(gap, 96, 3)!.Value));
    }

    [Fact]
    public void IconOnlyRingKeepsFractionalTileEdgesAndCentersOverflowAt125Percent()
    {
        var settings = new TaskbarPreferences(Density: TaskbarDensity.Regular)
            { Style = TaskbarStyle.Ring, ShowPercentage = false };
        var frame = Frame with { Dpi = 120, Bounds = new(0, 1040, 1920, 50) };
        var strip = TaskbarLayout.Fit(new(500, 1040, 163, 50), frame.Dpi, 4, settings)!.Value;
        Assert.Equal(2, strip.VisibleCount);
        Assert.Equal(163, strip.Bounds.Width);
        // Two 57.5 px tiles followed by a 47.5 px counter.
        Assert.Equal(0, TaskbarLayout.HitTest(strip, 120, 57));
        Assert.Equal(1, TaskbarLayout.HitTest(strip, 120, 58));
        Assert.Equal(1, TaskbarLayout.HoverTarget(strip, 120, 114, 4));
        Assert.Null(TaskbarLayout.HitTest(strip, 120, 115));
        Assert.Equal(2, TaskbarLayout.HoverTarget(strip, 120, 115, 4));
        Assert.Equal(2, TaskbarLayout.HoverTarget(strip, 120, 162, 4));
        Assert.Null(TaskbarLayout.HoverTarget(strip, 120, 163, 4));
        Assert.Equal(new PixelRect(409, 890, 355, 150), TaskbarLayout.Detail(frame, strip, 1));
        Assert.Equal(new PixelRect(461, 890, 355, 150), TaskbarLayout.Detail(frame, strip, 2));
    }

    [Fact]
    public void CompactRingsWithNumbersHaveTheirOwnOverflowBoundaryAt150Percent()
    {
        var settings = new TaskbarPreferences { Style = TaskbarStyle.Ring };
        var strip = TaskbarLayout.Fit(new(600, 1040, 261, 60), 144, 4, settings)!.Value;
        Assert.True(strip.Compact);
        Assert.Equal(2, strip.VisibleCount);
        Assert.Equal(0, TaskbarLayout.HoverTarget(strip, 144, 101, 4));
        Assert.Equal(1, TaskbarLayout.HoverTarget(strip, 144, 102, 4));
        Assert.Equal(1, TaskbarLayout.HoverTarget(strip, 144, 203, 4));
        Assert.Equal(2, TaskbarLayout.HoverTarget(strip, 144, 204, 4));
        Assert.Null(TaskbarLayout.HoverTarget(strip, 144, 261, 4));
        Assert.Equal(new PixelRect(540, 860, 426, 180), TaskbarLayout.Detail(Frame with { Dpi = 144 }, strip, 1));
    }

    [Theory]
    [InlineData(true, 152, 2, false)]
    [InlineData(true, 151, 2, true)]
    [InlineData(true, 106, 1, true)]
    [InlineData(false, 92, 2, false)]
    [InlineData(false, 91, 2, true)]
    [InlineData(false, 78, 1, true)]
    public void AutomaticDensityFitsRingsAndReservesAnyCounter(bool numbers, int width, int visible, bool compact)
    {
        var settings = new TaskbarPreferences { Style = TaskbarStyle.Ring, ShowPercentage = numbers };
        var strip = TaskbarLayout.Fit(new(0, 0, width, 40), 96, 2, settings)!.Value;
        Assert.Equal(visible, strip.VisibleCount);
        Assert.Equal(compact, strip.Compact);
        Assert.Equal(visible * strip.ItemWidth + (visible < 2 ? 38 : 0), strip.Bounds.Width);
    }

    [Fact]
    public void HidingPercentagesMakesTwoTilesFitWhereOnlyOneFitBefore()
    {
        var settings = new TaskbarPreferences { Style = TaskbarStyle.Ring };
        var gap = new PixelRect(0, 0, 92, 40);
        Assert.True(TaskbarLayout.Fit(gap, 96, 2, settings)!.Value.InlineOverflow);
        settings = settings with { ShowPercentage = false };
        Assert.Equal(2, TaskbarLayout.Fit(gap, 96, 2, settings)!.Value.VisibleCount);
        Assert.True(TaskbarLayout.Fit(new(0, 0, 77, 40), 96, 2, settings)!.Value.InlineOverflow);
    }

    [Theory]
    [InlineData(false, 920)]
    [InlineData(true, 1080)]
    public void HoverCardStaysWithinMonitorAndOutsideTheBar(bool top, int y)
    {
        var left = TaskbarLayout.Fit(new(0, 1040, 66, 40), 96, 1)!.Value;
        var right = TaskbarLayout.Fit(new(1854, 1040, 66, 40), 96, 1)!.Value;
        var frame = Frame with { AtTop = top };
        Assert.Equal(new PixelRect(0, y, 284, 120), TaskbarLayout.Detail(frame, left, 0));
        Assert.Equal(new PixelRect(1636, y, 284, 120), TaskbarLayout.Detail(frame, right, 0));
        Assert.Equal(-109, TaskbarLayout.ArrowShift(frame, left, 0));
        Assert.Equal(109, TaskbarLayout.ArrowShift(frame, right, 0));
    }

    [Theory]
    [InlineData(120, true)]
    [InlineData(144, false)]
    [InlineData(192, true)]
    public void DetailArrowTracksSecondTileAndOverflowOnNegativeMonitor(int dpi, bool top)
    {
        double scale = dpi / 96d;
        var frame = Frame with { Bounds = new(-1920, 0, 1920, 80), AtTop = top, Dpi = (uint)dpi };
        int width = (int)Math.Ceiling((2 * TaskbarLayout.TileWidth + TaskbarLayout.CounterWidth) * scale);
        var strip = new TaskbarPlacement(new(-1920, 0, width, 80), 2, false);
        foreach (int index in new[] { 0, 1, 2 })
        {
            var detail = TaskbarLayout.Detail(frame, strip, index);
            double center = detail.X + detail.Width / 2d + TaskbarLayout.ArrowShift(frame, strip, index) * scale;
            double expected = -1920 + (66 * index + (index == 2 ? 19 : 33)) * scale;
            Assert.Equal(expected, center, 6);
        }
        var edge = strip with { Bounds = new(-width, 0, width, 80) };
        Assert.InRange(TaskbarLayout.ArrowShift(frame, edge, 2), 111d, 112.5);
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void RequestedPositionStaysInsideTheSafeGapAtAnyScale(uint dpi)
    {
        var gap = new PixelRect(-1700, 0, 740, 84);
        foreach (int target in new[] { 0, 127, 500, 887, 1000 })
        {
            var compact = new TaskbarPreferences(Position: target, Density: TaskbarDensity.Compact);
            var layout = TaskbarLayout.Fit(gap, dpi, 3, compact)!.Value;
            Assert.True(layout.Compact);
            Assert.InRange(layout.Bounds.X, gap.X, gap.X + gap.Width - layout.Bounds.Width);
            Assert.InRange(TaskbarLayout.DragPosition(gap, layout.Bounds, layout.Bounds.X, 0), target - 2, target + 2);
            Assert.Equal(0, TaskbarLayout.DragPosition(gap, layout.Bounds, int.MinValue, 0));
            Assert.Equal(1000, TaskbarLayout.DragPosition(gap, layout.Bounds, int.MaxValue, 0));
            Assert.False(TaskbarLayout.Fit(gap, dpi, 3, compact with { Density = TaskbarDensity.Regular })!.Value.Compact);
        }
    }

    [Fact]
    public void SecondaryBarRequiresEvidenceOfRoomAndDoesNotCoverItsClock()
    {
        var screen = Frame with { Secondary = true, Tray = null };
        Assert.Null(TaskbarLayout.FindGap(screen, []));
        var gap = TaskbarLayout.FindGap(screen, [TaskList, new(new(400, 1040, 52, 40), "Button", true)]);
        Assert.Equal(1594, gap!.Value.X + gap.Value.Width);
        gap = TaskbarLayout.FindGap(screen, [new(new(400, 1040, 52, 40), TaskButton, true),
            new(new(1550, 1040, 50, 40), "ClockButton", true)]);
        Assert.Equal(1544, gap!.Value.X + gap.Value.Width);
    }

    [Fact]
    public void LeavingSettingsRelocksAndRestoresLastSavedPosition()
    {
        var model = new PanelViewModel();
        var edits = model.TaskbarEditor;
        int commits = 0;
        edits.Committed += _ => commits++;
        model.Navigate(settings: true);
        edits.Begin.Execute(null);
        edits.Position = 249;
        edits.Save.Execute(null);
        Assert.True(edits.Locked);
        edits.Begin.Execute(null);
        edits.Position = 970;
        model.Navigate();
        Assert.True(edits.Locked);
        Assert.Equal(249, edits.Position);
        Assert.Equal(1, commits);
    }

    [Fact]
    public void DoesNotUseSpaceReservedForAWindows10DeskBand()
    {
        var gap = TaskbarLayout.FindGap(Frame,
        [
            TaskList with { Bounds = new(200, 1040, 1000, 40) },
            new(new(200, 1040, 50, 40), "Button", true),
            new(new(1200, 1040, 400, 40), "ToolBar", false)
        ]);
        Assert.Equal(new PixelRect(256, 1040, 938, 40), gap);
    }

    [Fact]
    public void DoesNotFillAGapBetweenTwoTaskButtons()
    {
        var gap = TaskbarLayout.FindGap(Frame,
        [
            new(new(200, 1040, 50, 40), TaskButton, true),
            new(new(1300, 1040, 50, 40), TaskButton, true)
        ]);
        Assert.Equal(new PixelRect(1356, 1040, 238, 40), gap);
    }

    [Fact]
    public void MissingOrOverlappingLandmarksNeverProduceAPlacementArea()
    {
        var start = new TaskbarElement(new(0, 1040, 50, 40), "Button", true);
        var app = new TaskbarElement(new(550, 1040, 50, 40), TaskButton, true);
        Assert.Null(TaskbarLayout.FindGap(Frame, []));
        Assert.Null(TaskbarLayout.FindGap(Frame, [start]));
        Assert.Null(TaskbarLayout.FindGap(Frame, [TaskList, start]));
        Assert.Null(TaskbarLayout.FindGap(Frame with { Tray = null }, [app]));
        Assert.Null(TaskbarLayout.FindGap(Frame with { Dpi = 0 }, [app]));
        Assert.Null(TaskbarLayout.FindGap(Frame, [app with { Bounds = new(550, 1000, 50, 40) }]));
        Assert.Null(TaskbarLayout.FindGap(Frame, [app with { Bounds = new(1560, 1040, 50, 40) }]));
    }

    [Theory]
    [InlineData(96, 132, 34, 2, 2, false, 132, 32)]
    [InlineData(96, 131, 40, 2, 2, true, 116, 24)]
    [InlineData(96, 150, 32, 2, 2, true, 116, 24)]
    [InlineData(96, 58, 26, 1, 1, true, 58, 24)]
    [InlineData(96, 96, 40, 2, 1, true, 96, 24)]
    [InlineData(96, 154, 40, 3, 2, true, 154, 24)]
    [InlineData(120, 83, 50, 1, 1, false, 83, 40)]
    [InlineData(144, 300, 60, 3, 3, false, 297, 48)]
    [InlineData(144, 240, 60, 4, 2, true, 231, 36)]
    [InlineData(192, 400, 80, 3, 3, false, 396, 64)]
    public void FitRightAlignsAndCentersAtTargetDpiIncludingAnyOverflowLabel(uint dpi, int width,
        int height, int count, int visible, bool compact, int fittedWidth, int fittedHeight)
    {
        var gap = new PixelRect(-1500, -140, width, height);
        var result = TaskbarLayout.Fit(gap, dpi, count);
        Assert.NotNull(result);
        var placement = result.Value;
        Assert.Equal(visible, placement.VisibleCount);
        Assert.Equal(compact, placement.Compact);
        Assert.Equal(new PixelRect(gap.X + width - fittedWidth, gap.Y + (height - fittedHeight) / 2,
            fittedWidth, fittedHeight), placement.Bounds);
    }

    [Theory]
    [InlineData(0, 200, 40, 1)]
    [InlineData(96, 200, 40, 0)]
    [InlineData(96, 200, 25, 1)]
    [InlineData(96, 57, 40, 1)]
    [InlineData(96, 57, 40, 2)]
    [InlineData(192, 115, 80, 2)]
    [InlineData(192, 300, 51, 1)]
    public void FitRequiresEnoughRoomForOneDevice(uint dpi, int width,
        int height, int count)
    {
        Assert.Null(TaskbarLayout.Fit(new(0, 0, width, height), dpi, count));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(168)]
    [InlineData(192)]
    public void SecondDeviceCannotHideOrDisplaceTheFirstInANarrowGap(int dpi)
    {
        foreach (var style in Enum.GetValues<TaskbarStyle>())
        foreach (var density in Enum.GetValues<TaskbarDensity>())
        foreach (bool digits in new[] { true, false })
        foreach (var width in Enumerable.Range(1, dpi * 2))
        {
            var gap = new PixelRect(-750, 77, width, dpi / 2);
            var options = new TaskbarPreferences(Style: style, Density: density, ShowPercentage: digits);
            var single = TaskbarLayout.Fit(gap, (uint)dpi, 1, options);
            var pair = TaskbarLayout.Fit(gap, (uint)dpi, 2, options);
            if (single == null) { Assert.Null(pair); continue; }
            Assert.NotNull(pair);
            var strip = pair.Value;
            Assert.InRange(strip.VisibleCount, 1, 2);
            Assert.InRange(strip.Bounds.Width, 1, gap.Width);
            if (!strip.InlineOverflow) continue;
            Assert.Equal(single.Value.Bounds, strip.Bounds);
            Assert.Equal(0, TaskbarLayout.HitTest(strip, (uint)dpi, 0));
            Assert.Equal(0, TaskbarLayout.HoverTarget(strip, (uint)dpi, strip.Bounds.Width - 1, 2));
            Assert.Null(TaskbarLayout.HoverTarget(strip, (uint)dpi, strip.Bounds.Width, 2));
        }
    }
}
