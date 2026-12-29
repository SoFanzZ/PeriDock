using System.Globalization;
using System.Runtime.InteropServices;
using PeriDock.Core;
using PeriDock.Adapters.Hid;
using static PeriDock.Windows.Discovery.NativeDevices;

namespace PeriDock.Windows.Discovery;

internal static partial class HidInventory
{
    internal sealed record Collection(string Bus, string Product, string Path, HidInterface Info, string? ContainerHint,
        int? BatteryPercent, int? Charging, bool UsesBusName = false, string? BusProduct = null);

    internal static IReadOnlyList<Endpoint> Enumerate(Dictionary<string, string> paths, CancellationToken token)
    {
        HidD_GetHidGuid(out var guid);
        using var set = GetInterfaces(guid, null, 0, Present | DeviceInterface);
        if (set.IsInvalid) throw new DeviceException(Failure.SystemError);
        var collections = new List<Collection>();
        for (uint index = 0; ; index++)
        {
            token.ThrowIfCancellationRequested();
            var data = DeviceData.New();
            if (SetupDiEnumDeviceInterfaces(set, 0, guid, index, ref data) == 0)
            {
                if (Marshal.GetLastPInvokeError() == NoMoreItems) break;
                throw new DeviceException(Failure.SystemError);
            }
            if (Describe(set, data) is not { } descriptor) continue;
            paths[descriptor.Info.HandleKey] = descriptor.Path;
            collections.Add(descriptor);
        }
        var results = new List<Endpoint>();
        foreach (var group in collections.GroupBy(c => c.Bus))
            results.Add(Assemble(group.OrderBy(c => c.Info.HandleKey, StringComparer.Ordinal).ToArray()));
        return results;
    }

