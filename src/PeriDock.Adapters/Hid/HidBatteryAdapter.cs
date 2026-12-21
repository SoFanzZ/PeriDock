using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public sealed class HidBatteryAdapter(IStatusTransport transport, TimeProvider time) : IDeviceAdapter
{
    public string Protocol => "hid-status";
    public bool Matches(Endpoint endpoint) => HidCatalog.Match(endpoint) is not null;
    public Capability Capabilities(Endpoint endpoint) => Matches(endpoint)
        ? Capability.Percent | Capability.Charging : Capability.None;

    public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (HidCatalog.Match(endpoint) is not { } target)
            return Observation.Fault(Failure.Unsupported);
        try
        {
            using var ownership = transport.Claim(endpoint);
            string? binding = null;
            if (target.Protocol == HidProtocol.CompX && target.Link == LinkKind.Receiver)
            {
                var link = await transport.QueryAsync(endpoint, StatusQuery.ReceiverLink, cancellationToken).ConfigureAwait(false);
                var online = CompX.Connected(link.Span);
                if (online is null) return Observation.Fault(Failure.InvalidReport);
                if (!online.Value) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                binding = CompX.Binding(link.Span, endpoint.BusId);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, cancellationToken).ConfigureAwait(false);
            var now = time.GetUtcNow();
            return target.Protocol switch
            {
                HidProtocol.CompX => CompX.Decode(reply.Span, now) with { BindingToken = binding },
                HidProtocol.Aurora => Aurora.Decode(reply.Span, now),
                HidProtocol.NuPhy => NuPhyWh80.Decode(reply.Span, now),
                HidProtocol.Evision => Evision.Decode(reply.Span, target.Link, now),
                _ => Observation.Fault(Failure.Unsupported)
            };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var error = DeviceErrors.From(ex);
            return Observation.Fault(error, error == Failure.Timeout ? LinkState.NoResponse : LinkState.Unknown);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
