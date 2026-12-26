using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop;

public sealed partial class App : System.Windows.Application, IAsyncDisposable
{
    private readonly string home = ProductLinks.DataFolder;
    private readonly PanelViewModel model = new() { ReadNotificationBlock = WindowsIntegration.GetNotificationBlock };
    private readonly DispatcherTimer poll = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly DispatcherTimer rescan = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private SingleInstance? instance;
    private LocalLog? log;
    private WindowsPlatform platform = null!;
    private DeviceMonitor monitor = null!;
    private DriverLauncher drivers = null!;
    private MainWindow? panel;
    private SettingsWriter? writer;
    private TrayService? tray;
    private TaskbarService? taskbar;
    private readonly MonitoringGate gate = new();
    private bool stopping, degradedWatch;
    private int refreshes, renderPending;
    private PollDelay nextScan;
    private bool smoke;
    private Measurement? measurement;

    // Small, mostly static windows. Avoid retaining a GPU composition device after hiding the panel.
    internal static void ConfigureRendering() =>
        System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            smoke = e.Args.Contains("--smoke");
            if (e.Args.Contains("--measure")) measurement = new Measurement();
            if (!smoke)
            {
                instance = new SingleInstance();
                bool exit = e.Args.Contains("--exit");
                if (!instance.Owner || exit)
                {
                    if (!instance.Owner && (exit || !e.Args.Contains("--background"))) instance.Signal(exit);
                    Shutdown();
                    return;
                }
                instance.Listen(exitRequested => Dispatch(exitRequested ? "exit" : "open"));
                log = new LocalLog(home);
                log.Write(LogEvent.Startup);
            }
            ConfigureRendering();
            platform = new WindowsPlatform(TimeProvider.System);
            var store = new JsonSettings(home);
            var loaded = smoke ? new LoadedSettings(new(), LoadStatus.New) : store.Load();
            monitor = new DeviceMonitor(platform.Discovery, platform.Adapters, loaded.Value, TimeProvider.System);
            drivers = new DriverLauncher(monitor.ReleaseBusAsync, monitor.RestoreBus, WindowsIntegration.OpenDriver);
            model.Theme = ThemePalette.For(loaded.Value.Theme);
            model.TransparentTaskbar = loaded.Value.TransparentTaskbar;
            model.Updates.CheckOnStartup = loaded.Value.CheckUpdatesOnStartup;
            model.Updates.MirrorAvailable = Sources.MirrorAvailable;
            model.Updates.SelectSource(Sources.Select(loaded.Value.PreferGitee));
            model.Updates.Kind = IdentifyPackage(AppContext.BaseDirectory);
            if (!smoke && loaded.Status != LoadStatus.ReadOnly)
            {
                writer = new SettingsWriter(store);
                writer.Failed += () => PostMessage("设置保存失败，当前修改仅在本次运行有效。");
                monitor.SaveRequested += writer.Schedule;
                if (loaded.Status is LoadStatus.Migrated or LoadStatus.Restored) writer.Schedule(loaded.Value);
            }
            if (!smoke && writer != null) InitializeHistory(loaded.Value);
            monitor.Fault += reason => log?.Write(LogEvent.Read, reason);
            monitor.Changed += ScheduleRender;
            model.Requested += Handle;
            tray = new TrayService(model.Theme, () => model.CanRefresh);
            if (!smoke)
            {
                taskbar = new TaskbarService(model.SetTaskbarStatus, position => model.TaskbarEditor.Position = position);
                model.TaskbarEditor.Preview += taskbar.SetPlacement;
                model.TaskbarEditor.Committed += ApplyPlacement;
                model.TaskbarEditor.Load(loaded.Value.Taskbar);
                taskbar.SetTransparent(model.TransparentTaskbar);
                model.TaskbarStyleChanged += ApplyTaskbarStyle;
                model.TaskbarColorChanged += ApplyTaskbarColor;
                model.PanelOrderChanged += ApplyPanelOrder;
            }
            model.ThemeChanged += ApplyTheme;
            tray.Requested += Dispatch;
            if (loaded.Status is LoadStatus.Restored or LoadStatus.Reset or LoadStatus.ReadOnly)
                model.Message(loaded.Status == LoadStatus.ReadOnly ? "配置版本更高或无法访问，本次不会写入。"
                    : "原始异常配置已保留，已从备份或默认值恢复。");
            if (!e.Args.Contains("--background") && !smoke) Reveal();
            if (smoke)
            {
                panel = new MainWindow(model);
                _ = new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
                _ = SmokeAsync();
                return;
            }