    internal static Endpoint Assemble(IReadOnlyList<Collection> group)
    {
        var first = group[0];
        var interfaces = new HidInterface[group.Count];
        // SetupAPI enumerates a moving device tree. Validate the snapshot
        // before picking a model, combining Windows properties or granting a
        // descriptor access to an automatic or previously approved channel.
        if (!CollectInterfaces(group, interfaces) || !ResolveRadioNames(ref group, interfaces))
            return new Endpoint(new(first.Bus, LinkKind.Usb), $"USB 设备 {first.Info.ProductId}",
                DeviceKind.Other, LinkState.Unknown)
            {
                UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting
            };
        first = group[0];
        bool unnamedMt760 = Rapoo.Mt760Layout(interfaces) && group.All(c =>
            string.IsNullOrWhiteSpace(c.Product) || c.UsesBusName &&
            !c.Product.Contains("boot", StringComparison.OrdinalIgnoreCase) &&
            !c.Product.Contains("firmware", StringComparison.OrdinalIgnoreCase) &&
            !c.Product.Contains("DFU", StringComparison.OrdinalIgnoreCase) &&
            !c.Product.Contains("updater", StringComparison.OrdinalIgnoreCase));
        var name = unnamedMt760 ? "Rapoo MT760" : group.All(c => c.Product == first.Product)
            ? DeviceNames.Display(first.Product, $"USB 设备 {first.Info.ProductId}")
            : SelectProduct(interfaces, group.Select(c => (c.Info, c.Product)));
        var vendor = DeviceNames.Brand(name, first.Info.Vid);
        var device = HidCatalog.Classify(new Endpoint(new(first.Bus, LinkKind.Usb), name, DeviceNames.Kind(name),
            LinkState.Unknown, vendor, Interfaces: interfaces) { ContainerHint = first.ContainerHint });
        // Enumeration can temporarily lose the vendor collection. Keep the
        // receiver address on the same bus but claim no model, child or level.
        // A partial layout must never pass through to a generic Feature read.
        if (device.Link == LinkKind.Usb && HidCatalog.RadioTransport(first.Info.Vid, first.Info.Pid) is { } radio)
            return device with
            {
                Key = new(device.BusId, radio, radio == LinkKind.Receiver ? 1 : null), Kind = DeviceKind.Receiver,
                UsbMatch = device.UsbMatch == UsbMatch.Ambiguous ? UsbMatch.Ambiguous : UsbMatch.LayoutMismatch
            };
        // A lone radio is not evidence of multiple competing interfaces.
        if (device.Link == LinkKind.Usb && HidCatalog.NamedReceiver(name)) return device;
        var battery = new BatteryProperties();
        foreach (var node in group) battery.Add(node.BatteryPercent, node.Charging);
        // Some devices expose a status-only HID collection with no Input
        // report. Allow its own Windows percentage to name the function, never
        // a percentage on an unrelated consumer control or parent devnode.
        if (device is { Link: LinkKind.Usb, Kind: DeviceKind.Other, UsbMatch: UsbMatch.Unknown } &&
            battery.Percent.HasValue && PropertyFunction(group) is { } owner)
            device = device with { Kind = owner };
        // Identity must be checked before merging equal percentages, considering
        // a generic Feature or allowing even a previously verified cable query.
        if (device.Link is LinkKind.Usb or LinkKind.Cable && ConflictingIdentity(group, device) ||
            (device.AutoReadCandidate || device.PreviewProtocol && device.Kind == DeviceKind.Headset &&
                HidCatalog.Match(device) is { } status && RadioHeadsets.RequiresAudioSource(status.Protocol, status.Collection.Vid)) &&
                !unnamedMt760 && ConflictingStatusIdentity(group, device, interfaces))
            return device with
            {
                UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting,
                AutoReadCandidate = false, AutomaticTrigger = AutomaticReadTrigger.Poll,
                PreviewProtocol = false, BatteryProtocol = null, ListenOnly = false,
                Method = BatteryMethod.Unspecified
            };
        if (device.Link is LinkKind.Usb or LinkKind.Cable &&
            battery.Percent.HasValue && ConflictingOwner(group, device.Kind))
            return device with { UsbProperty = UsbBatteryProperty.Conflicting, AutoReadCandidate = false };
        device = WithBatteryProperty(device, battery);
        if (device.SystemPercent.HasValue) return device;
        // A family has no less restrictive manual transfer. Do not offer trial
        // or remember buttons for an incomplete descriptor or ambiguous owner.
        if (device is { FamilyMatch: true, AutoReadCandidate: false, PreviewProtocol: true } &&
            HidCatalog.Match(device) is { AutoReadCandidate: false } ||
            device.BatteryProtocol == nameof(HidProtocol.QuantumRadio) &&
            HidCatalog.Match(device)?.Collection.DirectionalReports != new HidReportIds(0x87, 0x86))
            return device with
            {
                UsbMatch = UsbMatch.LayoutMismatch, PreviewProtocol = false, BatteryProtocol = null,
                AutomaticTrigger = AutomaticReadTrigger.Poll, Method = BatteryMethod.Unspecified
            };
        if (device.PreviewProtocol)
        {
            // Do not let an unnamed standard collection borrow the product of
            // a catalog status port. Keep the verified vendor route intact.
            if (device is { Link: LinkKind.Cable, AutoReadCandidate: true })
                for (int i = 0; i < interfaces.Length; i++)
                {
                    var node = group[i];
                    if (node.Info.BatteryFeature != null && (node.UsesBusName ||
                        !string.Equals(node.Product, name, StringComparison.OrdinalIgnoreCase)))
                    {
                        // A second unverifiable field also makes selection ambiguous.
                        for (int j = 0; j < interfaces.Length; j++)
                            if (interfaces[j].BatteryFeature != null)
                                interfaces[j] = interfaces[j] with { BatteryFeature = null };
                        break;
                    }
                }
            return device;
        }
        for (int i = 0; i < interfaces.Length; i++)
        {
            var node = group[i];
            if (node.Info.BatteryFeature == null || !node.UsesBusName &&
                string.Equals(node.Product, name, StringComparison.OrdinalIgnoreCase)) continue;
            // A generic control collection can carry a different string.
            // A separately named mouse or keyboard cannot lend its input
            // gauge to the primary device, even inside one Windows container.
            if (node.Info.BatteryFeature.InputOnly && DeviceNames.Kind(node.Product) != DeviceKind.Other &&
                !string.Equals(node.Product, name, StringComparison.OrdinalIgnoreCase))
                return device with { UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting };
            // A fallback label alone cannot establish a collection identity.
            if (first.ContainerHint == null || string.IsNullOrWhiteSpace(node.Product) ||
                first.ContainerHint != node.ContainerHint) return device;
            interfaces[i] = node.Info with
            {
                BatteryProductKey = FeatureProductKey(node.UsesBusName ? null : node.Product, (node.Product, node.ContainerHint))
            };
        }
        return StandardBatteryAdapter.Identify(device);
    }

