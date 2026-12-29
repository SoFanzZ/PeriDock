using System.ComponentModel;
using System.Diagnostics;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid
{
    // Shared control mailboxes can be open even while the vendor tool is
    // exchanging commands. Yield before the first automatic transaction.
    // Only check known executables on an admitted read. No background watcher,
    // paths, process list, arguments or persistent cache.
    internal static void GuardAutomaticAccess(Endpoint device, HidProtocol protocol, Func<string, bool>? running = null)
    {
        if (!device.AutomaticRead) return;
        if (!device.AutoReadCandidate || device.BatteryProtocol != protocol.ToString() ||
            device.Interfaces is not { Count: > 0 } ports ||
            HidCatalog.ProfileFor(device) is not { } profile || profile.Protocol != protocol || profile.Link != device.Link ||
            AutomaticHidPolicy.Trigger(profile) != device.AutomaticTrigger ||
            device.AutomaticTrigger != AutomaticReadTrigger.Poll && !device.RespondingToInput)
            throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        GuardMailbox(protocol, ports[0], running);
    }

    private static void GuardMailbox(HidProtocol protocol, HidInterface port, Func<string, bool>? running = null)
    {
        // An inconclusive process check still blocks the read, but is not
        // evidence for telling the user another program is running.
        bool conflict = false;
        bool Active(string name)
        {
            if (!(running ?? IsRunning)(name)) return false;
            conflict = true;
            return true;
        }
        if (!ProductMailboxFree(protocol, Active, port.Vid, port.Pid))
            throw new DeviceException(Failure.Busy) { Stage = conflict ? ReadStage.SoftwareConflict : ReadStage.Open };
    }

    private static bool IsRunning(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var match in matches) match.Dispose();
        return matches.Length != 0;
    }

    internal static bool AutomaticMailboxFree(HidProtocol protocol, Func<string, bool> running, ushort? vid = null) =>
        ProductMailboxFree(protocol, running, vid, null);

    internal static bool ProductMailboxFree(HidProtocol protocol, Func<string, bool> running, ushort? vid, ushort? pid)
    {
        try
        {
            // Avoid racing another battery monitor over the same feature mailbox.
            if (running("batteryhub-taskbar") || running("BatteryHub") || running("HaloBattery")) return false;
            if (protocol == HidProtocol.QuantumUsb && (running("QuantumENGINE") || running("JBL QuantumENGINE")) ||
                protocol == HidProtocol.LiftElite && (running("NZXT CAM") || running("NZXT CAM Helper")) ||
                protocol == HidProtocol.AjazzNl && running("AJAZZ") ||
                protocol == HidProtocol.MasterStatus && (running("MasterPlus") || running("MasterPlusApp")) ||
                protocol == HidProtocol.KoneAir && (running("ROCCAT Swarm") || running("ROCCAT_Swarm")) ||
                protocol == HidProtocol.PulseStatus && (running("NGenuity") || running("HyperX NGENUITY")) ||
                protocol == HidProtocol.Telink && running("DeviceDriver") ||
                protocol == HidProtocol.DeluxInfo && (vid is null or 0x248a && (running("M800Control") || running("Ninjutso")) ||
                    vid is null or 0x17ef && running("Legion Accessory Central")) ||
                protocol == HidProtocol.CompXPower && vid is null or 0x1b1c && running("iCUE") ||
                protocol == HidProtocol.VaxeePower && vid is null or 0x3057 && running("VAXEE Control Center")) return false;
            return protocol switch
            {
                HidProtocol.RazerFeature or HidProtocol.RazerAudio => !running("RazerAppEngine") && !running("Razer Synapse") &&
                    !running("Razer Synapse Service"),
                HidProtocol.Aerox => !running("SteelSeriesGG") && !running("SteelSeriesEngine") &&
                    !running("SteelSeriesGGClient") && !running("OpenGG") && !running("OpenGG.Desktop"),
                HidProtocol.NuPhy => !running("NuPhyIO") && !running("NuPhy Console"),
                HidProtocol.VgnBoard or HidProtocol.CounterBoard =>
                    !running("VGN HUB") && !running("VGNHUB") && !running("VXE HUB") &&
                    !running("ATK HUB") && !running("ATKHUB"),
                HidProtocol.ByV4 or HidProtocol.VgnKc2 =>
                    !running("VGN HUB") && !running("VGNHUB") && !running("VXE HUB"),
                HidProtocol.Evision => !running("ATK HUB") && !running("ATKHUB"),
                HidProtocol.Haste2 or HidProtocol.Pulsefire or HidProtocol.CloudAlpha or HidProtocol.CloudFlight or
                    HidProtocol.CloudAlpha2 => !running("NGenuity") && !running("HyperX NGENUITY"),
                HidProtocol.QuantumLegacy => !running("QuantumENGINE") && !running("JBL QuantumENGINE"),
                HidProtocol.RogDirect => !running("ArmouryCrate") && !running("ArmouryCrate.UserSessionHelper"),
                HidProtocol.MchoseInfo => !running("M HUB") && !running("MCHOSE HUB"),
                HidProtocol.Retro87 => !running("8BitDo Ultimate Software") && !running("8BitDo Ultimate Software V2"),
                HidProtocol.Aula8K => !running("AULA HUB"),
                HidProtocol.Aurora => (vid == 0x36a7 || !running("LAMZU")) &&
                    (vid is not (null or 0x36a7) || !running("WLmouse")),
                HidProtocol.DriverCore => DriverCoreMailboxFree(running, vid, pid),
                HidProtocol.NinjaPower or HidProtocol.NinjaStatus =>
                    !running("Ninjutso") && !running("Ninjaforce") && !running("Sprime"),
                _ when SharedBattery.IsFamily(protocol) || protocol is HidProtocol.CompX or
                    HidProtocol.CompXControl or HidProtocol.CompXSingle => SharedMailboxFree(protocol, running, vid, pid),
                HidProtocol.SonixPage => !running("AULA HUB") && !running("AJAZZ"),
                HidProtocol.Keychron8K => !running("Keychron Launcher"),
                HidProtocol.HidPlus => !running("lghub_agent") && !running("lghub") &&
                    !running("OnboardMemoryManager") && !running("LCore"),
                _ => false
            };
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Several vendors use the same firmware family. Use the descriptor's
    // VID/PID, not the display name, to identify competing vendor utilities.
    private static bool SharedMailboxFree(HidProtocol protocol, Func<string, bool> running, ushort? vid, ushort? pid)
    {
        bool hub = vid is null or 0x373b || protocol == HidProtocol.EvisionHubKeys ||
            vid == 0x3554 && pid is null or 0xf503 or 0xf505 or 0xfb56;
        if (hub && (running("ATK HUB") || running("ATKHUB") || running("VGN HUB") || running("VGNHUB") ||
            running("VXE HUB"))) return false;
        if ((vid is null or 0x3710 || vid == 0x3554 && pid is null or 0xf508) && running("Pulsar Fusion")) return false;
        if ((vid == null || vid == 0x3554 && pid is null or 0xf50d or 0xf50f or 0xf510) && running("LAMZU")) return false;
        if (vid == 0x36a7 && running("WLmouse")) return false;
        return vid is not (null or 0x33e4 or 0x36a7 or 0x3770) || !running("DriverCore");
    }

    private static bool DriverCoreMailboxFree(Func<string, bool> running, ushort? vid, ushort? pid)
    {
        if (running("DriverCore")) return false;
        if (vid is null or 0x373e && pid is null or 0x0032 or 0x0033 or 0x0054 or 0x0084 && running("LunaFury")) return false;
        if ((vid is null or 0x37b0 || vid == 0x373e && pid is null or 0x0016 or 0x001d) && running("LAMZU")) return false;
        if (vid is null or 0x36a7 && running("WLmouse")) return false;
        if (vid is null or 0x258a && running("Glorious CORE")) return false;
        return vid is not (null or 0x2023) || !running("M HUB");
    }
}
