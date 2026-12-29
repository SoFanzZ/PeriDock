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
        if (!AutomaticMailboxFree(protocol, IsRunning))
            throw new DeviceException(Failure.Busy) { Stage = ReadStage.Open };
    }

    private static bool IsRunning(string name)
    {
        var matches = Process.GetProcessesByName(name);
        foreach (var match in matches) match.Dispose();
        return matches.Length != 0;
    }

    internal static bool AutomaticMailboxFree(HidProtocol protocol, Func<string, bool> running)
    {
        try
        {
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
                HidProtocol.DriverCore => !running("DriverCore") && !running("LunaFury") && !running("batteryhub-taskbar") &&
                    !running("LAMZU") && !running("WLmouse") && !running("Glorious CORE") && !running("M HUB"),
                _ when SharedBattery.IsFamily(protocol) => !running("batteryhub-taskbar") &&
                    !running("ATK HUB") && !running("ATKHUB") && !running("VGN HUB") && !running("VXE HUB") &&
                    !running("DriverCore"),
                HidProtocol.NinjaPower => !running("Ninjutso") && !running("Ninjaforce"),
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
