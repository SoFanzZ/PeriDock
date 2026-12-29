namespace PeriDock.Core;

// A nearby signal is not an observation of a user's paired device. It carries
// no addresses or raw data, and can only enter telemetry through verified reads.
public sealed record EarbudSignal(string Model, IReadOnlyList<Cell> Cells, bool Verified)
{
    public bool Approximate => Cells.Any(c => c.TenPercentSteps);
    // A model match can narrow a preview, never establish identity. A Fast Pair
    // battery notification doesn't contain a model. Do not guess a product ID.
    public ushort? AppleProduct { get; init; }

    public bool MayPreview(Endpoint target) => !Verified && IEarbudBatterySource.CanRead(target) &&
        (AppleProduct.HasValue
            ? EarbudModels.IsKnown(AppleProduct) && (target.AppleModel.HasValue
                ? target.AppleModel == AppleProduct : EarbudModels.IsApple(target))
            : !target.AppleModel.HasValue && !EarbudModels.IsApple(target));

    // An unknown model cannot rule out a competing endpoint, even when Windows
    // supplies a battery for that endpoint or it is hidden from the panel.
    public bool HasOtherTarget(Endpoint target, Endpoint other) => other.Id != target.Id &&
        other is { IsBluetooth: true, Kind: DeviceKind.Headset, Connection: LinkState.Online } &&
        (AppleProduct == null || other.AppleModel == null || other.AppleModel == AppleProduct);
}

public interface IEarbudBatterySource
{
    // A scan skipped during the quiet interval is Pending. A completed
    // scan may return a display-only, unverified nearby signal. Only an
    // exact match may enter the measurement path.
    Task<EarbudSignal?> ReadAsync(Endpoint endpoint, CancellationToken token);

    static bool CanRead(Endpoint endpoint) => endpoint is
        { IsBluetooth: true, Kind: DeviceKind.Headset, Connection: LinkState.Online, SystemPercent: null,
            RadioHint.Length: 32, DiscoveryError: Failure.None, PollSensitive: false };
}

public static class EarbudModels
{
    // Bluetooth Device ID product, not USB PID. Unknown products may encode
    // their cells differently and are not interpreted as dual earbuds.
    public static string? Name(ushort? model) => model switch
    {
        0x2002 => "AirPods",
        0x200f => "AirPods 2",
        0x2013 => "AirPods 3",
        0x2019 => "AirPods 4",
        0x201b => "AirPods 4 ANC",
        0x200e => "AirPods Pro",
        0x2014 => "AirPods Pro 2",
        0x2024 => "AirPods Pro 2 USB-C",
        0x2027 => "AirPods Pro 3",
        0x200a => "AirPods Max",
        0x201f => "AirPods Max USB-C",
        0x202d => "AirPods Max 2",
        0x2003 => "Powerbeats 3",
        0x2005 => "BeatsX",
        0x2006 => "Beats Solo 3",
        0x2009 => "Beats Studio 3",
        0x200c => "Beats Solo Pro",
        0x200d => "Powerbeats 4",
        0x2010 => "Beats Flex",
        0x2017 => "Beats Studio Pro",
        0x2025 => "Beats Solo 4",
        0x200b => "Powerbeats Pro",
        0x201d => "Powerbeats Pro 2",
        0x2012 => "Beats Fit Pro",
        0x2011 => "Beats Studio Buds",
        0x2016 => "Beats Studio Buds+",
        _ => null
    };

    public static bool IsKnown(ushort? model) => Name(model) != null;

    // Names are a UI hint only. Never authorize an automatic match from a name.
    public static bool IsApple(Endpoint endpoint) => IsKnown(endpoint.AppleModel) ||
        endpoint.Name.Contains("AirPods", StringComparison.OrdinalIgnoreCase) ||
        endpoint.Name.Contains("Beats", StringComparison.OrdinalIgnoreCase);

    public static bool IsSingle(ushort model) =>
        model is 0x200a or 0x201f or 0x202d or 0x2003 or 0x2005 or 0x2006 or 0x2009 or 0x200c or
            0x200d or 0x2010 or 0x2017 or 0x2025;
}
