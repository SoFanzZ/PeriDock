using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// These approvals are narrower than permission to poll. Never infer permission
// from a protocol name, a shared receiver ID, or the user's display alias.
internal static class AutomaticHidPolicy
{
    internal static AutomaticReadTrigger Trigger(HidProfile p)
    {
        if ((p.FamilyMatch || p.InputQuery) && p.Link is LinkKind.Receiver or LinkKind.NearLink)
            return AutomaticReadTrigger.Activity;
        if (p is { Link: LinkKind.Receiver, Preview: true, ReviewedForAutomatic: true } &&
            (p.Protocol == HidProtocol.DriverCore && DriverCore.Reviewed(p) ||
             p.Protocol == HidProtocol.HidPlus && HidPlus.ReviewedReceiver(p) ||
             p.Protocol == HidProtocol.RazerFeature && RazerStatus.ReviewedLayout(p)))
            return AutomaticReadTrigger.Activity;
        if (p is not { Link: LinkKind.Receiver, Preview: true, Revision: null, Slots: 0, SecondRole: null })
            return AutomaticReadTrigger.Poll;
        if (PushBattery.Supports(p)) return AutomaticReadTrigger.Push;
        if (p.Kind == DeviceKind.Mouse && p switch
        {
            { Protocol: HidProtocol.Aula8K, Vid: 0x320f, Pid: 0x22ba, Products: ["AULA-V9Pro+"],
                Reports: { Output: 4, Input: 4 } } =>
                p.Channel == new HidShape(0xff1c, 0x92, 64, 64, 0, 1) &&
                p.Companion == new HidShape(0xff02, 1, 0, 0, 21, 2),
            { Protocol: HidProtocol.CompX, Vid: 0x3554, Pid: 0xf508, Products: ["X2 V2"],
                Model: "Pulsar X2 V2", Source: "vigil-pulsar" } => CompX.DedicatedStatusLayout(p),
            { Protocol: HidProtocol.RogDirect, Vid: 0x0b05, Reports: null, Companion: null } =>
                RogDirect.ActivityLayout(p),
            _ => false
        }) return AutomaticReadTrigger.Activity;
        return AutomaticReadTrigger.Poll;
    }

    internal static bool AllowsSource(HidProfile p, Endpoint device)
    {
        if (p.FamilyMatch || p.InputQuery) return SharedBattery.AllowsSource(p, device);
        if (p.Link == LinkKind.Cable && (device.Link is not (LinkKind.Usb or LinkKind.Cable) ||
            device.Key.Child != null || device.Key.Slot != null || device.ReceiverSlots != 0)) return false;
        if (p.Protocol == HidProtocol.NuPhy) return NuPhyWh80.AllowsSource(p, device);
        if (p.Link == LinkKind.Cable && p.Protocol is HidProtocol.VgnBoard or HidProtocol.CounterBoard or HidProtocol.ByV4 &&
            !BoardStatus.AllowsSource(p, device)) return false;
        if (p.Protocol == HidProtocol.Evision &&
            !device.Name.Equals("ATK X1 ULTIMATE", StringComparison.OrdinalIgnoreCase) &&
            !device.Name.Equals("X1 ULTIMATE", StringComparison.OrdinalIgnoreCase)) return false;
        if (p.Protocol == HidProtocol.RazerFeature)
            return device.Key.Child == null && device.ReceiverSlots == 0 &&
                (device.Key.Slot == null || device.Key.Slot == 1 && p.Link == LinkKind.Receiver);
        if (p.Protocol == HidProtocol.HidPlus && !HidPlus.AllowsAutomaticSource(p, device)) return false;
        var trigger = Trigger(p);
        if (p.Protocol == HidProtocol.DriverCore)
        {
            if (device.Key.Child != null || device.ReceiverSlots != 0 || device.Key.Slot is not (null or 1) ||
                p.Link == LinkKind.Receiver && device.Link is not (LinkKind.Usb or LinkKind.Receiver)) return false;
        }
        else if (trigger == AutomaticReadTrigger.Poll) return true;
        if (trigger == AutomaticReadTrigger.Push)
        {
            if (p.Protocol != HidProtocol.Keychron8K) return true;
            // Generic Link-KM names cannot attribute an unsolicited frame to a child.
            if (!device.Name.Equals("Keychron M6 8K", StringComparison.OrdinalIgnoreCase)) return false;
        }
        int pointers = 0;
        foreach (var port in device.Interfaces!)
        {
            if (port is { Page: 1, Usage: 2, InputLength: > 0 })
            {
                if (++pointers > 1 || string.IsNullOrEmpty(port.HandleKey)) return false;
            }
            if (port is { Page: 1, Usage: 4 or 5 } ||
                trigger == AutomaticReadTrigger.Push && port is { Page: 1, Usage: 6 }) return false;
        }
        return pointers == 1;
    }
}
