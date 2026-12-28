using PeriDock.Application.Services;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    public DesktopPreferences DesktopSettings { get; }

    private void CommitDesktopChange(Func<Preferences, Preferences> update, bool repaint)
    {
        lock (sync)
        {
            if (disposed) return;
            var candidate = update(preferences);
            if (candidate == preferences) return;
            preferences = candidate;
            Save();
        }
        if (repaint) PublishChange(SnapshotReason.Presentation);
    }

    // Source compatibility for existing hosts. New consumers use DesktopSettings directly.
    public void SetTheme(ColorTheme theme) => DesktopSettings.SetTheme(theme);
    public void SetOrder(ListOrder order) => DesktopSettings.SetOrder(order);
    public void SetUpdateSource(bool preferGitee) => DesktopSettings.SetUpdateSource(preferGitee);
    public void SetUpdateChecks(bool enabled) => DesktopSettings.SetUpdateChecks(enabled);
    public void SetTaskbarTransparency(bool enabled) => DesktopSettings.SetTaskbarTransparency(enabled);
    public void SetGlanceKey(GlanceShortcut shortcut) => DesktopSettings.SetGlanceKey(shortcut);
    public void SetGlanceSeconds(int seconds) => DesktopSettings.SetGlanceSeconds(seconds);
    public void SetTaskbar(TaskbarPreferences value) => DesktopSettings.SetTaskbar(value);
    public void SetPanelExpansion(PanelExpansion expansion) => DesktopSettings.SetPanelExpansion(expansion);
}
