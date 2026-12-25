namespace PeriDock.Core;

public enum DeviceKind { Other, Mouse, Keyboard, Headset, Receiver }
public enum LinkKind { Bluetooth, BluetoothLE, Receiver, Cable, Usb, NearLink }
public enum LinkState { Unknown, Online, Offline, NoResponse }
public enum Origin { Windows, Gatt, VendorHid, PassiveHid, StandardHid }
public enum PowerSource { Unknown, Battery, External }
public enum ChargeState { Unknown, Discharging, Charging, Full, NotCharging }
public enum BatteryTier { Empty, Low, Medium, High, Full }
public enum BatteryPosition { Unspecified, Main, Left, Right, Case }
public enum Failure { None, Unsupported, AccessDenied, Busy, Timeout, Disconnected, InvalidReport, Unavailable, Pending, SystemError, PreviewDisabled, Cached }
public enum Vendor { Other, Atk, Lamzu, NuPhy, Huawei }

[Flags]
public enum Capability
{
    None = 0, Percent = 1, Tier = 2, Charging = 4, Power = 8, Notifications = 16,
    MultipleCells = 32, Firmware = 64, Dpi = 128, ReportRate = 256, KeyboardMode = 512, NoiseControl = 1024
}

// An opaque identity, distinct from display names and from the shared transport lock.
public readonly record struct ChannelKey(string Instance, LinkKind Link, int? Slot = null, string? Child = null)
{
    public string Id => $"{Instance}.{(int)Link}.{Slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}.{Child ?? "-"}";
}

public sealed record HidInterface(string HandleKey, ushort Vid, ushort Pid, ushort Revision, int Interface,
    ushort Page, ushort Usage, int InputLength, int OutputLength, int FeatureLength)
{
    public string ProductId => $"{Vid:X4}:{Pid:X4}";
}

public sealed record Endpoint(ChannelKey Key, string Name, DeviceKind Kind, LinkState Connection,
    Vendor Vendor = Vendor.Other, int? SystemPercent = null, IReadOnlyList<HidInterface>? Interfaces = null,
    string? ConfirmedIdentity = null, Failure DiscoveryError = Failure.None, string? Label = null, bool PreviewProtocol = false)
{
    // Ephemeral, pseudonymous correlation hints. They are not display names,
    // persistent grouping keys, or protocol-confirmed identity.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ContainerHint { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RadioHint { get; init; }
    public string Id => Key.Id;
    public string BusId => Key.Instance;
    public LinkKind Link => Key.Link;
    public bool IsBluetooth => Link is LinkKind.Bluetooth or LinkKind.BluetoothLE;
}

public sealed record Cell(string Part, int? Percent, BatteryTier? Tier, Origin Source,
    DateTimeOffset ReadAt, DateTimeOffset? SampledAt, ChargeState Charge = ChargeState.Unknown,
    PowerSource Power = PowerSource.Unknown, decimal? Volts = null,
    BatteryPosition Position = BatteryPosition.Unspecified)
{
    public const string Main = "main";
    public bool IsValid => !string.IsNullOrWhiteSpace(Part) && Part.Length <= 40 && !Part.Any(char.IsControl)
        && Enum.IsDefined(Source) && Enum.IsDefined(Charge) && Enum.IsDefined(Power) && Enum.IsDefined(Position)
        && (Tier is null || Enum.IsDefined(Tier.Value))
        && (Percent is >= 0 and <= 100 || (Percent is null && (Tier is not null || Volts is > 0)))
        && (Volts is null or > 0) && (SampledAt is null || SampledAt <= ReadAt);
}

public sealed record Observation(LinkState State, IReadOnlyList<Cell> Cells, Failure Error = Failure.None,
    string? BindingToken = null, DeviceFeatures? Features = null, bool IsSnapshot = false)
{
    public const int MaxParts = 32;
    public bool HasValidCells(DateTimeOffset now) => Cells is { Count: > 0 and <= MaxParts }
        && Cells.All(c => c is { IsValid: true } && c.ReadAt <= now)
        && Cells.Select(c => c.Part).Distinct(StringComparer.Ordinal).Count() == Cells.Count;

    public static Observation Fault(Failure error, LinkState state = LinkState.Unknown) => new(state, [], error);
    public static Observation Report(params Cell[] cells) => new(LinkState.Online, cells);
}

public sealed record DeviceFeatures(string? Firmware = null, int? Dpi = null, int? ConfiguredRateHz = null,
    string? KeyboardMode = null, string? NoiseControl = null);
