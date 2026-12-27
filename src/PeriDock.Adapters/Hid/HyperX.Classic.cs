using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class HyperX
{
    // Only for the two Kingston layouts in Profiles. The adjacent consumer
    // control collection has the same sizes but is never a status channel.
    internal static StatusRequest Classic(StatusQuery query)
    {
        byte command = query switch
        {
            StatusQuery.Battery => 2,
            StatusQuery.Charging => 3,
            _ => throw new DeviceException(Failure.Unsupported)
        };
        var frame = new byte[62];
        ReadOnlySpan<byte> header = [6, 0, 2, 0, 0x9a, 0, 0, 0x68, 0x4a, 0x8e, 0x0a, 0, 0, 0, 0xbb];
        header.CopyTo(frame);
        frame[15] = command;
        return new(HidExchange.Output, frame, frame.Length, data => ClassicReply(data.Span, command));
    }

    private static bool ClassicReply(ReadOnlySpan<byte> data, byte command) =>
        data.Length == 62 && data[0] == 0x0b && data[2] == 0xbb && data[3] == command;

    internal static async Task<Observation> ReadClassicAsync(IStatusTransport io, Endpoint endpoint,
        TimeProvider time, CancellationToken token)
    {
        var level = await io.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!ClassicReply(level.Span, 2)) return Observation.Fault(Failure.InvalidReport);
        int percent = level.Span[7];
        // An unlinked receiver can answer with zero. No positive radio status
        // distinguishes it from an empty battery, so do not log either as 0%.
        if (percent is 0 or 255) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        if (percent > 100) return Observation.Fault(Failure.InvalidReport);
        var sampled = time.GetUtcNow();
        var charge = ChargeState.Unknown;
        try
        {
            var status = await io.QueryAsync(endpoint, StatusQuery.Charging, token).ConfigureAwait(false);
            if (ClassicReply(status.Span, 3))
                charge = status.Span[4] switch
                {
                    1 => ChargeState.Charging,
                    2 when percent == 100 => ChargeState.Full,
                    _ => ChargeState.Unknown
                };
        }
        catch (DeviceException ex) when (ex.Reason == Failure.Timeout) { /* Charge evidence is optional. */ }
        token.ThrowIfCancellationRequested();
        return Observation.Report(new Cell(Cell.Main, percent, null, Origin.VendorHid, sampled, sampled, charge));
    }
}
