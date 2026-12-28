using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application.Services.Extensions;

// Host-only pilot. The only type serialized to a consumer is WidgetEvent.
// No public subscription entry point, transport, callback, timer or background worker.
[Flags]
internal enum WidgetFields { None = 0, Level = 1, Charge = 2 }
internal enum WidgetState { Available, Unavailable, Disconnected, Revoked, Expired, Failed }

internal sealed record WidgetIdentity(string Publisher, string Id, int Api, int Behavior, int Version)
{
    public bool Valid => Api == 1 && Behavior == 1 && Version > 0 && ValidName(Publisher) && ValidName(Id);
    private static bool ValidName(string value) => value is { Length: >= 2 and <= 64 } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

// A grant is issued by the host for a specific connection. Never deserialize one
// from a consumer. A failed attempt for another device cannot consume the grant.
internal sealed class WidgetGrant
{
    private readonly string group, channel;
    private readonly long session, transport;
    private int consumed;
    private readonly bool eligibleAtIssue;
    public WidgetIdentity Identity { get; }
    public WidgetFields Fields { get; }
    public TimeSpan Duration { get; }
    public TimeProvider Clock { get; }
    public long IssuedAt { get; }

    public WidgetGrant(WidgetIdentity identity, WidgetFields fields, TimeSpan duration, DeviceCard selected,
        TimeProvider clock)
    {
        Identity = identity;
        Fields = fields;
        Duration = duration;
        Clock = clock;
        IssuedAt = clock.GetTimestamp();
        eligibleAtIssue = Eligible(selected);
        group = selected.Id;
        channel = selected.Device.Id;
        session = selected.Active.PreviewSession;
        transport = selected.Active.TransportSession;
    }

    private static bool Eligible(DeviceCard card) => card.Online && !card.Options.Hidden &&
        !card.Active.BusReleased && card.Active.PreviewSession > 0 && card.Active.TransportSession > 0;

    public bool Consume(DeviceCard card) => eligibleAtIssue && Eligible(card) &&
        card.Id == group && card.Device.Id == channel &&
        card.Active.PreviewSession == session && card.Active.TransportSession == transport &&
        Clock.GetElapsedTime(IssuedAt) < Duration && Interlocked.CompareExchange(ref consumed, 1, 0) == 0;
}
internal readonly record struct WidgetEvent(int Api, string Device, long Sequence, string State,
    int? Percent, bool? Approximate, string? Charge);

// One explicitly granted live connection. New transports and newly attached group
// members require another grant. A one-item mailbox coalesces bursts without waiting
// for a consumer. Only the host calls this class, after leaving the monitor lock.
internal sealed class WidgetSubscription : IDisposable
{
    private readonly record struct Value(WidgetState State, int? Percent = null, bool? Approximate = null,
        ChargeState? Charge = null);

    private readonly object sync = new();
    private readonly TimeProvider clock;
    private readonly long start;
    private readonly TimeSpan duration;
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly long transport;
    private readonly long session;
    private string? group, channel;
    private WidgetIdentity identity;
    private readonly WidgetFields fields;
    private bool closed;
    private int failures;
    private long received, sent, sentAt, awaiting;
    private DateTimeOffset evidence;
    private TimeSpan maxAge;
    private EvidenceAge age;
    private Value? pending, last;

    private WidgetSubscription(WidgetGrant grant, DeviceCard owner)
    {
        clock = grant.Clock;
        start = grant.IssuedAt;
        duration = grant.Duration;
        identity = grant.Identity;
        fields = grant.Fields;
        group = owner.Id;
        channel = owner.Device.Id;
        transport = owner.Active.TransportSession;
        session = owner.Active.PreviewSession;
    }

    internal static WidgetSubscription? Open(WidgetIdentity client, WidgetGrant? permission, DeviceCard selected)
    {
        if (permission is not { } grant || client is not { Valid: true } || client != grant.Identity ||
            grant.Fields is not (WidgetFields.Level or (WidgetFields.Level | WidgetFields.Charge)) ||
            grant.Duration <= TimeSpan.Zero || grant.Duration > TimeSpan.FromMinutes(30) ||
            !grant.Consume(selected))
            return null;
        return new(grant, selected);
    }

    // Validate before committing an update. A failed upgrade leaves the old scope,
    // expiry, pending sample and identity untouched. An expanded scope needs a new grant.
    public bool TryUpdate(WidgetIdentity next, WidgetFields requested)
    {
        lock (sync)
        {
            Expire();
            if (closed || requested != fields || !next.Valid || next.Version <= identity.Version ||
                next with { Version = identity.Version } != identity) return false;
            identity = next;
            // The replacement consumer needs an initial value. It must still pass
            // the existing rate and age checks; no hardware poll is requested.
            pending ??= last;
            last = null;
            failures = 0;
            awaiting = 0;
            return true;
        }
    }