    private static bool CollectInterfaces(IReadOnlyList<Collection> group, HidInterface[] result)
    {
        var first = group[0];
        // Short groups are common. Fall back to a set for unusually large
        // composites without imposing a hard limit on the interface count.
        var keys = group.Count > 8 ? new HashSet<string>(group.Count, StringComparer.Ordinal) : null;
        for (int i = 0; i < group.Count; i++)
        {
            var node = group[i];
            var port = node.Info;
            if (node.Bus != first.Bus || node.ContainerHint != first.ContainerHint ||
                port.Vid != first.Info.Vid || port.Pid != first.Info.Pid || port.Revision != first.Info.Revision ||
                string.IsNullOrWhiteSpace(port.HandleKey)) return false;
            if (keys != null)
            {
                if (!keys.Add(port.HandleKey)) return false;
            }
            else
            {
                for (int j = 0; j < i; j++)
                    if (result[j].HandleKey == port.HandleKey) return false;
            }
            result[i] = port;
        }
        return true;
    }

    private static DeviceKind? PropertyFunction(IReadOnlyList<Collection> group)
    {
        DeviceKind? owner = null;
        foreach (var node in group)
        {
            var kind = HidCatalog.FunctionOf(node.Info);
            if (node.BatteryPercent == null)
            {
                if (kind != DeviceKind.Other) return null;
                continue;
            }
            if (kind == DeviceKind.Other || owner.HasValue) return null;
            owner = kind;
        }
        return owner;
    }

    // A bus fallback cannot prove the status interface's identity. Check the
    // actual collection, including passive paths, before accepting samples.
    private static bool ClassLabel(Collection node, Endpoint device)
    {
        if (!device.FamilyMatch || device.BatteryProtocol == nameof(HidProtocol.DriverCore) ||
            HidCatalog.FunctionOf(node.Info) != device.Kind ||
            !SharedBattery.KnownProduct(node.Info.Vid, node.Info.Pid)) return false;
        var label = node.Product.Trim();
        return label.Equals("USB Input Device", StringComparison.OrdinalIgnoreCase) || label == "USB 输入设备" ||
            device.Kind == DeviceKind.Mouse && (label.Equals("HID-compliant mouse", StringComparison.OrdinalIgnoreCase) ||
                label.Equals("HID Mouse Device", StringComparison.OrdinalIgnoreCase) || label == "符合 HID 标准的鼠标") ||
            device.Kind == DeviceKind.Keyboard && (label.Equals("HID Keyboard Device", StringComparison.OrdinalIgnoreCase) ||
                label == "HID 键盘设备");
    }

