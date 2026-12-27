using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Application;

// An opaque removal ticket bound to the exact, inactive settings the user saw.
// The UI has no reason to read a hardware key or the stored driver URL.
public sealed class OldConnection
{
    internal sealed record State(DeviceSettings? Options, PanelPositions? Positions, ConnectionInfo? Info,
        IReadOnlyList<RecordedCell>? Readings, int? Offline, string? Child, ReadingChoice? Reading);
    internal State Before { get; }
    internal ChannelKey Key { get; }
    internal object Scope { get; }
    public string Name { get; }
    public LinkKind Link => Key.Link;
    public DateTimeOffset? LastReading { get; }
    public bool HasPreferences => Before.Options != null || Before.Positions != null || Before.Reading != null;

    internal OldConnection(object scope, ChannelKey key, State state)
    {
        Scope = scope;
        Key = key;
        Before = state;
        Name = !string.IsNullOrWhiteSpace(state.Options?.Alias) ? state.Options.Alias :
            (state.Info ?? new(DeviceKind.Other, Vendor.Other, null)).DisplayName(Link);
        LastReading = state.Readings?.Max(c => c.EvidenceAt);
    }
}

public sealed partial class DeviceMonitor
{
    private readonly object maintenanceScope = new();
    private bool inventoryReady;

    // Consent is recorded against the receiver's discovery channel. When the
    // paired child is known, offer one cleanup ticket for that child and its
    // consent, never another ticket capable of clearing a replacement's choice.
    private string ReadingOwnerForCleanup(string id) =>
        ChannelKey.TryParse(id, out var key) && key.Slot != null &&
        preferences.Bindings.TryGetValue(id, out var token) ? (key with { Child = token }).Id : id;

    // A sleeping or paired peripheral is still part of the live inventory. Suppress
    // the whole bus, including a receiver's previous slot and an upgraded USB key.
    private IEnumerable<OldConnection> InactiveConnections()
    {
        if (disposed || suspended || !inventoryReady || removedWhileScanning != null) yield break;
        var seen = routes.Values.Select(r => r.Device.BusId).ToHashSet(StringComparer.Ordinal);
        var reserved = preferences.Groups.Values.Concat(preferences.Groups.Keys).ToHashSet(StringComparer.Ordinal);
        if (preferences.Pinned is { } pin) reserved.Add(pin);
        var keys = preferences.KnownConnections.Keys.Concat(preferences.Devices.Keys)
            .Concat(preferences.PanelPositions.Keys).Concat(preferences.Last.Keys).Concat(preferences.OfflineLevels.Keys)
            .Concat(preferences.ReadingChoices.Keys.Select(ReadingOwnerForCleanup));
        foreach (string id in keys.Distinct(StringComparer.Ordinal))
        {
            if (reserved.Contains(id) || !ChannelKey.TryParse(id, out var key) || seen.Contains(key.Instance)) continue;
            bool complete = key.Link switch
            {
                LinkKind.Bluetooth or LinkKind.BluetoothLE => BluetoothError == Failure.None,
                LinkKind.GamepadWired or LinkKind.GamepadWireless => preferences.GamepadsEnabled && GamepadError == Failure.None,
                _ => UsbError == Failure.None
            };
            if (!complete) continue;
            var receiver = (key with { Child = null }).Id;
            string? child = key.Slot == null ? null : preferences.Bindings.GetValueOrDefault(receiver);
            var choice = key.Child == child ? preferences.ReadingChoices.GetValueOrDefault(receiver) : null;
            if (choice != null && reserved.Contains(receiver)) continue;
            yield return new(maintenanceScope, key, new(preferences.Devices.GetValueOrDefault(id),
                preferences.PanelPositions.GetValueOrDefault(id), preferences.KnownConnections.GetValueOrDefault(id),
                preferences.Last.GetValueOrDefault(id), preferences.OfflineLevels.TryGetValue(id, out int level) ? level : null,
                child, choice));
        }
    }

    public IReadOnlyList<OldConnection> OldConnections()
    {
        lock (sync)
            return InactiveConnections().OrderByDescending(c => c.HasPreferences)
                .ThenByDescending(c => c.LastReading).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    // The desktop performs this on a worker just like an explicit settings restore.
    // Recheck presence, protection and all fields after the confirmation delay.
    public bool ForgetConnection(OldConnection item, SettingsWriter writer)
    {
        lock (sync)
        {
            if (item.Scope != maintenanceScope || !InactiveConnections().Any(c =>
                c.Key == item.Key && c.Before == item.Before)) return false;
            var next = preferences.Copy();
            string id = item.Key.Id;
            next.KnownConnections.Remove(id);
            if (item.Before.Reading != null) next.ReadingChoices.Remove((item.Key with { Child = null }).Id);
            next.Devices.Remove(id);
            next.PanelPositions.Remove(id);
            next.Last.Remove(id);
            next.OfflineLevels.Remove(id);
            if (item.Key.Child != null && item.Key.Child == item.Before.Child)
                next.Bindings.Remove((item.Key with { Child = null }).Id);
            foreach (string alert in next.Alerts.Keys.Where(k => k.StartsWith(id + "/", StringComparison.Ordinal)).ToArray())
                next.Alerts.Remove(alert);
            writer.SaveImport(next);
            preferences = next;
        }
        Changed?.Invoke();
        return true;
    }
}
