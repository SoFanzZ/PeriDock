using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PeriDock.Application;
using PeriDock.Application.Services;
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
    private readonly DispatcherTimer confirmation = new(DispatcherPriority.Background);
    private readonly DispatcherTimer receiverCheck = new(DispatcherPriority.Background);
    private bool checkingReceivers;
    private readonly DispatcherTimer wakeRetry = new(DispatcherPriority.Background);
    private readonly ReceiverWakeListener wakeListener = new(ReceiverWakeWindow.Create);
    private readonly DispatcherTimer bindingExpiry = new() { Interval = DeviceMonitor.UndoInterval };
    private SingleInstance? instance;
    private LocalLog? log;
    private WindowsPlatform platform = null!;
    private DeviceMonitor monitor = null!;
    private DriverLauncher drivers = null!;
    private MainWindow? panel;
    private SettingsWriter? writer;
    private TrayService? tray;
    private TaskbarGroup? taskbar;
    private readonly MonitoringGate gate = new();
    private bool stopping, degradedWatch;
    private int refreshes;
    private readonly PendingSnapshots pendingSnapshots = new();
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
            bool uiOnly = e.Args.Contains("--smoke-ui");
            smoke = uiOnly || e.Args.Contains("--smoke");
            if (uiOnly)
            {
                // Before the instance gate, logging, settings, tray, hardware
                // platform and update checks. This path cannot signal another app.
                ConfigureRendering();
                _ = SmokeAsync(uiOnly: true);
                return;
            }
            if (!smoke) measurement = Measurement.FromArguments(e.Args);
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
                if (measurement == null)
                {
                    log = new LocalLog(home);
                    log.Write(LogEvent.Startup);
                }
            }
            ConfigureRendering();
            platform = new WindowsPlatform(TimeProvider.System, measurement?.Traffic);
            var store = new JsonSettings(home);
            var loaded = smoke ? new LoadedSettings(new(), LoadStatus.New) :
                measurement == null ? store.Load() : store.LoadSnapshot();
            monitor = new DeviceMonitor(platform.Discovery, platform.Adapters, loaded.Value, TimeProvider.System,
                automaticReadReady: smoke || measurement is { Normal: false } ? null : () => platform.Discovery.HidWatchReady);
            drivers = new DriverLauncher(monitor.TryHandoffAsync, WindowsIntegration.OpenDriver);
            model.Theme = ThemePalette.For(loaded.Value.Theme);
            model.ApplyContrast(ContrastColors.Current);
            model.TransparentTaskbar = loaded.Value.TransparentTaskbar;
            model.SetGamepads(loaded.Value.GamepadsEnabled);
            model.SetAutomaticReading(loaded.Value.AutomaticReading, loaded.Status != LoadStatus.ReadOnly);
            model.SetReminderDefaults(loaded.Value.Reminders);
            model.RestoreSections(loaded.Value.Expansion);
            model.ReadRememberedConnections = monitor.RememberedConnections;
            model.InitializeAssociationPrompts(loaded.Value);
            model.UsbSearch = monitor;
            bindingExpiry.Tick += ExpireBinding;
            model.Updates.CheckOnStartup = loaded.Value.CheckUpdatesOnStartup;
            model.Updates.MirrorAvailable = Sources.MirrorAvailable;
            model.Updates.SelectSource(Sources.Select(loaded.Value.PreferGitee));
            model.Updates.Kind = IdentifyPackage(AppContext.BaseDirectory);
            if (!smoke && measurement == null && loaded.Status != LoadStatus.ReadOnly)
            {
                writer = new SettingsWriter(store);
                writer.Failed += () => PostMessage("设置保存失败，当前修改仅在本次运行有效。");
                monitor.SaveRequested += writer.Schedule;
                if (loaded.Status is LoadStatus.Migrated or LoadStatus.Restored or LoadStatus.Reset) writer.Schedule(loaded.Value);
            }
            if (!smoke && writer != null) InitializeHistory(loaded.Value);
            monitor.Fault += reason => log?.Write(LogEvent.Read, reason);
            monitor.SnapshotRequested += ScheduleSnapshot;
            model.Requested += Handle;
            model.DriverRequested += HandleDriver;
            model.PreviewRequested += HandlePreview;
            model.InspectionRequested += HandleInspection;
            tray = new TrayService(model.Theme, () => model.CanRefresh);
            if (!smoke)
            {
                if (measurement == null) InitializeGlance(loaded.Value);
                taskbar = new TaskbarGroup(model.SetTaskbarStatus, position => model.TaskbarEditor.Position = position,
                    ReadHoverHistory);
                model.TaskbarEditor.Preview += taskbar.SetPlacement;
                model.TaskbarEditor.Committed += ApplyPlacement;
                model.TaskbarEditor.Load(loaded.Value.Taskbar);
                taskbar.SetTransparent(model.TransparentTaskbar);
                model.TaskbarStyleChanged += ApplyTaskbarStyle;
                model.TaskbarColorChanged += ApplyTaskbarColor;
                model.IconChanged += ApplyDeviceIcon;
                model.PanelOrderChanged += ApplyPanelOrder;
                model.PanelExpansionChanged += monitor.DesktopSettings.SetPanelExpansion;
            }
            model.ThemeChanged += ApplyTheme;
            tray.Requested += Dispatch;
            if (loaded.Status is LoadStatus.Restored or LoadStatus.Reset or LoadStatus.ReadOnly)
                model.Message(loaded.Status switch
                {
                    LoadStatus.ReadOnly => "配置版本更高或无法访问。设置只读，自动试读和更新检查已关闭。",
                    LoadStatus.Restored => "已从备份恢复。请重新选择需要记住的连接。自动试读、历史采集、手柄发现、全局快捷键和自动检查更新需重新开启。",
                    _ => "已保留损坏的配置。自动试读和自动检查更新保持关闭，请重新核对设备设置。"
                });
            if (!e.Args.Contains("--background") && !smoke) Reveal();
            if (smoke)
            {
                _ = SmokeAsync(uiOnly: false);
                return;
            }

            SystemEvents.PowerModeChanged += PowerChanged;
            SystemEvents.SessionSwitch += SessionChanged;
            SystemEvents.UserPreferenceChanged += SystemAppearanceChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaysChanged;
            platform.Discovery.Changed += DeviceChanged;
            MaintainDiscovery(start: true);
            poll.Tick += (_, _) =>
            {
                if (!stopping && panel?.RetireIfIdle() == true) panel = null;
                if (gate.Paused || stopping) return;
                MaintainDiscovery(start: false);
                if (refreshes == 0 && (nextScan.Due || monitor.HasDueReads())) _ = RefreshAsync();
                else ScheduleSnapshot();
            };
            rescan.Tick += (_, _) =>
            {
                rescan.Stop();
                if (!gate.Paused) _ = RefreshAsync();
            };
            confirmation.Tick += OnConfirmation;
            receiverCheck.Tick += OnReceiverCheck;
            wakeRetry.Tick += OnWakeRetry;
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

    private void ApplyTaskbarColor(string id, int? color) =>
        ApplyDeviceAppearance(id, DeviceEdit.Color(color));

    private void ApplyDeviceIcon(string id, DeviceIcon icon) =>
        ApplyDeviceAppearance(id, DeviceEdit.Icon(icon));

    private void ApplyDeviceAppearance(string id, DeviceEdit change)
    {
        if (stopping) return;
        try
        {
            if (!ApplyDeviceEdit(id, change)) return;
        }
        catch (DeviceCapacityException)
        {
            Dispatcher.InvokeAsync(() => { if (!stopping) model.RejectCapacity(id); });
            return;
        }
        if (writer == null) model.Message("设置文件只读，当前外观仅在本次运行有效。");
    }

    private void ApplyPlacement(TaskbarPreferences value)
    {
        monitor.DesktopSettings.SetTaskbar(value);
        if (writer == null) model.Message("设置只读，本次任务栏调整仅在退出前有效。");
    }

    private void ApplyTaskbarStyle(bool transparent)
    {
        taskbar?.SetTransparent(transparent);
        monitor.DesktopSettings.SetTaskbarTransparency(transparent);
        if (writer == null) model.Message("设置文件只读，任务栏样式仅在本次运行有效。");
    }

    private void ApplyTheme(ThemePalette palette)
    {
        monitor.DesktopSettings.SetTheme(palette.Id);
        var cards = monitor.Snapshot();
        tray?.SetTheme(palette, cards, gate.Paused);
        taskbar?.Update(cards, gate.Paused, model.DisplayTheme);
        if (writer == null) model.Message("设置文件只读，当前配色仅在本次运行有效。");
    }

    private void OnDisplaysChanged(object? sender, EventArgs e) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (stopping) return;
            model.TaskbarEditor.RefreshDisplays();
            taskbar?.RefreshDisplays();
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    private void SystemAppearanceChanged(object sender, UserPreferenceChangedEventArgs e) =>
        Dispatcher.InvokeAsync(() =>
        {
            // Process after WPF has invalidated cached SystemColors. No hardware
            // refresh or write to preferences is needed for a system appearance change.
            if (!stopping && model.ApplyContrast(ContrastColors.Current))
                taskbar?.Update(monitor.Snapshot(), gate.Paused, model.DisplayTheme);
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    private void MaintainDiscovery(bool start)
    {
        var discovery = platform.Discovery;
        bool healthy = start ? discovery.StartWatching() : discovery.MaintainWatchers();
        if (!healthy && (start || !degradedWatch)) log?.Write(LogEvent.Watcher, Failure.Unavailable);
        degradedWatch = !healthy;
        if (!discovery.HidWatchReady) monitor.RevokePreviews();
    }

    private async Task SmokeAsync(bool uiOnly)
    {
        int code = 0;
        try
        {
            panel = new MainWindow(model);
            panel.IsVisibleChanged += (_, e) => { if (!(bool)e.NewValue) model.CloseEarbudPreview(); };
            _ = new System.Windows.Interop.WindowInteropHelper(panel).EnsureHandle();
            if (uiOnly)
            {
                await Dispatcher.Yield(DispatcherPriority.Loaded);
                CheckViews(panel, model);
            }
            else
            {
                await monitor.RefreshAsync();
                ProcessSnapshot();
                LayoutSmoke((FrameworkElement)panel.Content, 430);
                if (monitor.BluetoothError != Failure.None || monitor.UsbError != Failure.None) code = 2;
            }
        }
        catch (Exception ex) { code = ex.HResult == 0 ? 1 : ex.HResult; }
        await StopAsync(code);
    }

    internal static void CheckViews(MainWindow window, PanelViewModel view)
    {
        view.Working(false);
        var content = (FrameworkElement)window.Content;
        LayoutSmoke(content, 345);
        view.Navigate(settings: true);
        LayoutSmoke(content, 430);
        foreach (FrameworkElement element in new FrameworkElement[] { new GlanceView(), new TaskbarStrip(), new TaskbarDetail() })
        {
            element.Resources = view.DisplayTheme.CreateResources();
            LayoutSmoke(element, 336);
        }
    }

    private static void LayoutSmoke(FrameworkElement element, int width)
    {
        var size = new Size(width, 570);
        // A hidden window has no regular render pass. A template can invalidate
        // the first measure when its child controls are materialized.
        for (int pass = 0; pass < 2; pass++)
        {
            element.Measure(size);
            element.Arrange(new Rect(size));
            element.UpdateLayout();
        }
        if (!element.IsArrangeValid || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            throw new InvalidOperationException($"Could not lay out {element.GetType().Name} ({width}).");
    }

    private void ScheduleSnapshot(SnapshotReason reason = SnapshotReason.Monitoring)
    {
        if (!pendingSnapshots.Request(reason)) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (pendingSnapshots.Take() is { } next && !stopping) ProcessSnapshot(next);
        }, DispatcherPriority.Background);
    }

    private void OnWakeRetry(object? sender, EventArgs e) => UpdateWakeWindow();

    private void UpdateWakeWindow(bool retry = false)
    {
        wakeRetry.Stop();
        var targets = !smoke && !stopping && !gate.Paused && measurement is not { Normal: false }
            ? monitor.ReceiverActivityTargets() : [];
        long now = Environment.TickCount64;
        wakeListener.Update(targets, now, QueueWake, retry);
        monitor.SetReceiverListenerFailures(wakeListener.MouseUnavailable, wakeListener.KeyboardUnavailable);
        if (wakeListener.RetryAt is not long deadline) return;
        wakeRetry.Interval = TimeSpan.FromMilliseconds(Math.Max(16, deadline - now));
        wakeRetry.Start();
    }

    private void QueueWake(int token, ReceiverWakeTarget target, uint timestamp) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (stopping || gate.Paused || !wakeListener.IsCurrent(token, target)) return;
            if (monitor.RequestReceiverWake(target, ReceiverActivity.QueueAge(timestamp)))
            {
                measurement?.AcceptWakeHint();
                ScheduleReceiverCheck();
            }
            UpdateWakeWindow();
        });

    private void ScheduleReceiverCheck() => ScheduleReceiverCheck(monitor.NextReceiverCheckDelay());

    private void ScheduleReceiverCheck(TimeSpan? remaining)
    {
        receiverCheck.Stop();
        if (smoke || stopping || gate.Paused || checkingReceivers || remaining is not { } delay) return;
        receiverCheck.Interval = TimeSpan.FromMilliseconds(Math.Max(16, Math.Ceiling(delay.TotalMilliseconds)));
        receiverCheck.Start();
    }

    private async void OnReceiverCheck(object? sender, EventArgs args)
    {
        receiverCheck.Stop();
        if (stopping || gate.Paused || checkingReceivers) return;
        checkingReceivers = true;
        try
        {
            bool idle = WindowsIntegration.SessionIdle(out uint? age);
            // A busy session is ambiguous. Only corroborate a quiet pointer
            // if Windows saw other activity inside the observed interval.
            await monitor.CheckReceiverLinksAsync(idle,
                age <= 2000 ? wakeListener.QuietPointers(Environment.TickCount64) : null);
        }
        catch (Exception ex) { log?.Write(LogEvent.Scan, DeviceErrors.From(ex)); }
        finally
        {
            checkingReceivers = false;
            UpdateWakeWindow();
            ScheduleReceiverCheck();
            // Re-arming alone does not publish a reading. Refresh a visible
            // cooldown only when its exact receiver is now listening again.
            if (panel?.IsVisible == true && model.Rows.Any(row =>
                row.Card.Active is { ActivityCooling: true, Error: Failure.Pending or Failure.Timeout }
                    or { ActivityCooling: true, ReadStage: ReadStage.SoftwareConflict } &&
                wakeListener.IsArmed(row.PreviewChange.Session)))
                ScheduleSnapshot(SnapshotReason.Presentation);
        }
    }

    private async void OnConfirmation(object? sender, EventArgs args)
    {
        confirmation.Stop();
        if (stopping || gate.Paused) return;
        try
        {
            if (!platform.Discovery.HidWatchReady) monitor.RevokePreviews();
            await monitor.ConfirmPendingAsync();
        }
        catch (Exception ex) { log?.Write(LogEvent.Scan, DeviceErrors.From(ex)); }
        finally { if (!stopping) ScheduleSnapshot(); }
    }

    private void ProcessSnapshot(SnapshotReason reason = SnapshotReason.Monitoring)
    {
        var result = SnapshotProcessor.Process(monitor, reason, !smoke && !gate.Paused,
            tray?.Notifications, model.HistoryIdle ? history : null);
        if (result.Schedule is { } schedule) ApplySchedule(schedule);
        if (result.HistoryWrite is { } archive) PublishHistory(archive);
        Present(result.State);
    }

    private void ApplySchedule(MonitorSchedule schedule)
    {
        UpdateWakeWindow();
        ScheduleReceiverCheck(schedule.ReceiverCheck);
        confirmation.Stop();
        if (!smoke && !gate.Paused && schedule.Confirmation is { } delay)
        {
            confirmation.Interval = TimeSpan.FromMilliseconds(Math.Max(16, Math.Ceiling(delay.TotalMilliseconds)));
            confirmation.Start();
        }
    }

    private void Present(DeviceSnapshot state)
    {
        var cards = state.Cards;
        if (smoke || panel?.IsVisible == true) DisplayPanel(state);
        tray?.Update(cards, gate.Paused);
        taskbar?.Update(cards, gate.Paused, model.DisplayTheme);
        if (glance?.Visible == true) DisplayGlance(cards);
        measurement?.Sample(cards, gate.Paused);
    }

    private void DisplayPanel(DeviceSnapshot state)
    {
        model.SyncAutomaticReading(state.AutomaticReading);
        model.Display(state.Cards, state.CapturedAt, state.Order == ListOrder.Custom, usbMatches: state.UsbMatches);
    }

    private async Task RefreshAsync(bool force = false, string? id = null, string? success = null,
        string? restoredBus = null, string? channel = null)
    {
        if (stopping || gate.Paused) return;
        refreshes++;
        model.Working(true);
        try
        {
            var before = force && success == null && restoredBus == null ? monitor.Snapshot() : null;
            var result = await monitor.RefreshAsync(force, id, channel);
            if (stopping || gate.Paused || !result.Completed) return;
            if (force && wakeListener.RetryAt.HasValue) UpdateWakeWindow(retry: true);
            bool scanError = monitor.BluetoothError != Failure.None || monitor.UsbError != Failure.None ||
                monitor.GamepadError != Failure.None;
            bool needsFallback = degradedWatch || scanError;
            nextScan = new(TimeProvider.System, TimeSpan.FromMinutes(needsFallback ? 1 : 4));
            if (scanError)
            {
                string area = monitor.BluetoothError != Failure.None ? "蓝牙" : monitor.UsbError != Failure.None ? "USB" : "手柄";
                model.Message($"{area} 枚举失败，其他通道仍可用。可稍后重试。");
            }
            else if (restoredBus != null && (model.Selected?.Id == id || model.Home))
                model.Message(ViewModels.RefreshFeedback.AfterRestore(monitor.Snapshot(), restoredBus));
            else if (before != null && (id == null || model.Selected?.Id == id || model.Home))
                model.Message(ViewModels.RefreshFeedback.Describe(before, monitor.Snapshot(), id, result));
            else if (success != null && model.Selected?.Id == id) model.Message(success);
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
            if (!stopping) ScheduleSnapshot();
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
                    ScheduleSnapshot(SnapshotReason.Presentation);
                };
        }
        bool opening = !panel.IsVisible;
        if (opening) DisplayPanel(monitor.Capture());
        panel.Reveal();
        if (opening && model.Home && !model.Manage && !gate.Paused && refreshes == 0 &&
            monitor.RequestVisibleLinkChecks()) _ = RefreshAsync();
    }

    private void DeviceChanged() => Dispatcher.InvokeAsync(() =>
    {
        if (stopping || gate.Paused) return;
        // Keep the first deadline even during a stream of device notifications.
        if (!rescan.IsEnabled) rescan.Start();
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
        model.CloseEarbudPreview();
        model.GlanceRequested -= ChangeGlance;
        model.PreviewRequested -= HandlePreview;
        model.InspectionRequested -= HandleInspection;
        model.DriverRequested -= HandleDriver;
        model.Requested -= Handle;
        model.GlanceSecondsChanged -= ChangeGlanceSeconds;
        registration?.Dispose();
        glance?.Dispose();
        model.Updates.Cancel();
        model.ReadRememberedConnections = null;
        updateHttp.Dispose();
        poll.Stop();
        rescan.Stop();
        confirmation.Stop();
        confirmation.Tick -= OnConfirmation;
        receiverCheck.Stop();
        receiverCheck.Tick -= OnReceiverCheck;
        wakeRetry.Stop();
        wakeRetry.Tick -= OnWakeRetry;
        wakeListener.Dispose();
        bindingExpiry.Stop();
        bindingExpiry.Tick -= ExpireBinding;
        if (!smoke)
        {
            SystemEvents.PowerModeChanged -= PowerChanged;
            SystemEvents.SessionSwitch -= SessionChanged;
            SystemEvents.UserPreferenceChanged -= SystemAppearanceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged;
        }
        if (platform is not null) platform.Discovery.Changed -= DeviceChanged;
        if (monitor is not null)
        {
            monitor.SnapshotRequested -= ScheduleSnapshot;
            model.PanelExpansionChanged -= monitor.DesktopSettings.SetPanelExpansion;
        }
        model.ThemeChanged -= ApplyTheme;
        if (taskbar != null)
        {
            model.TaskbarEditor.Preview -= taskbar.SetPlacement;
            model.TaskbarEditor.Committed -= ApplyPlacement;
            model.TaskbarStyleChanged -= ApplyTaskbarStyle;
            model.TaskbarColorChanged -= ApplyTaskbarColor;
            model.IconChanged -= ApplyDeviceIcon;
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
