using PeriDock.Adapters;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

// The identity is scoped to one BAS instance. Never pair a status from another service
// or derive case/left/right from the order in which Windows enumerated services.
internal readonly record struct GattBatteryComponent(string Part, BatteryPosition Position, ushort? Description)
{
    internal static GattBatteryComponent From(string part, BatteryPosition position, ushort? description, bool headset) =>
        new(headset ? position switch
        {
            BatteryPosition.Left => "left",
            BatteryPosition.Right => "right",
            BatteryPosition.Case => "case",
            _ => part
        } : part, position, description);

    internal readonly record struct Reading(Cell? Cell = null, AbsentBattery? Absent = null, Failure Error = Failure.None);

    // BAS 1.1 §3.2.1.4 requires the optional status percentage to equal Battery Level.
    // This avoids a second round-trip and combining measurements from different instants.
    internal async ValueTask<Reading> ReadAsync(bool levelReadable, bool statusReadable, TimeProvider time,
        Func<bool, Task<(Failure Error, byte[] Value)>> read)
    {
        // WinRT can express a per-characteristic refusal as either a status
        // or an exception. Preserve cancellation, link loss and all other errors.
        async ValueTask<(Failure Error, byte[] Value)> ReadField(bool details)
        {
            try { return await read(details).ConfigureAwait(false); }
            catch (Exception ex) when (DeviceErrors.From(ex) == Failure.AccessDenied)
            {
                return (Failure.AccessDenied, []);
            }
        }

        BatteryLevelStatus? status = null;
        // An uncached read has no hardware timestamp. Its start is a conservative
        // bound when a notification races the response (including a two-step read).
        var started = time.GetUtcNow();
        if (statusReadable)
        {
            var result = await ReadField(true).ConfigureAwait(false);
            if (result.Error == Failure.None)
            {
                status = BatteryServiceCodec.ReadStatus(result.Value, Position, Description);
                if (status is { } valid)
                {
                    var now = time.GetUtcNow();
                    if (!valid.Present) return new(Absent: new(Part, started <= now ? started : now));
                    if (valid.Measurement(Part, now, Position) is { } cell)
                        return new(cell with { SampledAt = started <= now ? started : now });
                }
                else if (!levelReadable ||
                    !BatteryServiceCodec.AllowsIndependentLevel(result.Value, Position, Description))
                    return new(Error: Failure.InvalidReport);
            }
            else if (!levelReadable || result.Error is not (Failure.AccessDenied or Failure.Unsupported))
                return new(Error: result.Error);
        }
        if (!levelReadable) return new(Error: Failure.Unsupported);
        var level = await ReadField(false).ConfigureAwait(false);
        if (level.Error != Failure.None) return new(Error: level.Error);
        if (BatteryServiceCodec.Parse(level.Value, Part, time.GetUtcNow()) is not { } measurement)
            return new(Error: Failure.InvalidReport);
        measurement = measurement with { Position = Position, SampledAt = started <= measurement.ReadAt ? started : measurement.ReadAt };
        return new(status?.Apply(measurement) ?? measurement);
    }

    internal Observation? Notification(ReadOnlySpan<byte> bytes, bool status, DateTimeOffset timestamp,
        DateTimeOffset now, TimeSpan sessionAge)
    {
        if (timestamp > now || now - timestamp > sessionAge) return null;
        if (status)
            return BatteryServiceCodec.StatusNotification(bytes, Part, timestamp, now, Position, Description);
        var cell = BatteryServiceCodec.Parse(bytes, Part, now);
        return cell == null ? null : Observation.Report(cell with { Position = Position, SampledAt = timestamp });
    }
}
