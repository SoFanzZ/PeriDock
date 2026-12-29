using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public readonly record struct BatteryFeatureSample(uint Level, BatterySignals On = BatterySignals.None);

// There is deliberately no report ID, arbitrary buffer, input stream or output operation on this port.
public interface IStandardBatteryReader
{
    BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token);
}

// A bounded wait for a single unsolicited battery value. No arbitrary
// report IDs, raw input stream or feature query crosses this boundary.
public interface IStandardBatteryInputReader : IStandardBatteryReader
{
    Task<BatteryFeatureSample> ReadInputBatteryAsync(Endpoint endpoint, CancellationToken token);
}

public sealed class StandardBatteryAdapter(IStandardBatteryReader reader, TimeProvider time) : IDeviceAdapter
{
    public string Protocol => "hid-battery-strength";
    public AdapterSource Source => AdapterSource.StandardHid;

    public static Endpoint Identify(Endpoint device)
    {
        if (device.PreviewProtocol || Select(device) is not { } port) return device;
        return device with
        {
            StandardBatteryPreview = true, PreviewProtocol = true, BatteryProtocol = BatteryProtocols.Standard.Name,
            Method = port.BatteryFeature!.InputOnly ? BatteryMethod.PassiveReport : BatteryProtocols.Standard.Method,
            // A fallback for a known but inconsistent product still needs a manual decision.
            AutoReadCandidate = device is { UsbMatch: UsbMatch.Unknown, Link: LinkKind.Usb,
                UsbProperty: UsbBatteryProperty.NotUsed or UsbBatteryProperty.Missing, PollSensitive: false } &&
                !BatteryProtocols.RestrictedIdentity(port.Vid, port.Pid)
        };
    }

    public static HidInterface? Select(Endpoint device) => BatteryProtocols.Standard.Select(device);

    // A sole, named collection can describe its own battery without describing
    // a mouse, keyboard or headset. Never assign a generic collection to a peer.
    public static bool HasStandaloneGauge(Endpoint device) =>
        device is { Link: LinkKind.Usb, Kind: DeviceKind.Other, UsbMatch: UsbMatch.Unknown,
            Key.Slot: null, ReceiverSlots: 0, ListenOnly: false, PollSensitive: false,
            Interfaces: [{ Page: 6 or 0x0c, Usage: 1, OutputLength: 0, Vid: > 0, Pid: > 0,
                BatteryFeature: { Field: BatteryField.RelativeStateOfCharge } or { InputOnly: true } } port] } &&
        SupportsFeature(port) && !BatteryProtocols.RestrictedIdentity(port.Vid, port.Pid) &&
        !HidCatalog.RadioOnly(port.Vid, port.Pid) && !HidCatalog.NamedReceiver(device.Name) &&
        !string.IsNullOrWhiteSpace(device.Name) && !device.Name.StartsWith("USB 设备 ", StringComparison.Ordinal) &&
        !device.Name.Contains("DFU", StringComparison.OrdinalIgnoreCase) &&
        !device.Name.Contains("bootloader", StringComparison.OrdinalIgnoreCase) &&
        !device.Name.Contains("firmware", StringComparison.OrdinalIgnoreCase) &&
        !device.Name.Contains("升级", StringComparison.Ordinal);

    internal static HidInterface? SelectField(Endpoint device)
    {
        if (device is not { Link: LinkKind.Usb or LinkKind.Cable, SystemPercent: null,
                Connection: LinkState.Unknown or LinkState.Online, DiscoveryError: Failure.None,
                Interfaces: { Count: > 0 } all } || device.Key.Slot != null ||
            device.Kind is not (DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Gamepad or DeviceKind.Headset) &&
                (!HasStandaloneGauge(device) || device.UsbProperty is not (UsbBatteryProperty.Missing or UsbBatteryProperty.NotUsed)) ||
            device.ConflictingUsbIdentity ||
            HidCatalog.NamedReceiver(device.Name)) return null;
        var catalog = HidCatalog.Match(device);
        if (catalog != null && (device is not
                { CablePlan: CableReadPlan.CatalogFirst or CableReadPlan.StandardFirst,
                  Link: LinkKind.Cable, AutoReadCandidate: true, StandardBatteryPreview: true,
                  PreviewProtocol: true, PollSensitive: false, ListenOnly: false, ReceiverSlots: 0,
                  FixedReceiverRoles: false, UsbMatch: UsbMatch.Preview,
                  UsbProperty: UsbBatteryProperty.NotUsed or UsbBatteryProperty.Missing } ||
                catalog is not { Link: LinkKind.Cable, RequiresPreview: true, AutoReadCandidate: true,
                    PollSensitive: false, Slots: 0 } || catalog.Kind != device.Kind)) return null;
        if (catalog == null && device.CablePlan != CableReadPlan.CatalogOnly) return null;
        var first = all[0];
        HidInterface? match = null;
        foreach (var item in all)
        {
            if (item.Vid != first.Vid || item.Pid != first.Pid || item.Revision != first.Revision) return null;
            var function = HidCatalog.FunctionOf(item);
            if (function != DeviceKind.Other && function != device.Kind) return null;
            if (item.BatteryFeature == null) continue;
            if (item.BatteryFeature.InputOnly && (catalog != null ||
                device is not { Link: LinkKind.Usb, UsbMatch: UsbMatch.Unknown, ListenOnly: false,
                    ReceiverSlots: 0, FixedReceiverRoles: false, PollSensitive: false,
                    UsbProperty: UsbBatteryProperty.Missing or UsbBatteryProperty.NotUsed } ||
                BatteryProtocols.RestrictedIdentity(item.Vid, item.Pid) || HidCatalog.RadioOnly(item.Vid, item.Pid) ||
                all.Count(p => HidCatalog.FunctionOf(p) != DeviceKind.Other) > 1)) return null;
            if (catalog != null && (item.BatteryProductKey != null || item.HandleKey == catalog.Collection.HandleKey ||
                item.HandleKey == catalog.Companion?.HandleKey || function != device.Kind)) return null;
            if (match != null || !SupportsFeature(item)) return null;
            match = item;
        }
        return match;
    }

