using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.Shell;

internal interface IReceiverWakeWindow : IDisposable
{
    (bool Mouse, bool Keyboard) Update(IReadOnlyList<ReceiverWakeTarget> next,
        bool needMouse, bool needKeyboard, bool verify);
    IReadOnlyCollection<ReceiverWakeTarget> QuietPointers(long now);
}

// Dispatcher-owned. Retry only the failed Windows registration, never a device
// read. In particular a keyboard failure cannot interrupt an armed mouse.
internal sealed class ReceiverWakeListener(Func<Action<ReceiverWakeTarget, uint>, IReceiverWakeWindow?> create)
    : IDisposable
{
    private readonly Registration mouse = new(), keyboard = new();
    private IReceiverWakeWindow? window;
    private IReadOnlyList<ReceiverWakeTarget> targets = [];
    private int generation, nextTicket;
    private long verifyAt;

    internal bool MouseUnavailable => mouse.RetryAt.HasValue;
    internal bool KeyboardUnavailable => keyboard.RetryAt.HasValue;
    internal long? RetryAt => mouse.RetryAt is long m && keyboard.RetryAt is long k
        ? Math.Min(m, k) : mouse.RetryAt ?? keyboard.RetryAt;

    internal void Update(IReadOnlyList<ReceiverWakeTarget> next, long now,
        Action<int, ReceiverWakeTarget, uint> post, bool retry = false)
    {
        targets = next;
        bool needMouse = next.Any(t => t.Kind == DeviceKind.Mouse);
        bool needKeyboard = next.Any(t => t.Kind == DeviceKind.Keyboard);
        bool armMouse = needMouse && mouse.Ready(now, retry);
        bool armKeyboard = needKeyboard && keyboard.Ready(now, retry);
        if (window == null && (armMouse || armKeyboard))
        {
            int token = ++generation;
            window = create((target, stamp) =>
            {
                if (token == generation && window != null && For(target).Ticket is int ticket)
                    post(ticket, target, stamp);
            });
            verifyAt = now + 30_000;
        }

        // Piggyback on an existing snapshot. No timer or hardware request
        // is created to check the in-process Windows registration table.
        bool verify = now >= verifyAt;
        if (verify) verifyAt = now + 30_000;
        var active = window?.Update(next, armMouse, armKeyboard, verify) ?? (Mouse: false, Keyboard: false);
        mouse.Record(needMouse, armMouse, active.Mouse, now, ref nextTicket);
        keyboard.Record(needKeyboard, armKeyboard, active.Keyboard, now, ref nextTicket);
        if (!active.Mouse && !active.Keyboard)
        {
            window?.Dispose();
            window = null;
        }
    }

    // Recheck after posting to the dispatcher. A discarded window may have
    // queued an input just before pause, registration loss or recreation.
    internal bool IsCurrent(int ticket, ReceiverWakeTarget target) =>
        window != null && For(target).Ticket == ticket && targets.Contains(target);

    internal bool IsArmed(long session) => window != null &&
        targets.Any(t => !t.ObserveOnly && t.Session == session && For(t).Ticket.HasValue);

    internal IReadOnlyCollection<ReceiverWakeTarget> QuietPointers(long now) =>
        mouse.Ticket.HasValue && window != null ? window.QuietPointers(now) : [];

    private Registration For(ReceiverWakeTarget target) => target.Kind == DeviceKind.Mouse ? mouse : keyboard;

    public void Dispose()
    {
        window?.Dispose();
        window = null;
        targets = [];
    }

    private sealed class Registration
    {
        private int failures;
        internal int? Ticket { get; private set; }
        internal long? RetryAt { get; private set; }
        internal bool Ready(long now, bool retry) => retry || RetryAt == null || RetryAt <= now;

        internal void Record(bool needed, bool attempted, bool active, long now, ref int nextTicket)
        {
            Ticket = active ? Ticket ?? ++nextTicket : null;
            if (!needed || active)
            {
                RetryAt = null;
                failures = 0;
            }
            else if (attempted)
            {
                failures = Math.Min(failures + 1, 3);
                RetryAt = now + (failures switch { 1 => 5_000, 2 => 15_000, _ => 60_000 });
            }
        }
    }
}
