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
    [InlineData(false, 920)]
    [InlineData(true, 1080)]
    public void HoverCardStaysWithinMonitorAndOutsideTheBar(bool top, int y)
    {
        var left = TaskbarLayout.Fit(new(0, 1040, 66, 40), 96, 1)!.Value;
        var right = TaskbarLayout.Fit(new(1854, 1040, 66, 40), 96, 1)!.Value;
        var frame = Frame with { AtTop = top };
        Assert.Equal(new PixelRect(0, y, 284, 120), TaskbarLayout.Detail(frame, left, 0));
        Assert.Equal(new PixelRect(1636, y, 284, 120), TaskbarLayout.Detail(frame, right, 0));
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
    [InlineData(96, 95, 40, 2)]
    [InlineData(192, 191, 80, 2)]
    [InlineData(192, 300, 51, 1)]
    public void FitRequiresEnoughRoomForOneDeviceAndAnyNecessaryOverflowLabel(uint dpi, int width,
        int height, int count)
    {
        Assert.Null(TaskbarLayout.Fit(new(0, 0, width, height), dpi, count));
    }
}