    public void Publish(long sequence, DeviceSnapshot snapshot)
    {
        lock (sync)
        {
            Expire();
            if (closed || sequence <= received) return;
            received = sequence;
            DeviceCard? card = null;
            foreach (var item in snapshot.Cards)
            {
                if (item.Id != group) continue;
                if (card != null) { Close(WidgetState.Disconnected); return; }
                card = item;
            }
            if (card == null || !card.Online || card.Options.Hidden || card.Device.Id != channel ||
                card.Active.BusReleased || card.Active.TransportSession != transport ||
                card.Active.PreviewSession != session)
            {
                Close(WidgetState.Disconnected);
                return;
            }

            var now = clock.GetUtcNow();
            var at = clock.GetTimestamp();
            if (snapshot.CapturedAt > now || card.Active.DisplayReading is not { } reading ||
                !ReadingPolicy.AvailableAt(reading, snapshot.CapturedAt) || reading.Value.Percent is not int percent ||
                reading.EvidenceAt is not { } observed || observed > now)
            {
                Offer(new(WidgetState.Unavailable));
                return;
            }
            var limit = ReadingPolicy.MaxAge(card.Device.Kind, reading.Value.Source);
            if (observed < evidence)
            {
                Offer(new(WidgetState.Unavailable));
                return;
            }
            // Redelivery of an unchanged Windows property cannot renew its lifetime,
            // even if the wall clock moves backwards.
            if (observed != evidence || maxAge == TimeSpan.Zero)
            {
                evidence = observed;
                maxAge = limit;
                age = new(at, now - observed);
            }
            else if (limit < maxAge)
            {
                // Different sources can carry the same timestamp. Never
                // give a coarse advertisement the lifetime of a GATT sample.
                maxAge = limit;
            }
            if (ExpiredReading(now, at))
            {
                Offer(new(WidgetState.Unavailable));
                return;
            }
            var cell = reading.Value;
            Offer(new(WidgetState.Available, percent, cell.TenPercentSteps,
                fields.HasFlag(WidgetFields.Charge) && cell.Charge != ChargeState.Unknown ? cell.Charge : null));
        }
    }

    private void Offer(Value next) => pending = next == last ? null : next;

    // Once cleared for age, this observation stays cleared even if Windows
    // corrects its wall clock. A genuinely newer measurement can resume delivery.
    private bool ExpiredReading(DateTimeOffset now, long at)
    {
        age = age.Check(clock, at, now - evidence, maxAge);
        return now < evidence || age.Expired;
    }

    public bool TryTake(out WidgetEvent message)
    {
        lock (sync)
        {
            message = default;
            Expire();
            var at = clock.GetTimestamp();
            var now = clock.GetUtcNow();
            if (!closed && (pending ?? last)?.State == WidgetState.Available && ExpiredReading(now, at))
                Offer(new(WidgetState.Unavailable));
            if (pending is not { } value || value.State == WidgetState.Available && sent != 0 &&
                clock.GetElapsedTime(sentAt, at) < TimeSpan.FromSeconds(1)) return false;
            pending = null;
            last = closed ? null : value;
            sentAt = at;
            awaiting = closed ? 0 : sent + 1;
            message = new(identity.Api, token, ++sent, value.State.ToString(),
                value.Percent, value.Approximate, value.Charge?.ToString());
            return true;
        }
    }

    // Failed writers can only affect this mailbox. No external code executes under a lock.
    public void DeliveryCompleted(WidgetEvent delivery, bool success)
    {
        lock (sync)
        {
            Expire();
            // A delayed, duplicate or unrelated callback cannot acknowledge or
            // retry a newer frame, including after a compatible client upgrade.
            if (closed || awaiting == 0 || delivery.Device != token || delivery.Sequence != awaiting) return;
            awaiting = 0;
            if (success) failures = 0;
            else if (++failures >= 3) Close(WidgetState.Failed);
            else
            {
                // Retry the most recent value within the same rate limit. A newer
                // level or an invalidation already queued always wins.
                pending ??= last;
                last = null;
            }
        }
    }

    public void Revoke()
    {
        lock (sync) Close(WidgetState.Revoked);
    }

    private void Expire()
    {
        if (!closed && clock.GetElapsedTime(start) >= duration) Close(WidgetState.Expired);
    }

    private void Close(WidgetState reason)
    {
        if (closed) return;
        closed = true;
        awaiting = 0;
        group = channel = null;
        last = null;
        pending = new(reason);
    }

    public void Dispose()
    {
        lock (sync)
        {
            Close(WidgetState.Revoked);
            pending = null;
        }
    }
}