            SystemEvents.PowerModeChanged += PowerChanged;
            SystemEvents.SessionSwitch += SessionChanged;
            platform.Discovery.Changed += DeviceChanged;
            MaintainDiscovery(start: true);
            poll.Tick += (_, _) =>
            {
                if (gate.Paused) return;
                MaintainDiscovery(start: false);
                if (refreshes == 0 && (nextScan.Due || monitor.HasDueReads())) _ = RefreshAsync();
                else ScheduleRender();
            };
            rescan.Tick += (_, _) =>
            {
                rescan.Stop();
                if (!gate.Paused) _ = RefreshAsync();
            };
            poll.Start();
            _ = RefreshAsync();
            // Only the owning desktop instance reaches this point, including login-to-tray starts.
            if (measurement == null && model.Updates.CheckOnStartup)
                Handle("startup-update", null);
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Startup, DeviceErrors.From(ex));
            if (!smoke) MessageBox.Show("启动失败。请检查系统组件和本地配置权限。", "PeriDock");
            Shutdown(1);
        }
    }

    private void ApplyPanelOrder(PanelGroup group, IReadOnlyList<string> ids)
    {
        if (stopping) return;
        if (!monitor.TrySetPanelOrder(group, ids))
        {
            model.Message("设备列表已变化，请在同一分组内重新排序。");
            return;
        }
        if (writer == null) model.Message("设置文件只读，排序仅在本次运行有效。");
    }

    private void ApplyTaskbarColor(string id, int? color)
    {
        // The device or its settings can change while the palette is open.
        if (stopping) return;
        var card = monitor.Snapshot().FirstOrDefault(c => c.Id == id);
        if (card == null)
        {
            model.Message("设备列表已更新，请重新选择设备。");
            return;
        }
        if (card.Options.TaskbarColor == color) return;
        monitor.Configure(id, card.Options with { TaskbarColor = color });
        if (writer == null) model.Message("设置文件只读，当前颜色仅在本次运行有效。");
    }

    private void ApplyPlacement(TaskbarPreferences value)
    {
        monitor.SetTaskbar(value);
        if (writer == null) model.Message("设置只读，本次任务栏调整仅在退出前有效。");
    }

    private void ApplyTaskbarStyle(bool transparent)
    {
        taskbar?.SetTransparent(transparent);
        monitor.SetTaskbarTransparency(transparent);
        if (writer == null) model.Message("设置文件只读，任务栏样式仅在本次运行有效。");
    }

    private void ApplyTheme(ThemePalette palette)
    {
        monitor.SetTheme(palette.Id);
        var cards = monitor.Snapshot();
        tray?.SetTheme(palette, cards, gate.Paused);
        taskbar?.Update(cards, gate.Paused, palette);
        if (writer == null) model.Message("设置文件只读，当前配色仅在本次运行有效。");
    }

    private void MaintainDiscovery(bool start)
    {
        var discovery = platform.Discovery;
        bool healthy = start ? discovery.StartWatching() : discovery.MaintainWatchers();
        if (!healthy && (start || !degradedWatch)) log?.Write(LogEvent.Watcher, Failure.Unavailable);
        degradedWatch = !healthy;
        if (!discovery.HidWatchReady) monitor.RevokePreviews();
    }

    private async Task SmokeAsync()
    {
        int code = 0;
        try
        {
            await monitor.RefreshAsync();
            Render();
            panel!.Measure(new Size(430, 570));
            panel.Arrange(new Rect(0, 0, 430, 570));
            panel.UpdateLayout();
            if (monitor.BluetoothError != Failure.None || monitor.UsbError != Failure.None) code = 2;
        }
        catch (Exception ex) { code = ex.HResult == 0 ? 1 : ex.HResult; }
        await StopAsync(code);
    }

    private void ScheduleRender()
    {
        if (Interlocked.Exchange(ref renderPending, 1) == 0)
            Dispatcher.InvokeAsync(() =>
            {
                Interlocked.Exchange(ref renderPending, 0);
                if (!stopping) Render();
            }, DispatcherPriority.Background);
    }

    private void Render()
    {
        var (now, cards, order, days) = !smoke && !gate.Paused && tray is not null
            ? monitor.ReviewReminders(tray.Notifications) : monitor.Capture();
        if (history != null && history.Observe(cards, now, days)) PublishHistory(history.Snapshot());
        if (smoke || panel?.IsVisible == true) model.Display(cards, now, order == ListOrder.Custom);
        tray?.Update(cards, gate.Paused);
        taskbar?.Update(cards, gate.Paused, model.Theme);
        measurement?.Sample(cards, gate.Paused);
    }

    private async Task RefreshAsync(bool force = false, string? id = null)
    {
        if (stopping || gate.Paused) return;
        refreshes++;
        model.Working(true);
        try
        {
            await monitor.RefreshAsync(force, id);
            bool needsFallback = degradedWatch || monitor.BluetoothError != Failure.None || monitor.UsbError != Failure.None;
            nextScan = new(TimeProvider.System, TimeSpan.FromMinutes(needsFallback ? 1 : 4));
            if (monitor.BluetoothError != Failure.None || monitor.UsbError != Failure.None)
            {
                string area = monitor.BluetoothError != Failure.None ? "蓝牙" : "USB";
                model.Message($"{area} 枚举失败，其他通道仍可用。可稍后重试。");
            }
            else if (force) model.Message("已重新检查连接状态。");
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Scan, DeviceErrors.From(ex));
            model.Message("设备刷新失败，请稍后重试。");
        }
        finally
        {
            refreshes--;
            model.Working(refreshes > 0);
            if (!stopping) ScheduleRender();
        }
    }

    private void PostMessage(string text) => Dispatcher.InvokeAsync(() => { if (!stopping) model.Message(text); });
    private void Dispatch(string action, string? id = null) => Dispatcher.InvokeAsync(() => Handle(action, id));
    private void Reveal()
    {
        if (panel == null)
        {
            panel = new MainWindow(model);
            panel.Activated += (_, _) => model.RefreshNotificationBlock();
            if (measurement is { } metrics)
                panel.IsVisibleChanged += (_, e) =>
                {
                    metrics.SetPanelVisible((bool)e.NewValue);
                    ScheduleRender();
                };
        }
        bool opening = !panel.IsVisible;
        if (opening)
        {
            var state = monitor.Capture();
            model.Display(state.Cards, state.CapturedAt, state.Order == ListOrder.Custom);
        }
        panel.Reveal();
        if (opening && model.Home && !model.Manage && !gate.Paused && refreshes == 0 &&
            monitor.RequestVisibleLinkChecks()) _ = RefreshAsync();
    }

    private void DeviceChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (stopping || gate.Paused) return;
        rescan.Stop();
        rescan.Start();
    });

    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.Suspend or PowerModes.Resume) Dispatch(e.Mode == PowerModes.Suspend ? "sleep" : "wake");
    }

    private void SessionChanged(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) Dispatch("lock");
        if (e.Reason == SessionSwitchReason.SessionUnlock) Dispatch("unlock");
    }

    private async Task StopAsync(int code = 0)
    {
        if (stopping) return;
        try { await DisposeAsync(); }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shutdown, DeviceErrors.From(ex));
            code = 1;
        }
        Shutdown(code);
    }

    public async ValueTask DisposeAsync()
    {
        if (stopping) return;
        stopping = true;
        model.Updates.Cancel();
        updateHttp.Dispose();
        poll.Stop();
        rescan.Stop();
        if (!smoke)
        {
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.SessionSwitch -= SessionChanged;
        }
        if (platform is not null) platform.Discovery.Changed -= DeviceChanged;
        if (monitor is not null) monitor.Changed -= ScheduleRender;
        model.ThemeChanged -= ApplyTheme;
        if (taskbar != null)
        {
            model.TaskbarEditor.Preview -= taskbar.SetPlacement;
            model.TaskbarEditor.Committed -= ApplyPlacement;
            model.TaskbarStyleChanged -= ApplyTaskbarStyle;
            model.TaskbarColorChanged -= ApplyTaskbarColor;
            model.PanelOrderChanged -= ApplyPanelOrder;
            taskbar.Dispose();
        }
        tray?.Dispose();
        if (panel is not null)
        {
            panel.AllowClose = true;
            panel.Close();
        }
        try
        {
            if (monitor is not null) await monitor.DisposeAsync().ConfigureAwait(false);
            else if (platform is not null) await platform.Discovery.DisposeAsync().ConfigureAwait(false);
            if (!model.Updates.Pending.IsCompleted)
                await model.Updates.Pending.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (writer != null) await writer.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                if (historyWriter != null) await historyWriter.DisposeAsync().ConfigureAwait(false);
            }
        }
        log?.Write(LogEvent.Shutdown);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Logoff or a startup failure can skip the regular Exit command. Bound fallback cleanup.
        try
        {
            if (!stopping && !DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)))
                log?.Write(LogEvent.Shutdown, Failure.Timeout);
        }
        catch (Exception ex) { log?.Write(LogEvent.Shutdown, DeviceErrors.From(ex)); }
        finally
        {
            instance?.Dispose();
            base.OnExit(e);
        }
    }
}
