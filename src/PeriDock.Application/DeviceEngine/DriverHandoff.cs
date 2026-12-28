using PeriDock.Core;

namespace PeriDock.Application;

// A display name or a USB path alone does not identify a pending user action.
public readonly record struct DriverStamp(long Session, long Transport, long Handoff);

public interface IDriverLease
{
    bool StillHeld { get; }
    void Restore();
}

public static class DriverHandoff
{
    public static DriverStamp Stamp(ChannelView channel) =>
        new(channel.PreviewSession, channel.TransportSession, channel.Handoff);

    public static bool SameCommand(DeviceCard shown, DeviceCard current)
    {
        if (ReferenceEquals(shown, current)) return true;
        if (shown.Id != current.Id || shown.Options.DriverUrl != current.Options.DriverUrl ||
            shown.Device.Vendor != current.Device.Vendor || shown.Channels.Count != current.Channels.Count) return false;
        foreach (var old in shown.Channels)
        {
            var next = current.Channels.FirstOrDefault(c => old.Device.Key == c.Device.Key);
            if (next == null || old.BusReleased != next.BusReleased || Stamp(old) != Stamp(next)) return false;
            if (old.Device.IsBluetooth || old.Device.IsSystemGamepad) continue;
            if (!old.SameConnection(next) || old.Discovered != next.Discovered || old.Paused != next.Paused ||
                old.PreviewEnabled != next.PreviewEnabled || old.Device.UsbMatch != next.Device.UsbMatch ||
                !old.Device.SameHardware(next.Device)) return false;
        }
        var before = Targets(shown);
        var after = Targets(current);
        return before.Length == after.Length && before.All(c => after.Any(c.SameConnection));
    }

    public static bool StillHeld(ChannelView current, Endpoint target)
    {
        if (!current.Discovered || !current.BusReleased) return false;
        // Handing off deliberately closes the old session. A slot's temporary
        // label (e.g. a reported mouse name) can disappear with that session.
        return current.Device.SameHardware(target, releasingSlot: true);
    }

    public static ChannelView[] Targets(DeviceCard card)
    {
        List<ChannelView>? targets = null;
        foreach (var member in card.Channels)
        {
            bool active = member.Device.Id == card.Device.Id;
            var channel = active ? card.Active : member;
            var device = channel.Device;
            if (!channel.Discovered || channel.BusReleased || channel.Paused || device.IsBluetooth ||
                device.IsSystemGamepad || device.DiscoveryError != Failure.None ||
                device.Vendor != Vendor.Other && card.Device.Vendor != Vendor.Other && device.Vendor != card.Device.Vendor)
                continue;
            // A system battery property, an idle trial or an identification-only
            // dongle does not hold a vendor interface. Live listeners count even
            // while their first status frame has not yet arrived.
            if (!channel.PreviewEnabled && (device.PreviewProtocol || device.SystemPercent.HasValue ||
                device.UsbMatch is UsbMatch.LayoutMismatch or UsbMatch.Ambiguous or UsbMatch.IdentificationOnly ||
                !active && device.UsbMatch != UsbMatch.VerifiedPath &&
                    !channel.Current.Any(c => c.Value.Source is Origin.VendorHid or Origin.StandardHid)))
                continue;
            if (targets?.Any(c => c.Device.BusId == device.BusId) == true) continue;
            (targets ??= []).Add(channel);
        }
        return targets?.ToArray() ?? [];
    }
}
