using System.Text.Json.Serialization;

namespace PeriDock.Application;

// Position is relative to verified empty space, not a saved screen coordinate.
// This survives a DPI change, additional task buttons and Explorer recreation.
public enum TaskbarDensity { Auto, Regular, Compact }
public enum TaskbarStyle { Bar, Ring }

public sealed record TaskbarPreferences(string? Display = null, int Position = 1000,
    TaskbarDensity Density = TaskbarDensity.Auto, TaskbarStyle Style = TaskbarStyle.Bar, bool ShowPercentage = true)
{
    public bool HideDisconnectedImmediately { get; init; }
    public bool KeepNumbers { get; init; }
    public bool MirrorDisplays { get; init; }
    [JsonIgnore]
    public bool IsValid => Position is >= 0 and <= 1000 && Enum.IsDefined(Density) && Enum.IsDefined(Style) &&
        (Display == null || Display is { Length: > 11 and <= 32 } &&
            Display.StartsWith(@"\\.\DISPLAY", StringComparison.OrdinalIgnoreCase) &&
            Display[11..].All(char.IsAsciiDigit));
}

public sealed partial class DeviceMonitor
{
    public void SetTaskbar(TaskbarPreferences value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.IsValid) throw new ArgumentException("Invalid taskbar preferences.", nameof(value));
        lock (sync)
        {
            if (disposed || preferences.Taskbar == value) return;
            preferences = preferences with { Taskbar = value };
            Save();
        }
        Changed?.Invoke();
    }

    // Reorder the saved list including selected devices that just disconnected.
    // A missing target is a stale action and must not affect a different row.
    public bool MoveTaskbarDevice(string id, int direction)
    {
        if (direction is not (-1 or 1)) return false;
        lock (sync)
        {
            if (disposed) return false;
            var selected = Capture().Cards.Where(c => c.Options.ShowOnTaskbar)
                .OrderBy(c => c.Options.TaskbarRank ?? int.MaxValue)
                .ThenBy(c => c.Options.Order).ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
            int from = selected.FindIndex(c => c.Id == id);
            int to = from + direction;
            if (from < 0 || to < 0 || to >= selected.Count || selected.Count > Preferences.DeviceLimit) return false;
            (selected[from], selected[to]) = (selected[to], selected[from]);
            var requested = selected.Select(card => card.Id).ToArray();
            lastBinding?.RememberOrder(null, requested);
            DeviceOrder.Assign(preferences, null, requested);
            Save();
        }
        Changed?.Invoke();
        return true;
    }
}
