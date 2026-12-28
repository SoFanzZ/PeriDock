using PeriDock.Core;

namespace PeriDock.Application;

// While bound, switching transports must not repeat a notification. When
// unbound, restore that part to the reporting connection or its saved legacy owner.
internal static class BindingAlerts
{
    public static Dictionary<string, AlertSeverity> ForGroup(Preferences settings, string group) =>
        settings.Alerts.Where(e => e.Key.StartsWith(group + "/", StringComparison.Ordinal))
            .ToDictionary(e => e.Key[(group.Length + 1)..], e => e.Value, StringComparer.Ordinal);

    public static void Combine(Preferences settings, string primary, Dictionary<string, AlertSeverity> secondary)
    {
        foreach (var (part, severity) in secondary)
        {
            string key = primary + "/" + part;
            if (settings.Alerts.GetValueOrDefault(key) < severity &&
                (settings.Alerts.Count < Preferences.AlertLimit || settings.Alerts.ContainsKey(key)))
                settings.Alerts[key] = severity;
        }
    }

    public static bool Valid(Preferences p) =>
        p.BoundAlerts is { Count: <= Preferences.AlertLimit } && p.BoundAlerts.All(pair =>
            ValidSource(p, pair.Key, pair.Value));

    private static bool ValidSource(Preferences p, string key, AlertSeverity value)
    {
        int separator = key.IndexOf('/');
        return separator > 0 && key.Length - separator is > 1 and <= 41 &&
            p.Groups.ContainsKey(key[..separator]) && value is AlertSeverity.Low or AlertSeverity.Critical;
    }

    private static bool Remember(Preferences p, string key, AlertSeverity value)
    {
        if (!ValidSource(p, key, value) ||
            p.BoundAlerts.Count >= Preferences.AlertLimit && !p.BoundAlerts.ContainsKey(key)) return false;
        if (value > p.BoundAlerts.GetValueOrDefault(key)) p.BoundAlerts[key] = value;
        return true;
    }

    // Copy pre-merge independent latches before the card-level maxima are
    // combined. A legacy group may identify only its previous settings owner.
    public static void Join(Preferences p, DeviceCard before, bool secondary)
    {
        if (before.CanSplit && !secondary) return;
        string prefix = before.Id + "/";
        foreach (var (key, severity) in p.Alerts)
        {
            if (!key.StartsWith(prefix, StringComparison.Ordinal)) continue;
            string suffix = key[before.Id.Length..];
            if (!before.CanSplit)
            {
                if (!Remember(p, before.Device.Id + suffix, severity)) continue;
            }
            else if (before.BoundConnections.Any(mode => mode.Id == before.Id) &&
                !before.BoundConnections.Any(mode => p.BoundAlerts.GetValueOrDefault(mode.Id + suffix) >= severity))
            {
                // Keep precisely the old owner key, never the currently displayed
                // mode or a guessed member of a synthetic/temporary group.
                if (!Remember(p, key, severity)) continue;
            }
            if (secondary) p.Alerts.Remove(key);
        }
    }

    public static void Accepted(Preferences p, DeviceCard card, Cell cell, AlertSeverity value)
    {
        if (card.CanSplit && p.Groups.ContainsKey(card.Device.Id))
            Remember(p, card.Device.Id + "/" + cell.Part, value);
    }

    public static bool Recover(Preferences p, string channel, Cell cell) =>
        p.BoundAlerts.Count > 0 && cell.Percent >= p.For(p.Groups.GetValueOrDefault(channel, channel)).Low + 5 &&
        p.BoundAlerts.Remove(channel + "/" + cell.Part);

    public static void Rename(Preferences p, string old, string current)
    {
        foreach (var key in p.BoundAlerts.Keys.Where(k => k.StartsWith(old + "/", StringComparison.Ordinal)).ToArray())
        {
            var value = p.BoundAlerts[key];
            p.BoundAlerts.Remove(key);
            Remember(p, current + key[old.Length..], value);
        }
    }

    public static void ClearGroup(Preferences p, string group)
    {
        foreach (var key in p.BoundAlerts.Keys)
            if (p.Groups.GetValueOrDefault(key[..key.IndexOf('/')]) == group) p.BoundAlerts.Remove(key);
    }

    public static void Prune(Preferences p)
    {
        foreach (var key in p.BoundAlerts.Keys)
            if (!p.Groups.ContainsKey(key[..key.IndexOf('/')])) p.BoundAlerts.Remove(key);
    }

    // The old owner may already have handed its settings to another member.
    // Remove the old aggregate once per known part, then rebuild each new
    // card's maximum. Preserve legacy latches for which no origin was recorded.
    public static void Separate(Preferences p, DeviceCard before, string owner)
    {
        if (p.BoundAlerts.Count == 0) return;
        var previous = before.BoundConnections.ToDictionary(mode => mode.Id, _ => owner);
        var targets = before.Channels.ToDictionary(c => c.Device.Id, c => DeviceLayout.GroupOf(c.Device, p));
        Rebuild(p, previous, targets);
    }

    // A local restore replaces group membership only. Keep the live delivery
    // state out of the restore point and translate only groups that changed.
    public static void RestoreMembership(Preferences p, Preferences before)
    {
        if (p.Alerts.Count == 0 && p.BoundAlerts.Count == 0) return;
        var channels = before.Groups.Keys.Union(p.Groups.Keys).ToArray();
        string Old(string id) => before.Groups.GetValueOrDefault(id, id);
        string New(string id) => p.Groups.GetValueOrDefault(id, id);
        var affected = channels.Where(id => before.Groups.GetValueOrDefault(id) != p.Groups.GetValueOrDefault(id))
            .SelectMany(id => new[] { Old(id), New(id) }).ToHashSet();
        if (affected.Count == 0) return;
        var previous = channels.Where(id => affected.Contains(Old(id)) || affected.Contains(New(id)))
            .ToDictionary(id => id, Old);
        foreach (var (key, value) in p.Alerts)
        {
            int separator = key.IndexOf('/');
            if (separator <= 0) continue;
            string id = key[..separator];
            if (previous.ContainsKey(id) && !before.Groups.ContainsKey(id)) Remember(p, key, value);
        }
        Rebuild(p, previous, p.Groups);
    }

    private static void Rebuild(Preferences p, Dictionary<string, string> previous, Dictionary<string, string> targets)
    {
        var rebuilt = new Dictionary<string, AlertSeverity>(StringComparer.Ordinal);
        var counts = p.Groups.Values.CountBy(id => id).ToDictionary();
        foreach (var (key, severity) in p.BoundAlerts)
        {
            int split = key.IndexOf('/');
            var channel = key[..split];
            if (!previous.TryGetValue(channel, out var owner)) continue;
            string suffix = key[split..];
            p.Alerts.Remove(owner + suffix);
            var target = targets.GetValueOrDefault(channel) ?? p.Groups.GetValueOrDefault(channel, channel);
            var destination = target + suffix;
            if (severity > rebuilt.GetValueOrDefault(destination)) rebuilt[destination] = severity;
            if (!p.Groups.ContainsKey(channel) || counts.GetValueOrDefault(target) < 2) p.BoundAlerts.Remove(key);
        }
        foreach (var (key, value) in rebuilt) p.Alerts[key] = value;
    }
}
