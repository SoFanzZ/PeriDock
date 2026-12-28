using PeriDock.Core;

namespace PeriDock.Application;

// Confirmation belongs to a single merge and exact subsequent edits. It cannot authorize
// a later merge, even when the same two cards were selected.
public sealed class BindingReview
{
    internal BindingReview(DeviceSettings current, DeviceSettings original, PanelPositions? positions, bool moved)
        => (Current, Original, Positions, Moved) = (current, original, positions, moved);

    public DeviceSettings Current { get; }
    public DeviceSettings Original { get; }
    public bool Moved { get; }
    internal PanelPositions? Positions { get; }
}

public sealed partial class DeviceMonitor
{
    public static TimeSpan UndoInterval => TimeSpan.FromSeconds(30);
    private BindingChange? lastBinding;

    // Retain only the two owners and their membership. No snapshots, hardware
    // sessions, battery samples, history, trial grants or unrelated settings.
    private sealed class BindingChange(Preferences p, DeviceCard first, DeviceCard second,
        DeviceSettings shared, TimeProvider clock, HashSet<string> superseded)
    {
        public string Primary { get; private set; } = first.Id;
        public string Secondary { get; private set; } = second.Id;
        public PollDelay Expires { get; } = new(clock, UndoInterval);
        public string? Pin { get; private set; } = p.Pinned;
        public DeviceSettings Original { get; } = first.Options;
        public DeviceSettings? First { get; } = p.Devices.GetValueOrDefault(first.Id);
        public DeviceSettings? Second { get; } = p.Devices.GetValueOrDefault(second.Id);
        public DeviceSettings Shared { get; } = shared;
        public PanelPositions? FirstPositions { get; } = p.PanelPositions.GetValueOrDefault(first.Id);
        public PanelPositions? SecondPositions { get; } = p.PanelPositions.GetValueOrDefault(second.Id);
        public BindingReview? Review { get; set; }
        // Only retain peer IDs touched by an actual reorder, never their settings.
        private readonly Dictionary<PanelGroup, HashSet<string>> movedSections = [];
        private readonly HashSet<string> movedTaskbar = new(StringComparer.Ordinal);

        public void RememberOrder(PanelGroup? panel, IReadOnlyCollection<string> rows)
        {
            if (Expires.Due || !rows.Contains(Primary)) return;
            if (panel is not { } group) movedTaskbar.UnionWith(rows);
            else
            {
                if (!movedSections.TryGetValue(group, out var moved))
                    movedSections[group] = moved = new(StringComparer.Ordinal);
                moved.UnionWith(rows);
            }
        }

        private void RestoreOrder(Preferences candidate, PanelGroup? panel, HashSet<string> moved)
        {
            if (moved.Count == 0) return;
            // The two restored owners take their old slots. Preserve the current
            // relative order, aliases and other edits of all remaining peers.
            var others = DeviceOrder.Ranks(candidate, panel)
                .Where(x => x.Id != Primary && x.Id != Secondary && moved.Contains(x.Id))
                .OrderBy(x => x.Rank).Select(x => x.Id).ToArray();
            DeviceOrder.Assign(candidate, panel, others);
        }

        // Keep a ledger per original group for the undo interval. The live group
        // still deduplicates across modes, including an already notified secondary.
        private readonly Dictionary<string, AlertSeverity> primaryAlerts = BindingAlerts.ForGroup(p, first.Id);
        private readonly Dictionary<string, AlertSeverity> secondaryAlerts = BindingAlerts.ForGroup(p, second.Id);
        private readonly Dictionary<string, string> pairProofs = p.Groups
            .Where(pair => (pair.Value == first.Id || pair.Value == second.Id) &&
                p.KnownConnections.GetValueOrDefault(pair.Key)?.PairProof != null)
            .ToDictionary(pair => pair.Key, pair => p.KnownConnections[pair.Key].PairProof!, StringComparer.Ordinal);
        private readonly HashSet<string> secondaryIds = second.Channels.Select(c => c.Device.Id)
            .Concat(p.Groups.Where(e => e.Value == second.Id).Select(e => e.Key)).ToHashSet(StringComparer.Ordinal);
        private readonly DeviceSettings secondaryOptions = second.Options;
        public Dictionary<string, string?> Owners { get; } =
            p.Groups.Where(x => x.Value == first.Id || x.Value == second.Id).Select(x => x.Key)
                .Concat(first.Channels.Concat(second.Channels).Select(c => c.Device.Id))
                .Distinct(StringComparer.Ordinal).ToDictionary(id => id, p.Groups.GetValueOrDefault, StringComparer.Ordinal);
        public HashSet<string> PreviouslySeparate { get; } = first.Channels.Concat(second.Channels)
            .Select(c => c.Device.Id).Where(p.PreviouslySeparate.Contains).ToHashSet(StringComparer.Ordinal);
        public HashSet<string> ActiveIds { get; } = first.Channels.Concat(second.Channels)
            .Select(c => c.Device.Id).ToHashSet(StringComparer.Ordinal);

        public void CombineAlerts(Preferences settings) => BindingAlerts.Combine(settings, Primary, secondaryAlerts);

        public void RecordAlert(DeviceCard card, Cell cell, AlertSeverity next) =>
            RecordAlert(card.Id, card.Device.Id, cell, next);

        public void RecordAlert(string group, string channel, Cell cell, AlertSeverity next)
        {
            if (group != Primary || !Owners.ContainsKey(channel)) return;
            bool secondary = secondaryIds.Contains(channel);
            var ledger = secondary ? secondaryAlerts : primaryAlerts;
            if (next == AlertSeverity.None)
            {
                var options = secondary ? secondaryOptions : Original;
                if (cell.Percent >= options.Low + 5) ledger.Remove(cell.Part);
            }
            else if (next > ledger.GetValueOrDefault(cell.Part)) ledger[cell.Part] = next;
        }

        private static void RestoreAlerts(Preferences settings, string owner, Dictionary<string, AlertSeverity> ledger)
        {
            foreach (string key in settings.Alerts.Keys.Where(k => k.StartsWith(owner + "/", StringComparison.Ordinal)).ToArray())
                settings.Alerts.Remove(key);
            foreach (var (part, value) in ledger) settings.Alerts[owner + "/" + part] = value;
        }

        public void ResolveOwner(string old, string current)
        {
            if (!Owners.Remove(old, out var owner)) return;
            Owners[current] = owner;
            foreach (var id in Owners.Where(x => x.Value == old).Select(x => x.Key).ToArray()) Owners[id] = current;
            if (ActiveIds.Remove(old)) ActiveIds.Add(current);
            if (secondaryIds.Remove(old)) secondaryIds.Add(current);
            if (PreviouslySeparate.Remove(old)) PreviouslySeparate.Add(current);
            if (Primary == old) Primary = current;
            if (Secondary == old) Secondary = current;
            if (Pin == old) Pin = current;
            Review = null;
        }

        public bool Intact(Preferences current) => Owners.Keys.All(id => superseded.Contains(id)
            ? !current.Groups.ContainsKey(id) : current.Groups.GetValueOrDefault(id) == Primary)
            && !current.Groups.Any(x => x.Value == Secondary || x.Value == Primary && !Owners.ContainsKey(x.Key))
            && current.Devices.GetValueOrDefault(Secondary) == (IsTemporaryGroup(Secondary) ? null : Second)
            && current.PanelPositions.GetValueOrDefault(Secondary) == (IsTemporaryGroup(Secondary) ? null : SecondPositions);

        public Preferences? Restore(Preferences current)
        {
            var candidate = current.Copy();
            foreach (var (id, owner) in Owners) Put(candidate.Groups, id, owner);
            foreach (var (id, proof) in pairProofs)
                if (candidate.KnownConnections.TryGetValue(id, out var info))
                    candidate.KnownConnections[id] = info with { PairProof = proof };
            candidate.PreviouslySeparate.ExceptWith(ActiveIds);
            candidate.PreviouslySeparate.UnionWith(PreviouslySeparate);
            Put(candidate.Devices, Primary, First);
            Put(candidate.PanelPositions, Primary, FirstPositions);
            if (IsTemporaryGroup(Secondary))
            {
                Put(candidate.Devices, Secondary, Second);
                Put(candidate.PanelPositions, Secondary, SecondPositions);
            }
            RestoreOrder(candidate, null, movedTaskbar);
            foreach (var (group, moved) in movedSections) RestoreOrder(candidate, group, moved);
            RestoreAlerts(candidate, Primary, primaryAlerts);
            RestoreAlerts(candidate, Secondary, secondaryAlerts);
            BindingAlerts.Prune(candidate);
            if ((Pin == Primary || Pin == Secondary) && candidate.Pinned == (Shared.Hidden ? null : Primary))
                candidate = candidate with { Pinned = Pin };
            if (candidate.Devices.Count > Preferences.DeviceLimit || candidate.PanelPositions.Count > Preferences.DeviceLimit)
                return null;
            return candidate;
        }

        private static void Put<T>(Dictionary<string, T> entries, string id, T? value) where T : class
        {
            if (value == null) entries.Remove(id);
            else entries[id] = value;
        }
    }

