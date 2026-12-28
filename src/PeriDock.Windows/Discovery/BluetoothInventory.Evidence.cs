using System.Text.RegularExpressions;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static partial class BluetoothInventory
{
    [GeneratedRegex(@"[&_][0-9a-f]{12}(?=[_\\&]|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AddressPattern();

    // A devnode can contain the same address twice, or have none at all.
    // Contradictory IDs must be discarded before considering container fallback.
    internal static bool TryNodeAddress(string id, out string? address)
    {
        address = null;
        bool root = id.StartsWith(@"BTHENUM\DEV_", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"BTHLE\DEV_", StringComparison.OrdinalIgnoreCase);
        int required = root ? id.IndexOf('_') : -1;
        foreach (var match in AddressPattern().EnumerateMatches(id))
        {
            if (required >= 0 && match.Index != required) return false;
            required = -1;
            var token = id.AsSpan(match.Index + 1, 12);
            if (token.Equals("000000000000", StringComparison.Ordinal) ||
                token.Equals("FFFFFFFFFFFF", StringComparison.OrdinalIgnoreCase) ||
                address != null && !token.Equals(address, StringComparison.OrdinalIgnoreCase))
            {
                address = null;
                return false;
            }
            address ??= token.ToString().ToUpperInvariant();
        }
        return required < 0;
    }

    private static string? Normalize(string? address)
    {
        if (address is { Length: 12 }) return IsAddress(address) ? address.ToUpperInvariant() : null;
        if (address is not { Length: 17 } || address[2] is not (':' or '-')) return null;
        Span<char> digits = stackalloc char[12];
        for (int i = 0, j = 0; i < address.Length; i++)
        {
            if (i % 3 == 2)
            {
                if (address[i] != address[2]) return null;
                continue;
            }
            if (!char.IsAsciiHexDigit(address[i])) return null;
            digits[j++] = char.ToUpperInvariant(address[i]);
        }
        return digits.SequenceEqual("000000000000") || digits.SequenceEqual("FFFFFFFFFFFF") ? null : new(digits);
    }

    private static bool IsAddress(string? value)
    {
        if (value is not { Length: 12 } || value == "000000000000" ||
            value.Equals("FFFFFFFFFFFF", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (char digit in value)
            if (!char.IsAsciiHexDigit(digit)) return false;
        return true;
    }

    internal static string? RadioHint(string? address) =>
        Normalize(address) is { } normalized ? DeviceNames.Key("radio:" + normalized) : null;

    internal static BatteryMatch MatchLevel(string? address, Guid? container, LevelSnapshot snapshot,
        byte? endpointLevel = null, byte? endpointCharging = null, bool allowContainerFallback = true)
    {
        var direct = new BatteryProperties();
        if (endpointLevel is <= 100) direct.Add(endpointLevel, endpointCharging);
        if (snapshot.Error != Failure.None)
            return direct.Percent.HasValue && snapshot.Error != Failure.InvalidReport
                ? Result(direct) : new(null, snapshot.Error);

        var normalized = Normalize(address);
        bool scoped = DeviceNames.ValidContainer(container);
        bool fallback = allowContainerFallback && scoped;
        if (!fallback && normalized == null) return Result(direct);
        // Keep exact and fallback evidence independent, including the charging
        // bits. An exact match wins even if other radios share this container.
        var matched = direct;
        var local = direct;
        bool hasMatch = false;
        string? localAddress = normalized;
        Guid? owner = null;
        for (int i = 0; i < snapshot.Items.Count; i++)
        {
            var node = snapshot.Items[i];
            if (normalized != null && node.Address == normalized && node.Value.HasValue)
            {
                if (DeviceNames.ValidContainer(node.Container))
                {
                    if (scoped && node.Container != container) continue;
                    if (owner != null && owner != node.Container)
                        return direct.Percent.HasValue ? Result(direct) : new(null, Failure.InvalidReport);
                    owner = node.Container;
                }
                hasMatch = true;
                matched.Add(node.Value, node.ChargingState);
            }
            else if (fallback && node.Container == container)
            {
                if (IsAddress(node.Address))
                {
                    if (localAddress != null && localAddress != node.Address) fallback = false;
                    localAddress = node.Address;
                }
                local.Add(node.Value, node.ChargingState);
            }
        }
        if (hasMatch) return Result(matched);
        if (allowContainerFallback && scoped && !fallback) return new(null, Failure.InvalidReport);
        return Result(fallback ? local : direct);

        static BatteryMatch Result(BatteryProperties properties) => properties.Invalid || properties.Conflicting
            ? new(null, Failure.InvalidReport) : new(properties.Percent, Failure.None, properties.Charging);
    }
}
