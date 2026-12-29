namespace PeriDock.Core;

public enum DeviceKind { Other, Mouse, Keyboard, Headset, Receiver, Gamepad }
public enum LinkKind { Bluetooth, BluetoothLE, Receiver, Cable, Usb, NearLink, GamepadWireless, GamepadWired }
public enum LinkState { Unknown, Online, Offline, NoResponse }
public enum Origin : byte { Windows, Gatt, VendorHid, PassiveHid, StandardHid, BluetoothAdvert }
// A descriptor explanation only. No value in this enum grants permission.
public enum BatteryMethod : byte { Unspecified, StandardFeature, StatusReport, StatusSequence, PassiveReport }
public enum PowerSource { Unknown, Battery, External }
public enum ChargeState { Unknown, Discharging, Charging, Full, NotCharging }
public enum BatteryTier { Empty, Low, Medium, High, Full }
public enum BatteryPosition { Unspecified, Main, Left, Right, Case }
public enum UsbBatteryProperty { NotUsed, Missing, Conflicting, Invalid, Available }
// Diagnostic classification from public descriptors only. Never used to authorize transport access.
public enum UsbMatch { Unknown, IdentificationOnly, LayoutMismatch, Ambiguous, Preview, VerifiedPath }
public enum Failure { None, Unsupported, AccessDenied, Busy, Timeout, Disconnected, InvalidReport, Unavailable, Pending, SystemError, PreviewDisabled, Cached }
public enum Vendor { Other, Atk, Lamzu, NuPhy, Huawei, LunaFury }

[Flags]
public enum Capability
{
    None = 0, Percent = 1, Tier = 2, Charging = 4, Power = 8, Notifications = 16,
    MultipleCells = 32, Firmware = 64, Dpi = 128, ReportRate = 256, KeyboardMode = 512, NoiseControl = 1024,
    Voltage = 2048, PassiveEarbudScan = 4096
}

// An opaque identity, distinct from display names and from the shared transport lock.
public readonly record struct ChannelKey(string Instance, LinkKind Link, int? Slot = null, string? Child = null)
{
    public string Id => $"{Instance}.{(int)Link}.{Slot?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}.{Child ?? "-"}";

    // Reconstruct a saved channel only from the canonical opaque key. This never resolves a path.
    public static bool TryParse(string id, out ChannelKey key)
    {
        key = default;
        if (id.Length is < 7 or > 180) return false;
        var fields = id.Split('.');
        if (fields.Length != 4 || fields[0].Length is 0 or > 128 ||
            !fields[0].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
            fields[1].Length != 1 || !char.IsAsciiDigit(fields[1][0])) return false;
        var link = (LinkKind)(fields[1][0] - '0');
        if (!Enum.IsDefined(link)) return false;
        // Windows gamepad identities were introduced as opaque 128-bit hex keys.
        // Do not reinterpret an arbitrary previously invalid suffix as a remembered controller.
        if (link is LinkKind.GamepadWireless or LinkKind.GamepadWired &&
            (fields[0].Length != 32 || !fields[0].All(char.IsAsciiHexDigitUpper))) return false;
        int? slot = null;
        if (fields[2] != "-")
        {
            if (link != LinkKind.Receiver || !int.TryParse(fields[2], System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var index)) return false;
            slot = index;
        }
        var child = fields[3] == "-" ? null : fields[3];
        if (child != null && (slot == null || child.Length != 32 || !child.All(char.IsAsciiHexDigit))) return false;
        var candidate = new ChannelKey(fields[0], link, slot, child);
        if (candidate.Id != id) return false;
        key = candidate;
        return true;
    }
}

public enum BatteryField { Strength, RelativeStateOfCharge }

[Flags]
public enum BatterySignals : byte { None = 0, Charging = 1, Discharging = 2, Full = 4 }

