using System.Windows.Threading;
using Forms = System.Windows.Forms;
using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

// Derive the summary from the current strips. Removed displays and failures
// from a previous selection must never contribute to the next status.
internal readonly record struct TaskbarDisplayStatus(string Detail, string? Issue = null)
{
    internal static readonly TaskbarDisplayStatus Locating = new("正在定位任务栏…", "正在定位");
    internal static readonly TaskbarDisplayStatus Unavailable =
        new("所选屏幕的任务栏暂不可用。需要可见的横向任务栏，恢复后自动显示。", "任务栏不可用");
    internal static readonly TaskbarDisplayStatus NoSpace =
        new("暂未找到安全空位，任务栏有空间后会自动显示。", "空间不足");
    internal static readonly TaskbarDisplayStatus SlowExplorer =
        new("系统任务栏响应较慢，已暂停显示并自动重试。", "任务栏响应慢");

    internal static string Summary(TaskbarDisplayStatus main,
        IReadOnlyList<(string Name, TaskbarDisplayStatus Status)> mirrors)
    {
        if (mirrors.Count == 0) return main.Detail;
        var issues = new List<string>();
        if (main.Issue != null) issues.Add("主屏" + main.Issue);
        bool identical = true;
        foreach (var (name, state) in mirrors)
        {
            if (state != main) identical = false;
            if (state.Issue != null)
            {
                string label = mirrors.Count == 1 ? "副屏" : $"屏幕 {name[11..]} ";
                issues.Add(label + state.Issue);
            }
        }
        int total = mirrors.Count + 1;
        string count = $"已在 {total - issues.Count}/{total} 个屏幕显示。";
        if (issues.Count != 0) return count + string.Join("，", issues) + "。";
        return count + (identical ? main.Detail : "各屏按可用空间显示，悬停可查看详情。");
    }
}

// One selection, one expiry timer and no extra device work across displays.
// Each strip still verifies its own Explorer gap and DPI.
internal sealed class TaskbarGroup : IDisposable
{
    private readonly TaskbarPresence presence = new();
    private readonly TaskbarService main;
    private readonly Dictionary<string, TaskbarService> mirrors = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer expiry = new(DispatcherPriority.Background);
    private readonly Action<string> status;
    private readonly Action<int> moved;
    private readonly Func<TaskbarDevice, ViewModels.Trend?> history;
    private IReadOnlyList<TaskbarDevice> selection = [];
    private ThemePalette? theme;
    private TaskbarPreferences settings = new();
    private bool transparent, unlocked, disposed;

    internal TaskbarGroup(Action<string> report, Action<int> reposition, Func<TaskbarDevice, ViewModels.Trend?> read)
    {
        status = report;
        moved = reposition;
        history = read;
        main = new(ReportStatus, moved, history);
        expiry.Tick += Expire;
    }

    private void ReportStatus()
    {
        if (disposed || selection.Count == 0) return;
        status(mirrors.Count == 0 ? main.Status.Detail :
            TaskbarDisplayStatus.Summary(main.Status, mirrors.Select(p => (p.Key, p.Value.Status)).ToArray()));
    }

    internal void SetPlacement(TaskbarPreferences value, bool editing)
    {
        if (disposed || !value.IsValid) return;
        bool changed = value.MirrorDisplays != settings.MirrorDisplays;
        bool clear = value.HideDisconnectedImmediately && !settings.HideDisconnectedImmediately;
        settings = value;
        unlocked = editing;
        if (clear)
        {
            presence.Select([], true, false, 0);
            expiry.Stop();
            if (selection.Any(d => d.WaitingForLink))
            {
                selection = selection.Where(d => !d.WaitingForLink).ToArray();
                Display();
            }
        }
        if (changed && !value.MirrorDisplays) RefreshDisplays();
        main.SetPlacement(value.MirrorDisplays ? value with { Display = null } : value, editing);
        if (changed && value.MirrorDisplays) RefreshDisplays();
        else foreach (var (name, mirror) in mirrors)
            mirror.SetPlacement(value with { Display = name }, editing);
    }

    internal static string[] SecondaryDisplays(IEnumerable<(string Name, bool Primary)> screens) =>
        screens.Where(s => !s.Primary && s.Name != null && new TaskbarPreferences(s.Name).IsValid)
            .Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal void RefreshDisplays()
    {
        if (disposed) return;
        string[] names = settings.MirrorDisplays && (selection.Count != 0 || mirrors.Count != 0) ?
            SecondaryDisplays(Forms.Screen.AllScreens.Select(s => (s.DeviceName, s.Primary))) : [];
        foreach (var (name, mirror) in mirrors)
            if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                mirror.Dispose();
                mirrors.Remove(name);
            }
        if (selection.Count == 0) return;
        foreach (var name in names)
        {
            if (mirrors.ContainsKey(name)) continue;
            var service = new TaskbarService(ReportStatus, moved, history);
            mirrors.Add(name, service);
            service.SetPlacement(settings with { Display = name }, unlocked);
            service.SetTransparent(transparent);
            service.Update(selection, theme!);
        }
        ReportStatus();
    }

    internal void HistoryChanged(bool clear = false)
    {
        main.HistoryChanged(clear);
        foreach (var mirror in mirrors.Values) mirror.HistoryChanged(clear);
    }

    internal void SetTransparent(bool value)
    {
        transparent = value;
        main.SetTransparent(value);
        foreach (var mirror in mirrors.Values) mirror.SetTransparent(value);
    }

    internal void Update(IReadOnlyList<DeviceCard> cards, bool paused, ThemePalette palette)
    {
        if (disposed) return;
        bool wasEmpty = selection.Count == 0;
        selection = presence.Select(cards, paused, !settings.HideDisconnectedImmediately, Environment.TickCount64);
        theme = palette;
        if (wasEmpty && selection.Count > 0 && settings.MirrorDisplays) RefreshDisplays();
        Display(paused ? "监控已暂停，任务栏电量已收起。" :
            selection.Count == 0 && cards.Any(c => c.Options.ShowOnTaskbar && !c.Options.Hidden && c.Online)
                ? "已选设备暂无有效电量，收到后会自动显示。" : null);
        if (wasEmpty && selection.Count != 0) ReportStatus();
    }

    private void Expire(object? sender, EventArgs args)
    {
        if (disposed) return;
        selection = presence.Expire(selection, Environment.TickCount64);
        Display();
    }

    private void Display(string? emptyStatus = null)
    {
        expiry.Stop();
        if (presence.NextExpiry is long end)
        {
            expiry.Interval = TimeSpan.FromMilliseconds(Math.Max(1, end - Environment.TickCount64));
            expiry.Start();
        }
        main.Update(selection, theme!);
        // Stop overlay timers but retain each screen's bounded Explorer scan
        // queue while devices repeatedly fall asleep and wake up.
        foreach (var mirror in mirrors.Values) mirror.Update(selection, theme!);
        if (selection.Count == 0) status(emptyStatus ?? "等待已选设备上线并提供有效电量。");
    }

    public void Dispose()
    {
        disposed = true;
        expiry.Stop();
        expiry.Tick -= Expire;
        main.Dispose();
        foreach (var mirror in mirrors.Values) mirror.Dispose();
        mirrors.Clear();
        selection = [];
    }
}
