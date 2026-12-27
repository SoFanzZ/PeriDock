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
    public bool Matches(Endpoint endpoint) => !UsesWindows(endpoint) && HidCatalog.Match(endpoint) is not null;
    Capability IDeviceAdapter.Describe(Endpoint endpoint) => Capabilities(endpoint);
    public Capability Capabilities(Endpoint endpoint)
    {
        if (UsesWindows(endpoint) || HidCatalog.Match(endpoint) is not { } target) return Capability.None;
        return endpoint.ListenOnly && transport is IPassiveHidTransport && HidCatalog.IsListenOnly(target.Protocol)
            ? target.Capabilities | Capability.Notifications : target.Capabilities;
    }

    public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!endpoint.ListenOnly || !endpoint.PreviewProtocol || UsesWindows(endpoint) ||
            transport is not IPassiveHidTransport listener || HidCatalog.Match(endpoint) is not { } target ||
            !HidCatalog.IsListenOnly(target.Protocol)) return ValueTask.FromResult<IAsyncDisposable?>(null);
        return ValueTask.FromResult<IAsyncDisposable?>(listener.Listen(endpoint, update, time, cancellationToken));
    }

    public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (UsesWindows(endpoint) || HidCatalog.Match(endpoint) is not { } target)
            return Observation.Fault(Failure.Unsupported);
        try
        {
            using var ownership = transport.Claim(endpoint);
            var plan = BatteryProtocols.Find(target.Protocol);
            if (plan?.Sequence is { } sequence)
                return await sequence(transport, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            if (target.Protocol == HidProtocol.CloudClassic)
                return await HyperX.ReadClassicAsync(transport, endpoint, time, cancellationToken).ConfigureAwait(false);
            if (target.Protocol == HidProtocol.RogReceiver)
                return await RogReceiver.ReadAsync(transport, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            if (target.Protocol == HidProtocol.RogAudio)
                return await RogAudio.ReadAsync(transport, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            if (target.Protocol == HidProtocol.RazerAudio)
                return await RazerAudio.ReadAsync(transport, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            if (target.Protocol == HidProtocol.RazerFeature)
            {
                if (transport is not IRazerTransport razer) return Observation.Fault(Failure.Unsupported);
                using var box = razer.OpenRazer(endpoint);
                return await RazerStatus.ReadAsync(box, target, time, cancellationToken).ConfigureAwait(false);
            }
            if (target.Protocol is HidProtocol.HidPlus or HidProtocol.HidPlusAudio)
            {
                if (transport is not IHidPlusTransport logitech) return Observation.Fault(Failure.Unsupported);
                await using var session = logitech.OpenHidPlus(endpoint);
                return await HidPlus.ReadAsync(session, endpoint, target, time, cancellationToken).ConfigureAwait(false);
            }
            if (target.Protocol is HidProtocol.CompX or HidProtocol.CompXControl && target.Link == LinkKind.Receiver)
                return (await ReadReceiverAsync(endpoint, target, null, cancellationToken).ConfigureAwait(false))!;
            cancellationToken.ThrowIfCancellationRequested();
            var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var now = time.GetUtcNow();
            return target.Protocol switch
            {
                _ when plan?.Decode is { } decode => decode(target, reply.Span, now),
                HidProtocol.CompX or HidProtocol.CompXControl =>
                    CompX.Decode(reply.Span, now, (target.Capabilities & Capability.Charging) != 0),
                HidProtocol.HecateG5M => HecateMouse.Decode(reply.Span, now),
                HidProtocol.CenturionF2 => CenturionF2.Decode(reply.Span, now),
                HidProtocol.Slipstream => Slipstream.Decode(target.Collection.Pid, reply.Span, now),
                HidProtocol.Centurion => Centurion.Decode(target.Collection.Pid, reply.Span, now),
                HidProtocol.Flydigi => Flydigi.Decode(target.Collection.Pid, reply.Span, now),
                HidProtocol.Retro87 => Retro87.Decode(reply.Span, now),
                HidProtocol.GameSirInfo or HidProtocol.GameSirNova => GameSir.Decode(target.Protocol, reply.Span, now),
                HidProtocol.CompXSingle => CompX.Decode(reply.Span, now),
                HidProtocol.SonixLevel or HidProtocol.SonixInfo or HidProtocol.SonixPage or HidProtocol.SonixWide =>
                    Sonix.Decode(target.Protocol, reply.Span, now, target.StatusProduct),
                HidProtocol.MchoseGlw or HidProtocol.SemicoKeyboard =>
                    KeyboardStatus.Decode(target.Protocol, reply.Span, now),
                HidProtocol.MchoseInfo => MchoseInfo.Decode(target, reply.Span, now),
                HidProtocol.RogDirect => RogDirect.Decode(target, reply.Span, now),
                HidProtocol.ByShared or HidProtocol.ByKeyboard or HidProtocol.ByControl =>
                    ByKeyboard.Decode(target.Protocol, reply.Span, now),
                HidProtocol.ByV4 => ByV4.Decode(reply.Span, now),
                HidProtocol.Keychron8K or HidProtocol.VgnKc2 =>
                    Keychron.Decode(reply.Span, now, (target.Capabilities & Capability.Charging) != 0),
                HidProtocol.Aerox or HidProtocol.Aerox2 or HidProtocol.Nova5 or HidProtocol.Nova7 or
                    HidProtocol.NovaHub or HidProtocol.GameBuds or HidProtocol.Arctis7Plus =>
                    SteelSeries.Decode(target, reply.Span, now),
                _ when HidCatalog.IsListenOnly(target.Protocol) => PassiveStatus.Decode(target, reply.Span, now),
                HidProtocol.CounterBoard or HidProtocol.VgnBoard or HidProtocol.CherryBoard or HidProtocol.CherryBoard2
                    or HidProtocol.Aula8K => BoardStatus.Decode(target, reply.Span, now),
                HidProtocol.AtkN9 or HidProtocol.NovaStation or HidProtocol.MHub or HidProtocol.MchoseV9 or
                    HidProtocol.MchoseMc or HidProtocol.BragiAudio or HidProtocol.Hecate =>
                    HeadsetStatus.Decode(target.Protocol, reply.Span, now),
                HidProtocol.Haste2 or HidProtocol.Pulsefire or HidProtocol.CloudIII or HidProtocol.CloudAlpha or
                HidProtocol.CloudFlight2 =>
                    HyperX.Decode(target.Protocol, reply, now),
                HidProtocol.Aurora => Aurora.Decode(reply.Span, now, target.Link),
                HidProtocol.NuPhy => NuPhyWh80.Decode(reply.Span, now),
                HidProtocol.Evision => Evision.Decode(reply.Span, target.Link, now),
                _ => Observation.Fault(Failure.Unsupported)
            };
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            return ReadFailure(ex);
        }
    }

    private static Observation ReadFailure(Exception ex)
    {
        var error = DeviceErrors.From(ex);
        return Observation.Fault(error, error switch
        {
            Failure.Timeout => LinkState.NoResponse,
            Failure.Disconnected => LinkState.Offline,
            _ => LinkState.Unknown
        });
    }

    private static bool SupportsLinkCheck(Endpoint endpoint, HidTarget target) =>
        endpoint is { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, PreviewProtocol: false,
            ListenOnly: false, PollSensitive: false, ReceiverSlots: 0 } &&
        target is { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, Protocol: HidProtocol.CompX,
            Vendor: Vendor.Atk, RequiresPreview: false, Collection: { Vid: 0x373B, Pid: 0x1303, Revision: 0x0120 } };

    public async Task<Observation?> ReadLinkChangeAsync(Endpoint endpoint, ReceiverLink? previous, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (HidCatalog.Match(endpoint) is not { } target || !SupportsLinkCheck(endpoint, target))
            throw new DeviceException(Failure.Unsupported);
        using var ownership = transport.Claim(endpoint);
        return await ReadReceiverAsync(endpoint, target, previous, token).ConfigureAwait(false);
    }

    // Share one claim and one validated link reply for both normal reads and wake-up.
    // Never request the battery of a sleeping child or renew an unchanged reading's age.
    private async Task<Observation?> ReadReceiverAsync(Endpoint endpoint, HidTarget target, ReceiverLink? previous,
        CancellationToken token)
    {
        var link = await transport.QueryAsync(endpoint, StatusQuery.ReceiverLink, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (CompX.Connected(link.Span) is not { } online) throw new DeviceException(Failure.InvalidReport);
        string? binding = online && !target.RequiresPreview ? CompX.Binding(link.Span, endpoint.BusId) : null;
        ReceiverLink? current = SupportsLinkCheck(endpoint, target) ? new ReceiverLink(online, binding) : null;
        if (previous.HasValue && previous == current) return null;
        if (!online) return Observation.Fault(Failure.Disconnected, LinkState.Offline) with { RadioLink = current };
        try
        {
            var reply = await transport.QueryAsync(endpoint, StatusQuery.Battery, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return CompX.Decode(reply.Span, time.GetUtcNow(), (target.Capabilities & Capability.Charging) != 0)
                with { BindingToken = binding, RadioLink = current };
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            // The receiver already confirmed a different owner or a returning
            // radio. A failed battery exchange must not leave the old level live.
            return ReadFailure(ex) with { RadioLink = current };
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
