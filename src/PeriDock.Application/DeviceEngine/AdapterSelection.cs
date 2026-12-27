using PeriDock.Core;

namespace PeriDock.Application.DeviceEngine;

internal enum MatchOutcome { NoMatch, Selected, Conflicting, Failed }

internal readonly record struct AdapterSelection(MatchOutcome Outcome, IDeviceAdapter? Adapter = null,
    Capability Capabilities = Capability.None, Failure Error = Failure.None)
{
    // Only the built-in USB projection can be fulfilled entirely from the discovery
    // snapshot. An uncertain active match must never cause an extra device command.
    public static AdapterSelection Resolve(IReadOnlyList<IDeviceAdapter> adapters, Endpoint device)
    {
        // An ambiguous owner disqualifies even a generic fallback. Otherwise
        // the presence of another adapter could bypass the inventory guard.
        if (device.ConflictingUsbIdentity) return new(MatchOutcome.Conflicting);
        AdapterSelection cached = default, live = default, fallback = default;
        var error = Failure.None;
        for (int i = 0; i < adapters.Count; i++)
        {
            var adapter = adapters[i];
            try
            {
                var source = adapter.Source;
                if (!Applicable(source, device)) continue;
                var capabilities = adapter.Describe(device);
                if (capabilities == Capability.None ||
                    (device.ListenOnly && !capabilities.HasFlag(Capability.Notifications))) continue;
                if (source == AdapterSource.WindowsUsbProperty) cached = cached.Consider(adapter, capabilities);
                else if (source == AdapterSource.Fallback) fallback = fallback.Consider(adapter, capabilities);
                else live = live.Consider(adapter, capabilities);
            }
            catch (Exception ex)
            {
                var failure = DeviceErrors.From(ex);
                error = error == Failure.None || error == failure ? failure : Failure.SystemError;
            }
        }

        if (cached.Outcome != MatchOutcome.NoMatch) return cached;
        if (error != Failure.None) return new(MatchOutcome.Failed, Error: error);
        // Only a positive scoped match outranks a generic fallback. A conflict
        // at that level is terminal and cannot be bypassed by the fallback.
        return live.Outcome == MatchOutcome.NoMatch ? fallback : live;
    }

    private AdapterSelection Consider(IDeviceAdapter adapter, Capability capabilities) =>
        Outcome == MatchOutcome.NoMatch ? new(MatchOutcome.Selected, adapter, capabilities) :
        ReferenceEquals(Adapter, adapter) ? this : new(MatchOutcome.Conflicting);

    private static bool Applicable(AdapterSource source, Endpoint device) => source switch
    {
        AdapterSource.WindowsUsbProperty => device is
            { Link: LinkKind.Usb or LinkKind.Cable, Connection: LinkState.Online,
              PreviewProtocol: false, DiscoveryError: Failure.None, SystemPercent: >= 0 and <= 100 },
        AdapterSource.Bluetooth => device.IsBluetooth,
        AdapterSource.WindowsGamepad => device.IsSystemGamepad,
        AdapterSource.StandardHid => device is { StandardBatteryPreview: true, PreviewProtocol: true },
        AdapterSource.CatalogHid => !device.IsBluetooth && !device.IsSystemGamepad,
        AdapterSource.Fallback => true,
        _ => false
    };
}
