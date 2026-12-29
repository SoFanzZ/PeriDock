using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static partial class HidInventory
{
    // Only exact, non-model class labels. Do not strip suffixes such as "DFU",
    // receiver generations, radio rates or a different retail SKU.
    private static DeviceKind GenericInputName(string name)
    {
        var text = name.AsSpan().Trim();
        if (text.Equals("Wireless Mouse", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("HID-compliant mouse", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("HID Mouse Device", StringComparison.OrdinalIgnoreCase) ||
            text is "无线鼠标" or "符合 HID 标准的鼠标") return DeviceKind.Mouse;
        if (text.Equals("Wireless Keyboard", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("HID Keyboard Device", StringComparison.OrdinalIgnoreCase) ||
            text is "无线键盘" or "HID 键盘设备") return DeviceKind.Keyboard;
        if (text.Equals("USB Audio Device", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("Wireless Headset", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("USB Headset", StringComparison.OrdinalIgnoreCase) ||
            text is "USB 音频设备" or "无线耳机") return DeviceKind.Headset;
        return DeviceKind.Other;
    }

    // This is part of the existing status fingerprint. Recheck the same live
    // devnode, both strings and the container before any I/O, even on replug.
    internal static string? StatusProductKey(string? product, (string? Name, string? Container) bus)
    {
        if (string.IsNullOrWhiteSpace(product)) return FeatureProductKey(null, bus);
        return GenericInputName(product) == DeviceKind.Other || bus.Container is not { Length: 32 } ||
            string.IsNullOrWhiteSpace(bus.Name) ? null :
            DeviceNames.Key($"status/generic/{bus.Container}/{product}/{bus.Name}");
    }

    // A plain input label is neutral when the status port already owns a
    // reviewed model. It never supplies a model or authenticates a blank port.
    private static bool PlainInput(Collection node, DeviceKind kind) =>
        !node.UsesBusName && node.Info.InputLength > 0 && HidCatalog.FunctionOf(node.Info) == kind &&
        GenericInputName(node.Product) == kind &&
        (string.IsNullOrWhiteSpace(node.BusProduct) || GenericInputName(node.BusProduct) == kind);

    // Called only after validating the whole composite (bus, container, VID/PID,
    // revision and unique handles). Never borrow a product from a different port.
    private static bool ResolveRadioNames(ref IReadOnlyList<Collection> group, HidInterface[] ports)
    {
        if (group[0].ContainerHint is not { Length: 32 } container) return true;
        string? model = null;
        for (int i = 0; i < group.Count; i++)
        {
            var node = group[i];
            if (node.UsesBusName || node.BusProduct is not { Length: > 0 } busName ||
                GenericInputName(node.Product) == DeviceKind.Other || GenericInputName(busName) != DeviceKind.Other)
                continue;
            if (SharedBattery.IsMaintenanceName(busName)) return false;
            if (model != null && !string.Equals(model, busName, StringComparison.OrdinalIgnoreCase)) return false;
            model = busName;
        }
        if (model == null || !HidCatalog.RadioOnly(ports[0].Vid, ports[0].Pid)) return true;
        var candidate = new Endpoint(new(group[0].Bus, LinkKind.Usb), model, DeviceNames.Kind(model),
            LinkState.Unknown, DeviceNames.Brand(model, ports[0].Vid), Interfaces: ports) { ContainerHint = container };
        if (HidCatalog.ProfileFor(candidate) is not { Kind: DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Headset,
                Slots: 0 } profile ||
            !HidCatalog.IsPublished(profile) || !profile.HasName(model) ||
            HidCatalog.Match(candidate) is not { AutoReadCandidate: true } target) return true;
        var trigger = AutomaticHidPolicy.Trigger(profile);
        bool passive = profile.Kind is DeviceKind.Headset or DeviceKind.Keyboard &&
            (trigger == AutomaticReadTrigger.Push || HidCatalog.IsListenOnly(profile.Protocol)) &&
            target.Collection.Page >= 0xff00;
        if (!passive && trigger != AutomaticReadTrigger.Activity) return true;
        // Some families already identify a radio by its dedicated report and
        // input layout alone. A model on only the input collection must neither
        // disarm that path nor change the saved reading fingerprint.
        var original = group[0].Product;
        if (GenericInputName(original) == profile.Kind &&
            group.All(n => !n.UsesBusName && n.Product == original) &&
            HidCatalog.Match(candidate with { Name = original, Kind = DeviceNames.Kind(original),
                Vendor = DeviceNames.Brand(original, ports[0].Vid) }) is { AutoReadCandidate: true } existing)
            return existing.Protocol == target.Protocol && existing.Link == target.Link &&
                existing.Collection.HandleKey == target.Collection.HandleKey &&
                existing.Companion?.HandleKey == target.Companion?.HandleKey;
        // Leave the older missing-HID path untouched. A derived name on an
        // input cannot count as its independent witness.
        if (group.Any(n => n.UsesBusName && (n.Info.HandleKey == target.Collection.HandleKey ||
            n.Info.HandleKey == target.Companion?.HandleKey))) return true;

        // Queries require a matching input function with its own non-empty HID
        // product. A passive listener needs the reviewed vendor collection(s)
        // instead. It can never grant a request or borrow a sibling's name.
        bool input = false;
        Collection[]? resolved = null;
        for (int i = 0; i < group.Count; i++)
        {
            var node = group[i];
            var port = ports[i];
            bool primary = port.InputLength > 0 && HidCatalog.FunctionOf(port) == profile.Kind;
            bool status = port.HandleKey == target.Collection.HandleKey || port.HandleKey == target.Companion?.HandleKey;
            if (!(primary || status)) continue;
            if (node.UsesBusName) continue;
            if (GenericInputName(node.Product) == profile.Kind &&
                string.Equals(node.BusProduct, model, StringComparison.OrdinalIgnoreCase))
            {
                var key = StatusProductKey(node.Product, (node.BusProduct, container));
                if (key == null) return false;
                ports[i] = port with { StatusBusKey = key };
                resolved ??= group.ToArray();
                resolved[i] = node with { Product = model, Info = ports[i] };
            }
            else if (!string.Equals(node.Product, model, StringComparison.OrdinalIgnoreCase))
            {
                if (status) return false;
                if (!PlainInput(node, profile.Kind)) continue;
            }
            if (primary) input = true;
        }
        if (resolved == null) return true;
        if (!input && !passive) return false;
        group = resolved;
        return true;
    }
}
