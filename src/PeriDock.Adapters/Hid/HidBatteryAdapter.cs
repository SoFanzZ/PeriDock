using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public sealed class HidBatteryAdapter(IStatusTransport transport, TimeProvider time)
    : IDeviceAdapter, IReceiverLinkReader, IReceiverSlotEvents
{
    IAsyncDisposable? IReceiverSlotEvents.ListenForSlotLinks(Endpoint receiver, Action<ReceiverSlotLink> publish,
        CancellationToken token) => transport is IReceiverSlotEvents source && HidPlus.NotificationPort(receiver) != null
            ? source.ListenForSlotLinks(receiver, publish, token) : null;

    public string Protocol => "hid-status";
    public AdapterSource Source => AdapterSource.CatalogHid;
    private static bool UsesWindows(Endpoint endpoint) => endpoint is
        { Link: LinkKind.Cable, UsbProperty: UsbBatteryProperty.Available, SystemPercent: >= 0 and <= 100 };
    public bool Matches(Endpoint endpoint) => !UsesWindows(endpoint) && HidCatalog.ProfileFor(endpoint) is not null;
    Capability IDeviceAdapter.Describe(Endpoint endpoint) => Capabilities(endpoint);
    public Capability Capabilities(Endpoint endpoint)
    {
        if (UsesWindows(endpoint)) return Capability.None;
        if (!endpoint.ListenOnly)
        {
            if (HidCatalog.ProfileFor(endpoint) is not { } profile) return Capability.None;
            return endpoint.AutomaticRead && profile.Protocol is HidProtocol.RazerFeature or HidProtocol.RazerAudio or HidProtocol.NinjaPower
                ? profile.Capabilities & ~Capability.Charging : profile.Capabilities;
        }
        if (HidCatalog.Match(endpoint) is not { } target || !HidCatalog.IsListenOnly(target))
            return Capability.None;
        var capabilities = target.PushOnly && target.Protocol is HidProtocol.RazerAudio or HidProtocol.Nova5 or HidProtocol.Nova7
            ? target.Capabilities & ~Capability.Charging : target.Capabilities;
        return transport is IPassiveHidTransport ? capabilities | Capability.Notifications : capabilities;
    }

    public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!endpoint.ListenOnly || !endpoint.PreviewProtocol || UsesWindows(endpoint) ||
            transport is not IPassiveHidTransport listener || HidCatalog.Match(endpoint) is not { } target ||
            !HidCatalog.IsListenOnly(target)) return ValueTask.FromResult<IAsyncDisposable?>(null);
        return ValueTask.FromResult<IAsyncDisposable?>(listener.Listen(endpoint, update, time, cancellationToken));
    }

    public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        // No alternate battery feature can be attempted during a read-only subscription.
        if (endpoint.ListenOnly || endpoint.CablePlan == CableReadPlan.CatalogOnly || transport is not IStandardBatteryReader reader)
            return ReadCatalogAsync(endpoint, cancellationToken);
        var alternate = endpoint with { StandardBatteryPreview = true };
        return StandardBatteryAdapter.Select(alternate) == null ? ReadCatalogAsync(endpoint, cancellationToken)
            : ReadDualAsync(endpoint, alternate, reader, cancellationToken);
    }

    private async Task<Observation> ReadDualAsync(Endpoint endpoint, Endpoint alternate,
        IStandardBatteryReader reader, CancellationToken cancellationToken)
    {
        // Same cancellation budget, no second vendor command. Release the claim
        // between reads. Refusal, malformed data, timeout and removal end the attempt.
        async Task<Observation> StandardAsync()
        {
            try
            {
                await using var standard = new StandardBatteryAdapter(reader, time);
                return await standard.ReadAsync(alternate, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                return BatteryProtocols.ReadFailure(ex);
            }
        }

        bool standardFirst = endpoint.CablePlan == CableReadPlan.StandardFirst;
        var first = standardFirst ? await StandardAsync().ConfigureAwait(false) :
            await ReadCatalogAsync(endpoint, cancellationToken).ConfigureAwait(false);
        if (first is not { Error: Failure.Unsupported or Failure.Unavailable, State: not LinkState.Offline,
                Stage: ReadStage.Unknown or ReadStage.Receive or ReadStage.Decode,
                Cells.Count: 0, RadioLink: null, Status: null }) return first;
        cancellationToken.ThrowIfCancellationRequested();
        return standardFirst ? await ReadCatalogAsync(endpoint, cancellationToken).ConfigureAwait(false)
            : await StandardAsync().ConfigureAwait(false);
    }

    private async Task<Observation> ReadCatalogAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (UsesWindows(endpoint) || HidCatalog.Match(endpoint) is not { PushOnly: false } target ||
            target.InputQuery && endpoint.AutomaticRead && !target.RespondingToInput ||
            target.FamilyMatch && (!target.AutoReadCandidate || endpoint.AutomaticRead &&
                target.Link != LinkKind.Cable && !target.RespondingToInput) ||
            endpoint.AutomaticRead && (!endpoint.AutoReadCandidate || !target.AutoReadCandidate || PushBattery.Supports(target) ||
                target.Link == LinkKind.Receiver && target.Protocol is HidProtocol.HidPlus or HidProtocol.RazerFeature or HidProtocol.DriverCore &&
                !target.RespondingToInput) ||
            endpoint.ListenOnly && !HidCatalog.IsListenOnly(target.Protocol) ||
            BatteryProtocols.Find(target.Protocol) is not { } plan)
            return Observation.Fault(Failure.Unsupported);
        try
        {
            using var ownership = transport.Claim(endpoint);
            cancellationToken.ThrowIfCancellationRequested();
            if (plan.Sequence is { } sequence)
                return await sequence(transport, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            if (plan.Decode is not { } decode) return Observation.Fault(Failure.Unsupported);
            var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return decode(target, reply, time.GetUtcNow());
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return BatteryProtocols.ReadFailure(ex);
        }
    }

    public async Task<Observation?> ReadLinkChangeAsync(Endpoint endpoint, ReceiverLink? previous, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (HidCatalog.Match(endpoint) is not { } target || !CompX.SupportsLinkCheck(endpoint, target))
            throw new DeviceException(Failure.Unsupported);
        using var ownership = transport.Claim(endpoint);
        return await CompX.ReadReceiverAsync(transport, endpoint, target, time, previous, token).ConfigureAwait(false);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
