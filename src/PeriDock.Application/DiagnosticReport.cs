using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Core;

namespace PeriDock.Application;

public enum DiagnosticProblem { NotFound, NoReading, Accuracy, Disconnects }

/// <summary>Explicit allow-list. No user or device strings, file contents, raw reports or stable identifiers.</summary>
public static class DiagnosticReport
{
    // Opening the form is a separate user action. Never put report data in the URL.
    public const string FeedbackUrl = "https://github.com/SoFanzZ/PeriDock/issues/new?template=device.yml";

    public static string CurrentUsb(DeviceCard card, Version windows, Failure bluetooth, Failure usb,
        DateTimeOffset now, DiagnosticProblem problem)
    {
        if (card.Active.Device.Interfaces is not { Count: > 0 }) return "";
        return Create([card with { Channels = [card.Active] }], windows, bluetooth, usb, now,
            problem, includeHardware: true);
    }

    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Create(IReadOnlyList<DeviceCard> cards, Version windows,
        Failure bluetooth, Failure usb, DateTimeOffset now, DiagnosticProblem? problem = null,
        bool includeHardware = false, Failure? gamepadError = null)
    {
        var report = new
        {
            schema = 1,
            problem = problem?.ToString(),
            app = AppVersion.Current,
            windows = windows.ToString(),
            bluetooth = bluetooth.ToString(),
            usb = usb.ToString(),
            gamepads = gamepadError?.ToString(),
            devices = cards.Select((card, index) => new
            {
                number = index + 1,
                connections = card.Channels.Select(channel => new
                {
                    vendor = channel.Device.Vendor.ToString(),
                    released = channel.BusReleased,
                    // Only public descriptor fields, never report contents, paths, handle keys or serials.
                    hardware = includeHardware ? channel.Device.Interfaces?.GroupBy(i => (i.Vid, i.Pid, i.Revision))
                        .OrderBy(group => group.Key).Take(8).Select(group => new
                    {
                        usb = $"{group.Key.Vid:X4}:{group.Key.Pid:X4}", revision = $"{group.Key.Revision:X4}",
                        collections = group.OrderBy(i => i.Interface).ThenBy(i => i.Page).ThenBy(i => i.Usage)
                            .Take(32).Select(i => new
                            {
                                number = i.Interface >= 0 ? i.Interface : (int?)null,
                                page = $"{i.Page:X4}", usage = $"{i.Usage:X4}",
                                inputBytes = i.InputLength, outputBytes = i.OutputLength, featureBytes = i.FeatureLength,
                                reportId = i.DedicatedReport,
                                batteryField = i.BatteryFeature is { IsValid: true }
                            }),
                        truncated = group.Count() > 32 ? true : (bool?)null
                    }) : null,
                    usbProperty = includeHardware && channel.Device.Interfaces is { Count: > 0 }
                        ? channel.Device.UsbProperty.ToString() : null,
                    usbMatch = includeHardware && channel.Device.Interfaces is { Count: > 0 }
                        ? channel.Device.UsbMatch.ToString() : null,
                    listenOnly = includeHardware && channel.Device.ListenOnly ? true : (bool?)null,
                    batteryMethod = includeHardware && channel.Device.Method != BatteryMethod.Unspecified &&
                        Enum.IsDefined(channel.Device.Method) ? channel.Device.Method.ToString() : null,
                    // The descriptor's trigger is a capability. The current route can still
                    // require manual confirmation, be disabled, or lack a valid fingerprint.
                    automaticTrigger = includeHardware && channel.Device is { PreviewProtocol: true, AutoReadCandidate: true }
                        ? Enum.GetName(channel.Device.AutomaticTrigger) : null,
                    automaticCandidate = includeHardware && channel.AutomaticCandidate ? true : (bool?)null,
                    adapterConflict = includeHardware && channel.AdapterConflict ? true : (bool?)null,
                    readStage = includeHardware && channel.ReadStage != ReadStage.Unknown && Enum.IsDefined(channel.ReadStage)
                        ? channel.ReadStage.ToString() : null,
                    slot = includeHardware && channel.Device.ReceiverSlots > 0 &&
                        channel.Device.Key.Slot is >= 1 and <= 6 ? channel.Device.Key.Slot : null,
                    slotCount = includeHardware && channel.Device.ReceiverSlots is >= 1 and <= 6
                        ? channel.Device.ReceiverSlots : (int?)null,
                    category = channel.Device.Kind.ToString(),
                    transport = channel.Device.Link.ToString(),
                    state = channel.State.ToString(),
                    error = channel.Error.ToString(),
                    directReadError = channel.DirectReadError != Failure.None ? Enum.GetName(channel.DirectReadError) : null,
                    // Only expose the monitor's state codes. In particular, Manual is the
                    // default enum value even for system paths with no trial controls.
                    readingMode = channel.Device.PreviewProtocol ? Enum.GetName(channel.ReadingMode) : null,
                    activityIssue = channel.ActivityProblem != ActivityIssue.None ? Enum.GetName(channel.ActivityProblem) : null,
                    activityCooling = channel.ActivityCooling ? true : (bool?)null,
                    paused = channel.Paused,
                    stale = channel.Stale,
                    lastSuccess = Age(channel.LastSuccess, now),
                    sources = channel.Current.Select(cell => cell.Value.Source.ToString()).Distinct(),
                    parts = channel.Current.Count,
                    chargingKnown = channel.Current.Any(cell => cell.Value.Charge != ChargeState.Unknown),
                    candidate = channel.Device.PreviewProtocol,
                    standardBatteryFeature = channel.Device.StandardBatteryPreview ? true : (bool?)null,
                    enabled = channel.PreviewEnabled
                })
            })
        };
        return JsonSerializer.Serialize(report, Format);
    }

    private static string Age(DateTimeOffset? time, DateTimeOffset now)
    {
        if (time is null || time > now) return "unknown";
        var age = now - time.Value;
        return age.TotalMinutes < 5 ? "under5m" : age.TotalHours < 1 ? "under1h" :
            age.TotalDays < 1 ? "under1d" : "older";
    }
}