    private static bool ConflictingStatusIdentity(IReadOnlyList<Collection> group, Endpoint device, HidInterface[] ports)
    {
        if (HidCatalog.Match(device) is not { } target) return true;
        for (int index = 0; index < group.Count; index++)
        {
            var node = group[index];
            var name = node.Product.AsSpan().Trim();
            bool sameName = name.Equals(device.Name, StringComparison.OrdinalIgnoreCase);
            if (node.Info.HandleKey == target.Collection.HandleKey ||
                NovaPush.UsesSyncPort(target.Protocol) && node.Info.HandleKey == target.Companion?.HandleKey)
            {
                if (!sameName) return true;
                if (!node.UsesBusName) continue;
                // The HID string is absent. Only a known product with an independently
                // named input on the same bus may use the live Windows bus description.
                bool knownFamily = target.FamilyMatch && SharedBattery.IsFamily(target.Protocol) &&
                    SharedBattery.KnownProduct(node.Info.Vid, node.Info.Pid);
                bool namedMouse = !target.FamilyMatch && (target.Protocol, node.Info.Vid, node.Info.Pid) is
                    (HidProtocol.DriverCore, 0x373e, 0x0054 or 0x0084) or
                    (HidProtocol.NinjaStatus, 0x1915, 0xae11 or 0xae1c or 0xae8a or 0xae8c);
                if (!(knownFamily || namedMouse) || !device.AutoReadCandidate ||
                    device.Kind is not (DeviceKind.Mouse or DeviceKind.Keyboard) ||
                    node.ContainerHint is not { Length: 32 } || !device.Name.Any(char.IsAsciiDigit) ||
                    !group.Any(n => !n.UsesBusName && n.Info.InputLength > 0 && !ClassLabel(n, device) &&
                        HidCatalog.FunctionOf(n.Info) == device.Kind &&
                        n.Product.Equals(node.Product, StringComparison.OrdinalIgnoreCase)) ||
                    FeatureProductKey(null, (node.Product, node.ContainerHint)) is not { } key) return true;
                ports[index] = node.Info with { StatusBusKey = key };
                continue;
            }
            if (sameName || name.IsEmpty || ClassLabel(node, device)) continue;
            if (SharedBattery.IsMaintenanceName(name)) return true;
            if (device.AutomaticTrigger == AutomaticReadTrigger.Activity && target.Protocol != HidProtocol.HidPlus &&
                node.Info.HandleKey != target.Companion?.HandleKey && PlainInput(node, device.Kind)) continue;
            if ((target.FamilyMatch || HidPlus.IsFamilyCable(target)) && (HidCatalog.FunctionOf(node.Info) == device.Kind ||
                HidCatalog.NamedReceiver(node.Product))) return true;
            if (device.Link == LinkKind.Cable) continue; // already checked by ConflictingIdentity
            if (target.Protocol is HidProtocol.HidPlus or HidProtocol.RazerFeature &&
                (node.Info.HandleKey == target.Companion?.HandleKey ||
                 node.Info is { Page: 1, Usage: 2 or 6 } && !sameName)) return true;
            if (HidCatalog.FunctionOf(node.Info) != device.Kind && !HidCatalog.NamedReceiver(node.Product)) continue;
            if (HidCatalog.Match(device with { Name = node.Product }) is not { } alias || alias.Link != device.Link ||
                alias.Model != target.Model || alias.Protocol != target.Protocol ||
                alias.Collection.HandleKey != target.Collection.HandleKey) return true;
        }
        return false;
    }

    private static bool ConflictingIdentity(IReadOnlyList<Collection> group, Endpoint device)
    {
        foreach (var node in group)
        {
            // Some composite receivers label only one of the secondary ports.
            if (HidCatalog.NamedReceiver(node.Product)) return true;
            if (ClassLabel(node, device)) continue;
            if (device.Kind == DeviceKind.Other || HidCatalog.FunctionOf(node.Info) != device.Kind ||
                string.IsNullOrWhiteSpace(node.Product) ||
                node.Product.AsSpan().Trim().Equals(device.Name, StringComparison.OrdinalIgnoreCase)) continue;
            // A feature-only control port can have its own generic product string.
            // An independent input or an explicitly named peer is a second owner.
            if (node.Info.InputLength == 0 && DeviceNames.Kind(node.Product) != device.Kind) continue;
            // A synonym is safe only if the catalogue resolves the same complete
            // cable layout and model. Do not use fuzzy name or VID/PID matching.
            if (device.Link == LinkKind.Cable && device.Label != null &&
                HidCatalog.Match(device with { Name = node.Product }) is { Link: LinkKind.Cable } alias &&
                alias.Model == device.Label && alias.Kind == device.Kind &&
                alias.Protocol.ToString() == device.BatteryProtocol) continue;
            return true;
        }
        return false;
    }

    // A keyboard and mouse may share a Windows container. Equal percentages
    // do not establish the owner, and combining their charging flags is unsafe.
    // A directly identified battery is still usable alongside silent siblings.
    private static bool ConflictingOwner(IReadOnlyList<Collection> group, DeviceKind kind)
    {
        bool otherFunction = false, unattributed = false;
        foreach (var node in group)
        {
            var function = HidCatalog.FunctionOf(node.Info);
            if (function == DeviceKind.Other)
                unattributed |= node.BatteryPercent.HasValue;
            else if (function != kind)
            {
                if (node.BatteryPercent.HasValue) return true;
                otherFunction = true;
            }
        }
        return unattributed && otherFunction;
    }

    internal static string? FeatureProductKey(string? product, (string? Name, string? Container) bus)
    {
        if (!string.IsNullOrWhiteSpace(product)) return DeviceNames.Key("battery-product/named/" + product);
        return string.IsNullOrWhiteSpace(bus.Name) || bus.Container == null ? null :
            DeviceNames.Key($"battery-product/bus/{bus.Container}/{bus.Name}");
    }

