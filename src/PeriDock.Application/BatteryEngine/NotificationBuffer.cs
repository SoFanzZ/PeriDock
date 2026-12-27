using PeriDock.Core;

namespace PeriDock.Application.BatteryEngine;

// Only provisional events wait here. Coalescing consecutive copies prevents
// one retransmitted component from evicting an ear, an unplug or a withdrawal.
internal sealed class NotificationBuffer(int limit)
{
    private Observation? last;
    internal Queue<Observation> Items { get; } = new();

    internal void Add(Observation update)
    {
        if (last != null && SameNotification(last, update)) return;
        if (Items.Count >= limit) Items.Dequeue();
        Items.Enqueue(update);
        last = update;
    }

    private static bool SameNotification(Observation first, Observation next)
    {
        if (!SingleEvent(first) || !SingleEvent(next)) return false;
        return (first, next) switch
        {
            ({ Status: { } a, Cells: [], Absent: [] }, { Status: { } b, Cells: [], Absent: [] }) => a == b,
            ({ Status: null, Cells: [], Absent: [{ } a] }, { Status: null, Cells: [], Absent: [{ } b] }) => a == b,
            ({ Status: null, Cells: [{ } a], Absent: [] }, { Status: null, Cells: [{ } b], Absent: [] }) =>
                SameMeasurement(a, b),
            _ => false
        };
    }

    internal static bool SingleEvent(Observation update) => update is
        { State: LinkState.Online, Error: Failure.None, IsSnapshot: false, BindingToken: null,
          Features: null, RadioLink: null, ReportedKind: null, ReportedModel: null, ConfirmAfterWake: false,
          DirectReadError: Failure.None };

    // ReadAt is the delivery time. The original timestamp must be present
    // and identical. A new reading with an unchanged percentage still counts.
    internal static bool SameMeasurement(Cell current, Cell incoming) =>
        incoming is { Source: Origin.Gatt or Origin.PassiveHid, SampledAt: not null } &&
        current.SampledAt == incoming.SampledAt && current.Source == incoming.Source &&
        current.Part == incoming.Part && current.Percent == incoming.Percent && current.Charge == incoming.Charge &&
        current.Power == incoming.Power && current.Position == incoming.Position && current.Tier == incoming.Tier &&
        current.Steps == incoming.Steps && current.Volts == incoming.Volts && current.Gauge == incoming.Gauge &&
        current.ChargeOnly == incoming.ChargeOnly && current.TenPercentSteps == incoming.TenPercentSteps;
}
