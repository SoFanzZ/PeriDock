namespace PeriDock.Application.Services;

// A typed facade over the single settings writer. No independent preference cache.
// The delegates that run in the commit section are defined only in this class.
public sealed class DesktopPreferences
{
    private readonly Action<Func<Preferences, Preferences>, bool> commit;

    internal DesktopPreferences(Action<Func<Preferences, Preferences>, bool> commit) => this.commit = commit;

    public void SetOrder(ListOrder order)
    {
        if (!Enum.IsDefined(order)) throw new ArgumentOutOfRangeException(nameof(order));
        commit(value => value with { Sort = order }, true);
    }

    public void SetTheme(ColorTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        commit(value => value with { Theme = theme }, false);
    }

    public void SetGlanceKey(GlanceShortcut shortcut)
    {
        if (!shortcut.IsValid) throw new ArgumentOutOfRangeException(nameof(shortcut));
        commit(value => value with { GlanceKey = shortcut }, false);
    }

    public void SetGlanceSeconds(int seconds)
    {
        if (!GlanceDuration.IsValid(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        commit(value => value with { GlanceSeconds = seconds }, false);
    }

    public void SetUpdateSource(bool preferGitee) =>
        commit(value => value with { PreferGitee = preferGitee }, false);

    public void SetUpdateChecks(bool enabled) =>
        commit(value => value with { CheckUpdatesOnStartup = enabled }, false);

    public void SetTaskbarTransparency(bool enabled) =>
        commit(value => value with { TransparentTaskbar = enabled }, false);

    public void SetTaskbar(TaskbarPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid) throw new ArgumentException("Invalid taskbar preferences.", nameof(value));
        commit(settings => settings with { Taskbar = value }, true);
    }

    public void SetPanelExpansion(PanelExpansion expansion)
    {
        ArgumentNullException.ThrowIfNull(expansion);
        commit(value => value with { Expansion = expansion }, false);
    }

    // Only explicitly cosmetic differences can skip policy/alert processing.
    internal static bool PresentationOnly(DeviceSettings previous, DeviceSettings next) =>
        previous with
        {
            Alias = next.Alias, Order = next.Order, Icon = next.Icon, DriverUrl = next.DriverUrl,
            TaskbarColor = next.TaskbarColor, TaskbarRank = next.TaskbarRank, ShowOnTaskbar = next.ShowOnTaskbar,
            Hidden = next.Hidden
        } == next;
}