    // Audio and composite devices may publish a generic display string on the
    // first interface. Only the status collection can supply a vendor match.
    internal static string SelectProduct(HidInterface[] interfaces, IEnumerable<(HidInterface Port, string Name)> names)
    {
        var fallback = $"USB 设备 {interfaces[0].ProductId}";
        string? primary = null, owner = null;
        (int Rank, int Interface) best = (int.MaxValue, int.MaxValue);
        var device = new Endpoint(new("lookup", LinkKind.Usb), "", DeviceKind.Other,
            LinkState.Unknown, Interfaces: interfaces);
        string? last = null;
        HidTarget? match = null;
        foreach (var (port, product) in names)
        {
            if (string.IsNullOrWhiteSpace(product)) continue;
            if (!string.Equals(last, product, StringComparison.OrdinalIgnoreCase))
            {
                last = product;
                match = HidCatalog.Match(device with { Name = product });
            }
            if (match == null)
            {
                // A handle may change on replug. Prefer the actual input function
                // to a separate control/battery collection. Never borrow a
                // catalogue name from a sibling that isn't its status port.
                bool function = HidCatalog.FunctionOf(port) != DeviceKind.Other;
                int rank = (function, port.InputLength > 0) switch
                {
                    (true, true) => 0, (true, false) => 1, (false, true) => 2, _ => 3
                };
                var candidate = (rank, port.Interface >= 0 ? port.Interface : int.MaxValue);
                if (candidate.CompareTo(best) < 0 || candidate == best && string.CompareOrdinal(product, primary) < 0)
                {
                    best = candidate;
                    primary = product;
                }
                continue;
            }
            if (port.HandleKey != match.Collection.HandleKey) continue;
            if (owner != null) return fallback;
            owner = product;
        }
        return DeviceNames.Display(owner ?? primary, fallback);
    }

    // Only properties on these present HID devnodes count. Do not search the container,
    // parent device, paired Bluetooth entries, or the system's aggregate battery.
    internal static Endpoint WithBatteryProperty(Endpoint device, BatteryProperties properties)
    {
        if (device is not { Link: LinkKind.Usb or LinkKind.Cable, Key.Slot: null, ConflictingUsbIdentity: false,
                Connection: LinkState.Unknown or LinkState.Online, DiscoveryError: Failure.None } ||
            device.Kind is not (DeviceKind.Keyboard or DeviceKind.Mouse or DeviceKind.Headset or DeviceKind.Gamepad) &&
                !StandardBatteryAdapter.HasStandaloneGauge(device) ||
            HidCatalog.NamedReceiver(device.Name)) return device;
        // Recognizing a new direct cable protocol must never suppress a working Windows
        // property or turn a previously silent device into an automatic vendor query.
        var profile = HidCatalog.Match(device);
        bool cableCandidate = device is { Link: LinkKind.Cable, UsbMatch: UsbMatch.Preview } &&
            profile is { Link: LinkKind.Cable, RequiresPreview: true };
        if ((device.PreviewProtocol || profile != null) && !cableCandidate) return device;
        return device with
        {
            PreviewProtocol = cableCandidate && !properties.Percent.HasValue,
            BatteryProtocol = cableCandidate && !properties.Percent.HasValue ? profile!.Protocol.ToString() : null,
            Method = cableCandidate && !properties.Percent.HasValue
                ? BatteryProtocols.MethodOf(profile!.Protocol, profile.Link) : BatteryMethod.Unspecified,
            AutoReadCandidate = cableCandidate && profile!.AutoReadCandidate && !properties.Percent.HasValue &&
                !properties.Invalid && !properties.Conflicting,
            PollSensitive = device.PollSensitive && !properties.Percent.HasValue,
            ListenOnly = cableCandidate && !properties.Percent.HasValue && HidCatalog.IsListenOnly(profile!.Protocol),
            SystemPercent = properties.Percent,
            SystemCharging = properties.Charging,
            Connection = properties.Percent.HasValue ? LinkState.Online : device.Connection,
            UsbProperty = properties.Invalid ? UsbBatteryProperty.Invalid :
                properties.Conflicting ? UsbBatteryProperty.Conflicting :
                properties.Percent.HasValue ? UsbBatteryProperty.Available : UsbBatteryProperty.Missing
        };
    }

