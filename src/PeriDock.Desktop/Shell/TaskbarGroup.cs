using System.Windows.Threading;
using Forms = System.Windows.Forms;
using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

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
        main = new(report, moved, history);
        expiry.Tick += Expire;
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
            var service = new TaskbarService(static _ => { }, moved, history);
            mirrors.Add(name, service);
            service.SetPlacement(settings with { Display = name }, unlocked);
            service.SetTransparent(transparent);
            service.Update(selection, theme!);
        }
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
