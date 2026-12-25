using System.Windows.Automation;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

internal static class TaskbarLocator
{
    // Run on a background MTA. Only cache geometry, class and role within the taskbar.
    // Never enumerate desktop windows or ask Explorer for button titles.
    internal static PixelRect? FindGap(TaskbarFrame frame)
    {
        var root = AutomationElement.FromHandle(frame.Handle);
        var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        using var active = cache.Activate();
        var nodes = root.FindAll(TreeScope.Descendants, Condition.TrueCondition);
        var elements = new List<TaskbarElement>(nodes.Count);
        foreach (AutomationElement node in nodes)
        {
            var info = node.Cached;
            var r = info.BoundingRectangle;
            if (info.IsOffscreen || r.IsEmpty || !double.IsFinite(r.Width) || !double.IsFinite(r.Height)) continue;
            int x = (int)Math.Floor(r.X), y = (int)Math.Floor(r.Y);
            var bounds = new PixelRect(x, y, (int)Math.Ceiling(r.Right) - x, (int)Math.Ceiling(r.Bottom) - y);
            var type = info.ControlType;
            bool actionable = type != ControlType.Pane && type != ControlType.ToolBar && type != ControlType.Group &&
                type != ControlType.Window && type != ControlType.List;
            elements.Add(new(bounds, info.ClassName ?? "", actionable));
        }
        return TaskbarLayout.FindGap(frame, elements);
    }
}
