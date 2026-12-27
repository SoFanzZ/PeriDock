using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

// A printed reference for the keyboard's LEDs. No selected level, estimated
// percentage or link to telemetry. See the Node 75 LP manual, sections 03 and 09.
public sealed class Node75Guide
{
    private Node75Guide() { }
    private static readonly Node75Guide Instance = new();

    public sealed record Band(int Columns, string Range)
    {
        public int LitWidth => Columns * 8;
        public string Caption => $"亮 {Columns} 列，电量 {Range}";
    }

    public IReadOnlyList<Band> Bands { get; } = Array.AsReadOnly<Band>(
    [
        new(1, "1–20%"), new(2, "21–45%"), new(3, "46–70%"), new(4, "71–95%"), new(5, "96–100%")
    ]);

    internal static Node75Guide? For(DeviceCard card)
    {
        // Neither a user alias nor a different keyboard sharing the U1 PID
        // should receive the ANSI shortcut. Use only the active catalog label.
        if (card.Paused || card.Active is not
            { Discovered: true, BusReleased: false, State: not LinkState.Offline, Error: Failure.Unsupported } ||
            card.Device is not { Kind: DeviceKind.Keyboard, Vendor: Vendor.NuPhy, Label: "NuPhy Node 75 LP",
                UsbMatch: UsbMatch.IdentificationOnly, DiscoveryError: Failure.None }) return null;
        var name = card.Device.Link switch
        {
            LinkKind.Receiver => "Node 75 LP Dongle",
            LinkKind.Cable => "Node 75 LP",
            _ => null
        };
        return name != null && name.Equals(card.Device.Name, StringComparison.OrdinalIgnoreCase) ? Instance : null;
    }
}
