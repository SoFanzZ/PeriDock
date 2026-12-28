using PeriDock.Core;

namespace PeriDock.Application.DeviceEngine;

// Normalize the immutable inventory before granting access, upgrading a binding
// or expanding receiver slots. A collision is a partial scan, never a removal.
internal static class DiscoveryBatch
{
    public static ScanResult Normalize(ScanResult scan)
    {
        var endpoints = scan.Endpoints;
        // A typical tray inventory is small. Avoid a new index on every wake.
        if (endpoints.Count <= 8)
        {
            for (int i = 1; i < endpoints.Count; i++)
                for (int j = 0; j < i; j++)
                    if (endpoints[i].Key == endpoints[j].Key) return Collapse(scan);
        }
        else
        {
            var keys = new HashSet<ChannelKey>(endpoints.Count);
            for (int i = 0; i < endpoints.Count; i++)
                if (!keys.Add(endpoints[i].Key)) return Collapse(scan);
        }
        return scan;
    }

    private static ScanResult Collapse(ScanResult scan)
    {
        var unique = new Dictionary<ChannelKey, Endpoint?>();
        foreach (var endpoint in scan.Endpoints)
        {
            if (unique.TryAdd(endpoint.Key, endpoint)) continue;
            var previous = unique[endpoint.Key];
            if (previous == null || Equivalent(previous, endpoint)) continue;
            // Once ambiguous, a third copy cannot turn a key back into a match.
            unique[endpoint.Key] = null;
            if (scan.ErrorFor(endpoint.Link) != Failure.None) continue;
            scan = endpoint.Link switch
            {
                LinkKind.Bluetooth => scan with { BluetoothError = Failure.InvalidReport,
                    LowEnergyError = scan.ErrorFor(LinkKind.BluetoothLE) },
                LinkKind.BluetoothLE => scan with { LowEnergyError = Failure.InvalidReport },
                LinkKind.GamepadWired or LinkKind.GamepadWireless => scan with { GamepadError = Failure.InvalidReport },
                _ => scan with { UsbError = Failure.InvalidReport }
            };
        }
        return scan with { Endpoints = unique.Values.OfType<Endpoint>().ToArray() };
    }

    private static bool Equivalent(Endpoint first, Endpoint second) =>
        first == second || first with { Interfaces = second.Interfaces } == second &&
        (first.Interfaces ?? []).SequenceEqual(second.Interfaces ?? []);
}