    internal static bool SupportsFeature(HidInterface item)
    {
        if (item.BatteryFeature is not { IsValid: true } feature) return false;
        if (feature.InputOnly)
            return item is { Vid: > 0, Pid: > 0, FeatureLength: 0, OutputLength: 0, DedicatedReport: null,
                DirectionalReports: null, SharedReports: null, PointerReport: null, InputSourceAlias: null,
                UnnumberedFeature: false } && SupportedInputCollection(item.Page, item.Usage) &&
                item.InputLength == feature.MinimumBytes;
        return item.FeatureLength is >= 2 and <= 65 && item.FeatureLength >= feature.MinimumBytes &&
            SupportedCollection(item.Page, item.Usage);
    }

    public static bool SupportedInputCollection(ushort page, ushort usage) =>
        (page, usage) is (6, 1) or (0x0c, 1);

    public static bool SupportedCollection(ushort page, ushort usage) =>
        HidCatalog.FunctionOf(page, usage) != DeviceKind.Other || (page, usage) is (6, 1) or (0x0c, 1);

    public bool Matches(Endpoint endpoint) => Capabilities(endpoint) != Capability.None;

    Capability IDeviceAdapter.Describe(Endpoint endpoint) => Capabilities(endpoint);
    public Capability Capabilities(Endpoint endpoint)
    {
        if (!endpoint.PreviewProtocol || !endpoint.StandardBatteryPreview ||
            Select(endpoint)?.BatteryFeature is not { } feature ||
            feature.InputOnly && reader is not IStandardBatteryInputReader) return Capability.None;
        var level = feature.Field == BatteryField.RelativeStateOfCharge ? Capability.Percent :
            feature.Maximum - feature.Minimum < 100 ? Capability.Tier : Capability.Percent | Capability.Tier;
        return feature.Signals == BatterySignals.None ? level : level | Capability.Charging;
    }

    public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!endpoint.PreviewProtocol || !endpoint.StandardBatteryPreview || Select(endpoint)?.BatteryFeature is not { } feature)
            return Task.FromResult(Observation.Fault(Failure.Unsupported));
        if (feature.InputOnly)
            return reader is IStandardBatteryInputReader input ? ReadInputAsync(input, endpoint, feature, cancellationToken)
                : Task.FromResult(Observation.Fault(Failure.Unsupported));
        var sample = reader.ReadBattery(endpoint, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(BatteryProtocols.Standard.Decode(feature, sample, time.GetUtcNow()));
    }

    private async Task<Observation> ReadInputAsync(IStandardBatteryInputReader input, Endpoint endpoint,
        BatteryFeature feature, CancellationToken token)
    {
        var sample = await input.ReadInputBatteryAsync(endpoint, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return BatteryProtocols.Standard.Decode(feature, sample, time.GetUtcNow());
    }

    internal static Observation Decode(BatteryFeature feature, BatteryFeatureSample sample, DateTimeOffset now)
    {
        var (raw, on) = sample;
        if (raw > int.MaxValue || BatteryScale.FromHidStrength((int)raw, feature.Minimum, feature.Maximum) is not { } level)
            return Observation.Fault(feature.HasNull ? Failure.Unavailable : Failure.InvalidReport);
        if ((on & ~feature.Signals) != 0 || !Enum.IsDefined(on) ||
            on == BatterySignals.Full && raw != feature.Maximum)
            return Observation.Fault(Failure.InvalidReport);
        var charge = on switch
        {
            BatterySignals.Charging => ChargeState.Charging,
            BatterySignals.Discharging => ChargeState.Discharging,
            BatterySignals.Full => ChargeState.Full,
            _ when (feature.Signals & BatterySignals.Charging) != 0 => ChargeState.NotCharging,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, level.Percent, level.Tier, Origin.StandardHid, now, now, charge)
        {
            Steps = level.Tier.HasValue ? new((int)raw - feature.Minimum, feature.Maximum - feature.Minimum) : null,
            Gauge = new(feature.Field == BatteryField.Strength ? GaugeKind.HidStrength : GaugeKind.RelativePercent,
                (int)raw, feature.Minimum, feature.Maximum)
        });
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
