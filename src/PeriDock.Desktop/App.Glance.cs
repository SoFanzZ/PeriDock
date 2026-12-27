using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Desktop;

public partial class App
{
    private GlanceRegistration? registration;
    private GlanceOverlay? glance;

    private void InitializeGlance(Preferences settings)
    {
        registration = new GlanceRegistration(() => Dispatch("glance"));
        model.GlanceRequested += ChangeGlance;
        model.SetGlanceSeconds(settings.GlanceSeconds);
        model.GlanceSecondsChanged += ChangeGlanceSeconds;
        model.ReportShortcut(settings.GlanceKey, registration.TrySelect(settings.GlanceKey));
    }

    private void ChangeGlanceSeconds(int seconds)
    {
        if (stopping) return;
        monitor.DesktopSettings.SetGlanceSeconds(seconds);
        if (writer == null) model.Message("设置为只读，速览时长仅在本次运行有效。");
    }

    private void ChangeGlance(GlanceShortcut choice)
    {
        if (stopping || registration == null) return;
        bool accepted = registration.TrySelect(choice);
        if (accepted)
        {
            if (choice == GlanceShortcut.Disabled) glance?.Dismiss();
            monitor.DesktopSettings.SetGlanceKey(choice);
            if (writer == null) model.Message("设置为只读，快捷键选择仅在本次运行有效。");
        }
        else model.Message("该快捷键已占用或无法注册。已保留原选择。");
        // Restore the previous selection after WPF commits the ComboBox edit.
        Dispatcher.InvokeAsync(() =>
        {
            if (stopping) return;
            var selected = accepted ? registration.Active : monitor.Settings.GlanceKey;
            model.ReportShortcut(selected, selected == registration.Active && (accepted || selected != GlanceShortcut.Disabled),
                accepted ? null : choice);
        });
    }

    private void DisplayGlance(IReadOnlyList<DeviceCard>? updates = null)
    {
        if (smoke || stopping || gate.Paused || (updates != null && glance?.Visible != true)) return;
        try
        {
            glance ??= new GlanceOverlay();
            bool shown = updates == null ? glance.Show(monitor.Snapshot(), model.DisplayTheme, model.GlanceSeconds)
                : glance.Update(updates, model.DisplayTheme);
            if (!shown) model.Message("当前屏幕无法显示电量速览。");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
            or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            glance?.Dismiss();
            log?.Write(LogEvent.Shell, DeviceErrors.From(e));
            model.Message("电量速览暂时不可用。");
        }
    }
}
