using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Core;

namespace PeriDock.Application;

public enum DiagnosticProblem { NotFound, NoReading, Accuracy, Disconnects }

/// <summary>Explicit allow-list. No user or device strings, file contents, raw reports or stable identifiers.</summary>
public static class DiagnosticReport
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static string Create(IReadOnlyList<DeviceCard> cards, Version windows,
        Failure bluetooth, Failure usb, DateTimeOffset now, DiagnosticProblem? problem = null,
        bool includeHardware = false)
    {
        var report = new
        {
            schema = 1,
            problem = problem?.ToString(),
            app = AppVersion.Current,
            windows = windows.ToString(),
            bluetooth = bluetooth.ToString(),
            usb = usb.ToString(),
            devices = cards.Select((card, index) => new
            {
                number = index + 1,
                connections = card.Channels.Select(channel => new
                {
                    vendor = channel.Device.Vendor.ToString(),
                    released = channel.BusReleased,
                    hardware = includeHardware ? channel.Device.Interfaces?.Select(i => new
                    {
                        usb = i.ProductId, revision = $"{i.Revision:X4}"
                    }).Distinct().Take(8) : null,
                    category = channel.Device.Kind.ToString(),
                    transport = channel.Device.Link.ToString(),
                    state = channel.State.ToString(),
                    error = channel.Error.ToString(),
                    paused = channel.Paused,
                    stale = channel.Stale,
                    lastSuccess = Age(channel.LastSuccess, now),
                    sources = channel.Current.Select(cell => cell.Value.Source.ToString()).Distinct(),
                    parts = channel.Current.Count,
                    chargingKnown = channel.Current.Any(cell => cell.Value.Charge != ChargeState.Unknown),
                    candidate = channel.Device.PreviewProtocol,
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
