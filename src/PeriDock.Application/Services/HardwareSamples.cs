using PeriDock.Core;

namespace PeriDock.Application.Services;

// Describes the evidence in the shipped sample ledger. Never grants hardware
// access and never contributes a measurement to a current device.
public enum SampleOutcome { Unrecorded, PreviouslyRead, Blocked }

public static class HardwareSamples
{
    private static readonly Lazy<Sample[]> Samples = new(LoadSamples);
    private sealed record Sample(string Model, LinkKind Link, DeviceKind Kind, string Revision, string Result);

    // A VID:PID identifies a product, never an individual device. Don't pick an
    // arbitrary collection if Windows reports different products on this channel.
    public static string? ProductOf(Endpoint endpoint)
    {
        if (endpoint.Link is not (LinkKind.Usb or LinkKind.Cable or LinkKind.Receiver or LinkKind.NearLink) ||
            endpoint.Interfaces is not { Count: > 0 } ports || ports[0].Vid == 0) return null;
        var first = ports[0];
        for (int i = 1; i < ports.Count; i++)
            if (ports[i].Vid != first.Vid || ports[i].Pid != first.Pid) return null;
        return first.ProductId;
    }

    public static string? RevisionOf(Endpoint device)
    {
        if (ProductOf(device) is not { } usb || device.Interfaces is not { Count: > 0 } ports) return null;
        var revision = ports[0].Revision;
        return ports.All(p => p.Revision == revision) ? $"{usb}-{revision:X4}" : null;
    }

    public static SampleOutcome Find(Endpoint device, string? reviewedModel)
    {
        if (reviewedModel == null || device.ConflictingUsbIdentity ||
            device.UsbMatch is not (UsbMatch.IdentificationOnly or UsbMatch.VerifiedPath) ||
            RevisionOf(device) is not { } revision) return SampleOutcome.Unrecorded;
        Sample? candidate = null;
        foreach (var sample in Samples.Value)
        {
            if (sample.Link != device.Link || sample.Kind != device.Kind ||
                sample.Revision != revision || sample.Model != reviewedModel) continue;
            if (candidate != null) return SampleOutcome.Unrecorded;
            candidate = sample;
        }
        return candidate?.Result switch
        {
            "Blocked" => SampleOutcome.Blocked,
            "Observed" or "Compared" => SampleOutcome.PreviouslyRead,
            _ => SampleOutcome.Unrecorded
        };
    }

    private static Sample[] LoadSamples()
    {
        // Only consume the build's constrained, unquoted UTF-8 ledger. Never
        // extrapolate from a name-only, unknown-revision or ambiguous entry.
        using var stream = typeof(HardwareSamples).Assembly.GetManifestResourceStream("PeriDock.HardwareSamples");
        if (stream == null) return [];
        using var reader = new StreamReader(stream);
        var samples = new List<Sample>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Split(',') is not [var name, var kind, var link, var revision, var status, _, _] ||
                status is not ("Blocked" or "Observed" or "Compared") ||
                !Enum.TryParse<DeviceKind>(kind, out var category) ||
                !Enum.TryParse<LinkKind>(link, out var mode)) continue;
            samples.Add(new(name, mode, category, revision, status));
        }
        return samples.ToArray();
    }
}
