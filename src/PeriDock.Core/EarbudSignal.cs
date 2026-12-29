namespace PeriDock.Core;

// A nearby signal is not an observation of a user's paired device. It carries
// no addresses or raw data, and can only enter telemetry through verified reads.
public sealed record EarbudSignal(string Model, IReadOnlyList<Cell> Cells, bool Verified)
{
    public bool Approximate => Cells.Any(c => c.TenPercentSteps);
    // A model match can narrow a preview, never establish identity. A Fast Pair
    // battery notification doesn't contain a model. Do not guess a product ID.
    public ushort? AppleProduct { get; init; }

    public bool MayPreview(Endpoint target) => !Verified && IEarbudBatterySource.CanReceive(target) &&
        EarbudModels.MatchesPreview(target, AppleProduct);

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

    static bool CanRead(Endpoint endpoint) => endpoint.SystemPercent == null && CanReceive(endpoint);

    // Classic Bluetooth may retain a stale Windows aggregate. Only the monitor
    // knows its evidence age. Normal reads still require a missing percentage.
    static bool CanReceive(Endpoint endpoint) => endpoint is
        { IsBluetooth: true, Kind: DeviceKind.Headset, Connection: LinkState.Online,
            RadioHint.Length: 32, DiscoveryError: Failure.None, PollSensitive: false } &&
        (endpoint.SystemPercent == null || endpoint is { Link: LinkKind.Bluetooth, SystemPercent: >= 0 and <= 100 });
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

    // Filtering is shared by the first packet, repeated packets and the UI.
    // An exact product ID wins over a nickname. With no ID a specific series
    // can exclude other products, but can never confirm ownership.
    public static bool MatchesPreview(Endpoint target, ushort? product)
    {
        if (target.AppleModel.HasValue) return IsKnown(product) && product == target.AppleModel;
        if (!product.HasValue) return !IsApple(target);
        if (Name(product) is not { } source) return false;
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        int index = target.Name.IndexOf("AirPods", ignoreCase);
        if (index < 0) return target.Name.Contains("Beats", ignoreCase) && source.Contains("Beats", ignoreCase);
        if (!source.StartsWith("AirPods", StringComparison.Ordinal)) return false;
        var family = target.Name.AsSpan(index + "AirPods".Length).TrimStart(" -_");
        bool pro = family.StartsWith("Pro", ignoreCase);
        bool max = family.StartsWith("Max", ignoreCase);
        if (pro || max)
        {
            if (!source.StartsWith(pro ? "AirPods Pro" : "AirPods Max", StringComparison.Ordinal)) return false;
            family = family[3..].TrimStart(" -_");
        }
        if (family.IsEmpty || !char.IsAsciiDigit(family[0])) return true;
        return (pro, max, family[0]) switch
        {
            (true, _, '1') => product == 0x200e,
            (true, _, '2') => product is 0x2014 or 0x2024,
            (true, _, '3') => product == 0x2027,
            (_, true, '1') => product is 0x200a or 0x201f,
            (_, true, '2') => product == 0x202d,
            (false, false, '1') => product == 0x2002,
            (false, false, '2') => product == 0x200f,
            (false, false, '3') => product == 0x2013,
            (false, false, '4') => product is 0x2019 or 0x201b,
            _ => false
        };
    }

    public static bool IsSingle(ushort model) =>
        model is 0x200a or 0x201f or 0x202d or 0x2003 or 0x2005 or 0x2006 or 0x2009 or 0x200c or
            0x200d or 0x2010 or 0x2017 or 0x2025;
}
