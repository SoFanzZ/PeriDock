using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class HidCatalog
{
    // Offline reports omit the product string. Return only a count or a
    // display label, never a profile, endpoint, protocol ID or status port.
    internal readonly record struct LayoutSummary(int Families, string? Label = null, bool MissingReport = false);

    internal static LayoutSummary CompareUnlisted(IReadOnlyList<HidInterface> ports, DeviceKind kind, LinkKind link,
        Vendor vendor)
    {
        if (ports.Count is < 1 or > 32) return default;
        var first = ports[0];
        if (first.Vid is 0 or 0xffff || first.Pid is 0 or 0xffff || first.Revision is 0 or 0xffff ||
            ByProduct.ContainsKey((first.Vid, first.Pid)) || BatteryProtocols.RestrictedIdentity(first.Vid, first.Pid))
            return default;

        int vendorPorts = 0;
        var functions = new HashSet<DeviceKind>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var port in ports)
        {
            if (port.Vid != first.Vid || port.Pid != first.Pid || port.Revision != first.Revision ||
                string.IsNullOrWhiteSpace(port.HandleKey) || !keys.Add(port.HandleKey) ||
                port.DedicatedReport.HasValue && (port.Page < 0xff00 || port.InputLength == 0 || port.OutputLength == 0))
                return default;
            if (port.Page >= 0xff00) vendorPorts++;
            var function = FunctionOf(port);
            if (port.InputLength > 0 && function != DeviceKind.Other) functions.Add(function);
        }
        if (vendorPorts == 0 || kind is not (DeviceKind.Other or DeviceKind.Receiver) &&
            functions.Count > 0 && !functions.Contains(kind)) return default;

        var families = new HashSet<HidProtocol>();
        bool missing = false;
        string? label = null;
        foreach (var profile in Profiles)
        {
            // A revision-bound signature or a wildcard layout is insufficient
            // evidence for a different product. Account for every vendor port,
            // including a required pairing/control interface or secondary role.
            if (profile.Revision.HasValue || profile.Channel.Page < 0xff00 ||
                vendorPorts != 1 + (profile.Companion?.Page >= 0xff00 ? 1 : 0) +
                    (profile.SecondRole?.Page >= 0xff00 ? 1 : 0)) continue;
            bool incomplete = false;
            var primary = ExactPort(profile.Channel, ports, ref incomplete);
            if (primary == null) continue;
            if (profile.Reports is { } pair)
            {
                // A single reportId can never certify two directional IDs.
                if (primary.DedicatedReport is byte id && (pair.Input != id || pair.Output != id)) continue;
                incomplete |= !primary.DedicatedReport.HasValue;
            }
            HidInterface? companion = null;
            if (profile.Companion is { } other)
            {
                companion = ExactPort(other, ports, ref incomplete);
                if (companion == null || companion == primary) continue;
            }
            if (profile.SecondRole is { } role &&
                (ExactPort(role, ports, ref incomplete) is not { } second || second == primary || second == companion))
                continue;
            if (incomplete) { missing = true; continue; }
            families.Add(profile.Protocol);
            // Reported labels can veto an inference, never establish
            // one. A lone vendor collection could be a firmware updater.
            if (first.Vid == profile.Vid && functions.Count == 1 && functions.Contains(profile.Kind) &&
                (kind != DeviceKind.Receiver || profile.Link == LinkKind.Receiver) &&
                (vendor == Vendor.Other || vendor == profile.Vendor) &&
                (link == LinkKind.Usb || link == profile.Link))
                label = profile.Protocol.ToString();
        }
        return new(families.Count, families.Count == 1 && !missing ? label : null, missing);
    }

    private static HidInterface? ExactPort(HidShape shape, IReadOnlyList<HidInterface> ports, ref bool missing)
    {
        if (shape is { Interface: null } or { Input: null } or { Output: null } or { Feature: null }) return null;
        // Check even a missing report ID against the full layout so that the
        // reviewer can distinguish absent metadata from a contradictory ID.
        var port = (shape with { DedicatedReport = null }).Select(ports, out _);
        if (port == null || !shape.DedicatedReport.HasValue) return port;
        if (!port.DedicatedReport.HasValue) missing = true;
        else if (port.DedicatedReport != shape.DedicatedReport) return null;
        return port;
    }
}
