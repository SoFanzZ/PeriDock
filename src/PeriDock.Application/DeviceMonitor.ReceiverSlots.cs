using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // Only the receiver anchor is discovered. Additional slot routes are created on explicit
    // selection, or for a previously confirmed child. Empty slots never populate the panel.
    private static bool IsSlotted(Endpoint source) => source is
    {
        Link: LinkKind.Receiver, ReceiverSlots: >= 2 and <= 6, PreviewProtocol: true,
        Interfaces.Count: > 0, Key.Slot: >= 1 and <= 6
    };

    private static Endpoint Slot(Endpoint receiver, int number) => receiver with
    {
        Key = new(receiver.BusId, LinkKind.Receiver, number),
        Kind = DeviceKind.Receiver
    };

    private IEnumerable<Endpoint> WithSelectedSlots(IReadOnlyList<Endpoint> endpoints)
    {
        foreach (var device in endpoints)
        {
            yield return device;
            if (!IsSlotted(device) || device.Key.Slot != 1) continue;
            for (int slot = 2; slot <= device.ReceiverSlots; slot++)
            {
                var other = Slot(device, slot);
                if (preferences.Bindings.ContainsKey(other.Id) ||
                    routes.TryGetValue(other.Id, out var route) && route.PreviewEnabled)
                    yield return other;
            }
        }
    }

    private bool DisplayRoute(Route route) => !IsSlotted(route.Device) || route.Device.Key.Slot == 1 ||
        route.PreviewEnabled || route.Device.Key.Child != null || preferences.Groups.ContainsKey(route.Device.Id);

    private (int Slots, long Session) PreviewState(Route source)
    {
        var receiver = source.Device;
        long session = source.Session.PreviewId;
        if (!receiver.PreviewProtocol || !IsSlotted(receiver)) return (0, session);
        int result = 0;
        for (int slot = 1; slot <= receiver.ReceiverSlots; slot++)
        {
            var id = new ChannelKey(receiver.BusId, LinkKind.Receiver, slot).Id;
            if (!routes.TryGetValue(id, out var route) || !route.Present) continue;
            // A slot can be stopped and restarted while its sibling's card is still on screen.
            session = Math.Max(session, route.Session.PreviewId);
            if (route.PreviewEnabled) result |= 1 << (slot - 1);
        }
        return (result, session);
    }

    private static Endpoint DisplayEndpoint(Route route)
    {
        var endpoint = route.ReadEndpoint;
        bool recent = !route.Transition.Due;
        if (route.PhysicalIdentity != null || recent)
            endpoint = endpoint with { PhysicalIdentity = route.PhysicalIdentity, RecentTransition = recent };
        if (endpoint.ReceiverSlots == 0) return endpoint;
        if (endpoint.FixedReceiverRoles)
        {
            var keyboard = endpoint.Key.Slot == 1;
            return endpoint with
            {
                Label = route.Session.SlotModel ?? $"{endpoint.Label} · {(keyboard ? "键盘" : "鼠标")}",
                Kind = keyboard ? DeviceKind.Keyboard : DeviceKind.Mouse
            };
        }
        var kind = route.Session.ReportedKind ?? route.VerifiedKind ?? endpoint.Kind;
        string type = kind switch
        {
            DeviceKind.Mouse => "鼠标", DeviceKind.Keyboard => "键盘",
            DeviceKind.Headset => "耳机", DeviceKind.Gamepad => "手柄", _ => "接收器"
        };
        var suffix = endpoint.ReceiverSlots > 1 ? $" · {endpoint.Key.Slot}" : "";
        return endpoint with { Label = $"{endpoint.Label} {type}{suffix}", Kind = kind };
    }

    public string? SetReceiverSlot(string receiverId, int slot, bool enabled) =>
        SetReceiverSlot(receiverId, slot, enabled, null);

    private string? SetReceiverSlot(string receiverId, int slot, bool enabled, PreviewIntent? expected)
    {
        string group;
        lock (sync)
        {
            if (disposed || suspended || slot is < 1 or > 6) return null;
            if (expected is { } intent && !IsCurrentPreview(intent)) return null;
            var source = routes.Values.FirstOrDefault(r => r.Present && r.Device.Id == receiverId);
            if (source == null || !IsSlotted(source.Device) || source.Device.ReceiverSlots < slot) return null;
            var original = Slot(source.Device, slot);
            if (!routes.TryGetValue(original.Id, out var target) ||
                !target.Present && target.Device.Key.Child == null && !preferences.Bindings.ContainsKey(original.Id))
            {
                if (!enabled || Paused(source) || preferences.For(DeviceLayout.GroupOf(original, preferences)).Paused)
                    return null;
                target = new Route(original, new Telemetry(null, time)) { LastSeen = time.GetTimestamp() };
                routes[original.Id] = target;
            }
            if (!target.Present || !IsSlotted(target.Device) || target.Device.ReceiverSlots != source.Device.ReceiverSlots ||
                target.Device.Name != source.Device.Name ||
                !(target.Device.Interfaces ?? []).SequenceEqual(source.Device.Interfaces ?? []) ||
                target.PreviewEnabled == enabled || enabled && (Paused(source) || Paused(target))) return null;
            target.PreviewEnabled = enabled;
            Invalidate(target, LinkState.Unknown, enabled ? Failure.Unavailable : Failure.PreviewDisabled);
            // An unselected temporary slot disappears on the next scan. Advance
            // the persistent anchor too, so an old token cannot become valid again.
            if (slot != 1 && routes.TryGetValue(Slot(source.Device, 1).Id, out var anchor))
                anchor.Session.ExpirePreview();
            group = Group(target);
        }
        PublishChange();
        return group;
    }
}