    private static bool IsTemporaryGroup(string id) =>
        id.StartsWith("manual-", StringComparison.Ordinal) && Guid.TryParseExact(id.AsSpan(7), "N", out _);

    public void ForgetBindingUndo()
    {
        lock (sync) lastBinding = null;
    }

    public bool TryUndoBinding(out BindingReview? review, BindingReview? confirmation = null)
    {
        review = null;
        lock (sync)
        {
            var change = lastBinding;
            if (disposed || change == null || change.Expires.Due || !change.Intact(preferences) ||
                routes.Values.Any(r => (Group(r) == change.Primary || Group(r) == change.Secondary)
                    && !change.Owners.ContainsKey(r.Device.Id)))
            {
                lastBinding = null;
                return false;
            }

            var current = preferences.For(change.Primary);
            var positions = preferences.PanelPositions.GetValueOrDefault(change.Primary);
            bool moved = positions != change.FirstPositions;
            if ((current != change.Shared || moved) && (confirmation == null ||
                !ReferenceEquals(confirmation, change.Review) || confirmation.Current != current ||
                confirmation.Positions != positions))
            {
                review = change.Review = new(current, change.Original, positions, moved);
                return false;
            }

            lastBinding = null;
            if (change.Restore(preferences) is not { } restored) return false;
            preferences = restored;
            SuppressPair(change.Primary, change.Secondary);
            PruneInactiveAlerts(keep: [change.Primary, change.Secondary]);
            foreach (var route in routes.Values.Where(r => change.Owners.ContainsKey(r.Device.Id)))
                ResetAfterBinding(route);
            Save();
        }
        PublishChange();
        return true;
    }
}
