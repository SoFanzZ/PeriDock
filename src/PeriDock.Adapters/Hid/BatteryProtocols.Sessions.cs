using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class BatteryProtocols
{
    private static void RegisterSessions(Action<StatusProtocol> add)
    {
        const BatteryMethod sequence = BatteryMethod.StatusSequence;
        add(new(HidProtocol.CompX, sequence, CompX.BuildRequest, Sequence: CompX.ReadAsync,
            ReviewedCable: CompX.ReviewedCable, SingleOnCable: true));
        add(new(HidProtocol.CompXControl, sequence, CompX.BuildRequest, Sequence: CompX.ReadAsync));
        add(new(HidProtocol.NinjaPower, sequence, NinjaForce.Request, Sequence: NinjaForce.ReadPowerAsync));
        add(new(HidProtocol.CloudClassic, sequence, (_, query) => HyperX.Classic(query),
            Sequence: (io, endpoint, _, time, token) => HyperX.ReadClassicAsync(io, endpoint, time, token)));
        add(new(HidProtocol.RogReceiver, sequence, RogReceiver.Request, Sequence: RogReceiver.ReadAsync));
        add(new(HidProtocol.RogAudio, sequence, RogAudio.Request, Sequence: RogAudio.ReadAsync));
        add(new(HidProtocol.RazerAudio, sequence, RazerAudio.Request, Sequence: RazerAudio.ReadAsync,
            ReviewedCable: RazerAudio.ReviewedCable));

        // These implementations have typed, restricted transports. A caller of
        // HidCatalog.Request cannot use them to issue a generic status report.
        add(new(HidProtocol.RazerFeature, sequence, NoGenericRequest, Sequence: ReadRazerAsync));
        add(new(HidProtocol.HidPlus, sequence, NoGenericRequest, Sequence: ReadHidPlusAsync));
        add(new(HidProtocol.HidPlusAudio, sequence, NoGenericRequest, Sequence: ReadHidPlusAsync));
    }

    private static StatusRequest NoGenericRequest(HidTarget target, StatusQuery query) =>
        throw new DeviceException(Failure.Unsupported);

    private static async Task<Observation> ReadRazerAsync(IStatusTransport transport, Endpoint endpoint,
        HidTarget target, TimeProvider time, CancellationToken token)
    {
        if (transport is not IRazerTransport razer) return Observation.Fault(Failure.Unsupported);
        using var box = razer.OpenRazer(endpoint);
        return await RazerStatus.ReadAsync(box, target, endpoint.ReadSessionHint, time, token).ConfigureAwait(false);
    }

    private static async Task<Observation> ReadHidPlusAsync(IStatusTransport transport, Endpoint endpoint,
        HidTarget target, TimeProvider time, CancellationToken token)
    {
        if (transport is not IHidPlusTransport logitech) return Observation.Fault(Failure.Unsupported);
        await using var session = logitech.OpenHidPlus(endpoint);
        return await HidPlus.ReadAsync(session, endpoint, target, time, token).ConfigureAwait(false);
    }

    internal static Observation ReadFailure(Exception ex)
    {
        var error = DeviceErrors.From(ex);
        return Observation.Fault(error, error switch
        {
            Failure.Timeout => LinkState.NoResponse,
            Failure.Disconnected => LinkState.Offline,
            _ => LinkState.Unknown
        }) with { Stage = ex is DeviceException device ? device.Stage : ReadStage.Unknown };
    }
}
