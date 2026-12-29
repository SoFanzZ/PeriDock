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
    private static void GuardAutomaticAccess(Endpoint device, HidProtocol protocol)
    {
        if (!device.AutomaticRead) return;
        if (!device.AutoReadCandidate || device.BatteryProtocol != protocol.ToString() ||
            device.Link is LinkKind.Receiver or LinkKind.NearLink && !device.RespondingToInput)
            throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        if (!AutomaticMailboxFree(protocol, IsRunning, device.Interfaces is { Count: > 0 } ports ? ports[0].Vid : null))
            throw new DeviceException(Failure.Busy) { Stage = ReadStage.Open };
    }

    private static bool IsRunning(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var match in matches) match.Dispose();
        return matches.Length != 0;
    }

    internal static bool AutomaticMailboxFree(HidProtocol protocol, Func<string, bool> running, ushort? vid = null)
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
                protocol == HidProtocol.DeluxInfo && (running("M800Control") || running("Ninjutso") ||
                    running("Legion Accessory Central")) ||
                protocol is HidProtocol.PulsarXs or HidProtocol.CompXPower &&
                    (running("Pulsar Fusion") || vid is null or 0x1b1c && running("iCUE") || running("LAMZU")) ||
                protocol == HidProtocol.VaxeePower && running("VAXEE Control Center")) return false;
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
                HidProtocol.Haste2 or HidProtocol.Pulsefire => !running("NGenuity") && !running("HyperX NGENUITY"),
                HidProtocol.Aurora => !running("LAMZU") && !running("WLmouse"),
                HidProtocol.DriverCore => !running("DriverCore") && !running("LunaFury") &&
                    !running("LAMZU") && !running("WLmouse") && !running("Glorious CORE") && !running("M HUB"),
                _ when SharedBattery.IsFamily(protocol) =>
                    !running("ATK HUB") && !running("ATKHUB") && !running("VGN HUB") && !running("VXE HUB") &&
                    !running("DriverCore"),
                HidProtocol.NinjaPower or HidProtocol.NinjaStatus =>
                    !running("Ninjutso") && !running("Ninjaforce") && !running("Sprime"),
                HidProtocol.CompX or HidProtocol.CompXControl or HidProtocol.CompXSingle =>
                    !running("ATK HUB") && !running("ATKHUB") && !running("VGN HUB") && !running("VXE HUB") &&
                    !running("Pulsar Fusion") && !running("LAMZU"),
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
}