    // Keep only the ordinal for the vendor interfaces that check it.
    // Never infer a collection from the serial number or the instance suffix.
    internal static byte? MchoseCollection(string path) =>
        CollectionOrdinal(path, @"\\?\hid#vid_3837&pid_4031&mi_02&col");

    internal static byte? RazerCollection(string path, ushort pid) =>
        CollectionOrdinal(path, $@"\\?\hid#vid_1532&pid_{pid:x4}&mi_01&col");

    private static byte? CollectionOrdinal(string path, string prefix)
    {
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var tail = path.AsSpan(prefix.Length);
        return tail.Length > 3 && tail[2] == '#' && char.IsAsciiHexDigit(tail[0]) && char.IsAsciiHexDigit(tail[1]) &&
            byte.TryParse(tail[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) && value != 0
            ? value : null;
    }

    // Access mask 0 is deliberate. Enumeration never opens an input stream.
    private static Collection? Describe(DeviceSet set, DeviceData data)
    {
        var path = InterfacePath(set, data, out var device);
        if (path == null || !path.StartsWith(@"\\?\hid#vid_", StringComparison.OrdinalIgnoreCase)) return null;
        using var file = Open(path, 0, 3, 0, 3, 0, 0);
        if (file.IsInvalid) return null;
        Attributes attr = new() { Size = Marshal.SizeOf<Attributes>() };
        if (HidD_GetAttributes(file, ref attr) == 0 ||
            !TryCaps(file, out var caps, out var feature, out byte? report, out var directional, out var shared,
                HidCatalog.NeedsReportMetadata(attr.Vid, attr.Pid),
                (attr.Vid, attr.Pid) is (0x2dc8, 0x2028) or (0x03f0, 0x0d97) or (0x391d, 0x1026) or (0x3434, 0xd048) ||
                SharedBattery.NeedsDirectional(attr.Vid, attr.Pid),
                hidPlus: attr.Vid == 0x046d, identity: attr)) return null;
        int index = path.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
        int mi = index >= 0 && path.Length >= index + 6 && int.TryParse(path.AsSpan(index + 4, 2),
            NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
        var container = ContainerId(set, device);
        if (Wh80Arrays(attr, mi, caps) && HasWh80Arrays(file)) report = 0;
        var pointer = attr.Vid == 0x1532 && mi is 0 or 1 ? PointerReportId(file, caps) : null;
        string bus = DeviceNames.Key($"hid:{attr.Vid:x4}:{attr.Pid:x4}:{container?.ToString() ?? path}");
        var iface = new HidInterface(DeviceNames.Key(path), attr.Vid, attr.Pid, attr.Revision,
            mi, caps.Page, caps.Usage, caps.Input, caps.Output, caps.Feature)
            {
                BatteryFeature = feature, DedicatedReport = report, DirectionalReports = directional,
                SharedReports = shared,
                PointerReport = pointer,
                UnnumberedFeature = attr.Vid == 0x1532 && HasRazerFeature(file, caps, attr.Pid, mi, pointer),
                CollectionNumber = attr is { Vid: 0x3837, Pid: 0x4031 } && mi == 2 ? MchoseCollection(path) :
                    attr.Vid == 0x1532 && mi == 1 && (caps.Page, caps.Usage) is (1, 2) or (12, 1)
                        ? RazerCollection(path, attr.Pid) : null,
                InputSourceAlias = DeviceNames.InputSourceAlias(path, caps.Page, caps.Usage)
            };
        int? level = ByteProperty(set, device, BatteryLife);
        var product = Product(file);
        bool useBusName = string.IsNullOrWhiteSpace(product);
        var busName = useBusName || container.HasValue && GenericInputName(product!) != DeviceKind.Other &&
            HidCatalog.RadioOnly(attr.Vid, attr.Pid) ? Name(set, device, BusName) : null;
        return new(bus, useBusName ? busName ?? "" : product!, path, iface, DeviceNames.ContainerHint(container),
            level, level is >= 0 and <= 100 ? ByteProperty(set, device, ChargingState) : null, useBusName,
            useBusName ? null : busName);
    }
}
