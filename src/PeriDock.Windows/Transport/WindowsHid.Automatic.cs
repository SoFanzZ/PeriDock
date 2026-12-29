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
            device.Link == LinkKind.Receiver && !device.RespondingToInput)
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
                HidProtocol.RazerFeature => !running("RazerAppEngine") && !running("Razer Synapse") &&
                    !running("Razer Synapse Service"),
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
