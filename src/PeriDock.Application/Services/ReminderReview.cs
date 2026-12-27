using PeriDock.Core;

namespace PeriDock.Application.Services;

internal static class ReminderReview
{
    internal static bool Apply(DeviceSnapshot snapshot, Preferences preferences, ChargeReminders charging,
        INotifications sink, Action<DeviceCard, Cell, AlertSeverity>? accepted, Action<Failure>? fault)
    {
        bool changed = false;
        void Review(DeviceCard card, bool criticalOnly)
        {
            try { changed |= Alerts.Review(card, preferences, sink, snapshot.CapturedAt, criticalOnly, accepted); }
            catch (Exception ex) { fault?.Invoke(DeviceErrors.From(ex)); }
        }

        // Windows can replace the previous balloon. Urgent parts must have
        // priority independent of user sort order, including on one headset.
        foreach (var card in snapshot.Cards)
            if (card.IsCritical) Review(card, true);
        foreach (var card in snapshot.Cards) Review(card, false);
        try { charging.Review(snapshot.Cards, snapshot.CapturedAt, sink); }
        catch (Exception ex) { fault?.Invoke(DeviceErrors.From(ex)); }
        return changed;
    }
}