// Omit the standard eight-bit widths from the stored authorization
// fingerprint. Preserve each non-standard width, even if the total report
// length stays the same, so a new layout requires a fresh identity check.
public readonly record struct BatterySignalWidths(byte Charging = 0, byte Discharging = 0, byte Full = 0)
{
    internal bool Fits(BatterySignals enabled) =>
        Valid(Charging, enabled & BatterySignals.Charging) &&
        Valid(Discharging, enabled & BatterySignals.Discharging) && Valid(Full, enabled & BatterySignals.Full);

    private static bool Valid(byte bits, BatterySignals flag) => bits == 0 ||
        flag != 0 && bits is >= 2 and <= 32 and not 8;

    internal int BitCount(BatterySignals enabled) =>
        Size(Charging, enabled & BatterySignals.Charging) +
        Size(Discharging, enabled & BatterySignals.Discharging) + Size(Full, enabled & BatterySignals.Full);

    private static int Size(byte bits, BatterySignals flag) => flag == 0 ? 0 : bits == 0 ? 8 : bits;
}

public sealed record BatteryFeature(byte ReportId, ushort Collection, ushort Bits, int Minimum, int Maximum, bool HasNull)
{
    public BatteryField Field { get; init; }
    // Omit the default to preserve the saved descriptor fingerprint of
    // existing Feature reports. Input-only gauges never use GetFeature.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool InputOnly { get; init; }
    // Only same-report status fields whose logical range is exactly 0..1.
    // Button fields and scalar values use different Windows parser calls.
    public BatterySignals ValueSignals { get; init; }
    public BatterySignals ButtonSignals { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public BatterySignalWidths SignalWidths { get; init; }
    public BatterySignals Signals => ValueSignals | ButtonSignals;
    // A 7-bit percentage and a 1-bit state may share the last byte. Count
    // only the minimum payload. The Windows HID parser owns actual offsets.
    public int MinimumBytes => 1 + (Bits + SignalWidths.BitCount(ValueSignals) +
        System.Numerics.BitOperations.PopCount((uint)ButtonSignals) + 7) / 8;
    public bool IsValid =>
        (!InputOnly || Bits is 8 or 16 or 32 && Signals == BatterySignals.None) &&
        (Signals & ~(BatterySignals.Charging | BatterySignals.Discharging | BatterySignals.Full)) == 0 &&
        (ValueSignals & ButtonSignals) == 0 && SignalWidths.Fits(ValueSignals) && Minimum >= 0 && Maximum > Minimum &&
        (Bits is >= 2 and <= 16 && Maximum < (1 << Bits) || Bits == 32 && Minimum == 0 && Maximum == 100) &&
        (Field == BatteryField.Strength || Field == BatteryField.RelativeStateOfCharge && Minimum == 0 && Maximum == 100);
}

// An exclusive report per direction, when the vendor uses different IDs.
public readonly record struct HidReportIds(byte Output, byte Input);

public sealed record HidInterface(string HandleKey, ushort Vid, ushort Pid, ushort Revision, int Interface,
    ushort Page, ushort Usage, int InputLength, int OutputLength, int FeatureLength)
{
    public string ProductId => $"{Vid:X4}:{Pid:X4}";
    // Windows may append a class reference (e.g. \KBD) only to the HID path.
    // Used for wake hints, never for opening an interface or granting access.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? InputSourceAlias { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public BatteryFeature? BatteryFeature { get; init; }
    // Only when the standard battery collection has a different USB product string
    // from the card label. Never expose a sibling's product in diagnostics.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? BatteryProductKey { get; init; }
    // Optional descriptor metadata, never the contents of an input report.
    [System.Text.Json.Serialization.JsonIgnore]
    public byte? DedicatedReport { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public HidReportIds? DirectionalReports { get; init; }
    // An exact pair of full-width status arrays alongside other numbered
    // vendor reports. Never reused as proof of a dedicated channel.
    [System.Text.Json.Serialization.JsonIgnore]
    public HidReportIds? SharedReports { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? StatusBusKey { get; init; }
    // Local descriptor proof only. Never inferred from the maximum Feature length.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool UnnumberedFeature { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public byte? PointerReport { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public byte? CollectionNumber { get; init; }
}

public enum CableReadPlan : byte { CatalogOnly, CatalogFirst, StandardFirst }

// Eligibility and permission remain separate. Non-default triggers narrow the
// allowed operation for an automatic grant, never for an unrelated connection.
public enum AutomaticReadTrigger : byte { Poll, Push, Activity }

// A weak key scoped to a live read session. It contains neither readings nor access rights.
public sealed class BatterySessionHint { }

public sealed record Endpoint(ChannelKey Key, string Name, DeviceKind Kind, LinkState Connection,
    Vendor Vendor = Vendor.Other, int? SystemPercent = null, IReadOnlyList<HidInterface>? Interfaces = null,
    string? ConfirmedIdentity = null, Failure DiscoveryError = Failure.None, string? Label = null, bool PreviewProtocol = false)
{
    // Ephemeral, pseudonymous correlation hints. They are not display names,
    // persistent grouping keys, or protocol-confirmed identity.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ContainerHint { get; init; }
    // Projected by the monitor only. Never part of discovery or a slot's routing key.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PhysicalIdentity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RecentTransition { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SkipPhysicalIdentityProbe { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public BatterySessionHint? ReadSessionHint { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? RadioHint { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public ushort? AppleModel { get; init; }
    // Cache the canonical string only alongside its immutable key. A record copy
    // with a new transport or receiver child must also acquire the new identity.
    public ChannelKey Key
    {
        get;
        init
        {
            field = value;
            Id = value.Id;
        }
    } = Key;

    public string Id { get; private init; } = Key.Id;
    public string BusId => Key.Instance;
    // Compare the live interface, not battery state or a time of observation.
    // A slot's display name is transient and may be cleared when closing it.
    public bool SameHardware(Endpoint other, bool releasingSlot = false) =>
        Key == other.Key && Name == other.Name && ConfirmedIdentity == other.ConfirmedIdentity &&
        RadioHint == other.RadioHint && AppleModel == other.AppleModel &&
        Vendor == other.Vendor && ContainerHint == other.ContainerHint && BatteryProtocol == other.BatteryProtocol &&
        ReceiverSlots == other.ReceiverSlots && FixedReceiverRoles == other.FixedReceiverRoles &&
        (releasingSlot && ReceiverSlots > 0 || Label == other.Label && Kind == other.Kind) &&
        (Interfaces ?? []).SequenceEqual(other.Interfaces ?? []);
    public LinkKind Link => Key.Link;
    public bool IsBluetooth => Link is LinkKind.Bluetooth or LinkKind.BluetoothLE;
    // Windows exposes a single charging bit. Neither USB presence nor a 100%
    // reading proves that the peripheral has completed a charge.
    public bool? SystemCharging { get; init; }
    public ChargeState SystemCharge => SystemCharging switch
    {
        true => ChargeState.Charging, false => ChargeState.NotCharging, null => ChargeState.Unknown
    };
    public bool IsSystemGamepad => Link is LinkKind.GamepadWireless or LinkKind.GamepadWired;
    public bool StandardBatteryPreview { get; init; }
    // Passed to a single read after automatic admission. Never a discovery flag.
    [System.Text.Json.Serialization.JsonIgnore]
    public CableReadPlan CablePlan { get; init; }
    // Derived from the current descriptors. These fields do not grant access to a device.
    [System.Text.Json.Serialization.JsonIgnore]
    public BatteryMethod Method { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string? BatteryProtocol { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AutoReadCandidate { get; init; }
    // A shared protocol can identify the connection without identifying a retail model.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FamilyMatch { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public AutomaticReadTrigger AutomaticTrigger { get; init; }
    // Set by the monitor for the duration of an admitted automatic operation.
    // A protocol must never fall back to a manual sequence if this is true.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AutomaticRead { get; init; }
    // Ephemeral evidence for one admitted read only, never carried over from discovery.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool RespondingToInput { get; init; }
    // Only catalogued single-device layouts may share one activity budget
    // between two separate pointer collections.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DualPointer { get; init; }
    // Some radio firmware treats a status read as activity or drops the link
    // after a burst of requests. This is assigned by the compiled profile.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PollSensitive { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public UsbBatteryProperty UsbProperty { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public UsbMatch UsbMatch { get; init; }
    // A known report layout cannot establish battery ownership when another
    // input in the same USB container identifies a different device.
    public bool ConflictingUsbIdentity => UsbMatch == UsbMatch.Ambiguous && UsbProperty == UsbBatteryProperty.Conflicting;
    // Zero for devices without per-slot discovery. A slot is an address, not proof of a paired device.
    [System.Text.Json.Serialization.JsonIgnore]
    public int ReceiverSlots { get; init; }
    // A keyboard/mouse port can expose a model but no unique child ID. Keep
    // telemetry local to the active selection, never identify a device by PID.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FixedReceiverRoles { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ListenOnly { get; init; }
    public bool IsWired => Link is LinkKind.Cable or LinkKind.GamepadWired;
    public bool ConfirmsPresence => Connection == LinkState.Online && (IsWired || IsSystemGamepad ||
        IsBluetooth && Kind is DeviceKind.Headset or DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Gamepad);
}

public sealed record Cell(string Part, int? Percent, BatteryTier? Tier, Origin Source,
    DateTimeOffset ReadAt, DateTimeOffset? SampledAt, ChargeState Charge = ChargeState.Unknown,
    PowerSource Power = PowerSource.Unknown, decimal? Volts = null,
    BatteryPosition Position = BatteryPosition.Unspecified)
{
    public const string Main = "main";
    public BatterySteps? Steps { get; init; }
    // Keep the stable v11 settings format. Re-establish this comparison
    // baseline from the current device rather than a previous process.
    [System.Text.Json.Serialization.JsonIgnore]
    public RawGauge? Gauge { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool TenPercentSteps { get; init; }
    // Some devices replace the gauge with a charging code. Only an explicit
    // live observation may clear a previous gauge in this way.
    public bool ChargeOnly { get; init; }
    private bool HasMeasurement => ChargeOnly
        ? Percent == null && Tier == null && Volts == null && Charge == ChargeState.Charging &&
            Source == Origin.VendorHid && SampledAt.HasValue
        : Percent is >= 0 and <= 100 || (Percent is null && (Tier is not null || Volts is > 0));
    // Reused by live display, alerts and history. Avoid an enumerator allocation
    // for every check of a short part ID.
    internal static bool ValidPart(string? part)
    {
        if (part is not { Length: > 0 and <= 40 } || string.IsNullOrWhiteSpace(part)) return false;
        foreach (char c in part)
            if (char.IsControl(c)) return false;
        return true;
    }

    public bool IsValid => ValidPart(Part)
        && Enum.IsDefined(Source) && Enum.IsDefined(Charge) && Enum.IsDefined(Power) && Enum.IsDefined(Position)
        && (Tier is null || Enum.IsDefined(Tier.Value))
        && (!TenPercentSteps || Source == Origin.BluetoothAdvert && Percent % 10 == 0)
        && HasMeasurement && (Gauge == null || Gauge.Describes(this))
        && (Steps is null || Steps is { IsValid: true } && Tier.HasValue && Percent == null)
        && (Volts is null or > 0) && (SampledAt is null || SampledAt <= ReadAt);
}

// An explicit BAS "battery not present" is evidence about one part only.
// It is never a sample, and is not persisted in last readings or history.
public sealed record AbsentBattery(string Part, DateTimeOffset ObservedAt);

// A BAS indication may change power state independently of the gauge.
// It is never a standalone measurement, cache refresh or history sample.
public sealed record BatteryStatusUpdate(string Part, DateTimeOffset ObservedAt, ChargeState Charge, PowerSource Power);

public sealed record Observation(LinkState State, IReadOnlyList<Cell> Cells, Failure Error = Failure.None,
    string? BindingToken = null, DeviceFeatures? Features = null, bool IsSnapshot = false)
{
    public const int MaxParts = 32;
    // A nearby radio can be another person's headset. Never include this
    // preview in Cells, persisted readings, diagnostics, history or alerts.
    [System.Text.Json.Serialization.JsonIgnore]
    public EarbudSignal? NearbyEarbuds { get; init; }
    // A protocol-confirmed, vendor-scoped digest of one unit across transports.
    // Never a raw serial number or a replacement for the receiver's BindingToken.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? PhysicalIdentity { get; init; }
    // Present only after a verified receiver status reply, never inferred from USB presence.
    public ReceiverLink? RadioLink { get; init; }
    // Diagnostics only. A valid fallback reading remains a successful observation.
    public Failure DirectReadError { get; init; }
    public ReadStage Stage { get; init; }
    public DeviceKind? ReportedKind { get; init; }
    public string? ReportedModel { get; init; }
    // A few single-cell peripherals report a placeholder for several seconds after waking.
    public bool ConfirmAfterWake { get; init; }
    public IReadOnlyList<AbsentBattery> Absent { get; init; } = [];
    public BatteryStatusUpdate? Status { get; init; }
    // The wire contract is stricter than deserialization of old preferences.
    // Check every part before a receiver can change owner. A standard Windows
    // property has an observation time but never a sensor timestamp.
    public bool HasValidCells(DateTimeOffset now)
    {
        if (Cells is not { Count: > 0 and <= MaxParts }) return false;
        for (int i = 0; i < Cells.Count; i++)
        {
            var cell = Cells[i];
            if (cell is not { IsValid: true } || cell.ReadAt == default || cell.ReadAt > now ||
                cell.SampledAt == DateTimeOffset.MinValue || cell.Source == Origin.Windows && cell.SampledAt.HasValue ||
                i != 0 && cell.Source != Cells[0].Source) return false;
            // Single and dual batteries dominate, with a hard ceiling of 32.
            // Avoid allocating a set for every measurement or queued replay.
            for (int j = 0; j < i; j++)
                if (Cells[j].Part == cell.Part) return false;
        }
        return true;
    }

    public bool IsValidUpdate(DateTimeOffset now)
    {
        if (State != LinkState.Online || Error != Failure.None || Cells == null || Absent == null) return false;
        if (Status is { } status)
            return !IsSnapshot && Cells.Count == 0 && Absent.Count == 0 && Cell.ValidPart(status.Part) &&
                status.ObservedAt != default && status.ObservedAt <= now &&
                Enum.IsDefined(status.Charge) && Enum.IsDefined(status.Power);
        if (Absent.Count == 0) return HasValidCells(now);
        if (Absent.Count > MaxParts || Cells.Count > MaxParts - Absent.Count ||
            Cells.Count != 0 && (!HasValidCells(now) || Cells[0].Source != Origin.Gatt)) return false;
        for (int i = 0; i < Absent.Count; i++)
        {
            var item = Absent[i];
            if (item == null || !Cell.ValidPart(item.Part) || item.ObservedAt == default || item.ObservedAt > now)
                return false;
            for (int j = 0; j < Cells.Count; j++)
                if (Cells[j].Part == item.Part) return false;
            for (int j = 0; j < i; j++)
                if (Absent[j].Part == item.Part) return false;
        }
        return true;
    }

    public static Observation Fault(Failure error, LinkState state = LinkState.Unknown) => new(state, [], error);
    public static Observation Report(params Cell[] cells) => new(LinkState.Online, cells);
}

public sealed record DeviceFeatures(string? Firmware = null, int? Dpi = null, int? ConfiguredRateHz = null,
    string? KeyboardMode = null, string? NoiseControl = null);
