using System.IO;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.Shell;

// Explicit local test mode. No device IDs, names, values, credentials or paths in sample data.
internal sealed class Measurement
{
    private readonly string path = Path.GetFullPath("monitor.json");
    private DateTimeOffset last;
    private (int Count, int Bluetooth, int Receiver, int Measured, bool Paused)? previous;

    public void Sample(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        var now = DateTimeOffset.UtcNow;
        var fresh = cards.Where(c => c.Active.Current.Count > 0).ToList();
        var bluetooth = fresh.Count(c => c.Device.IsBluetooth);
        var receiver = fresh.Count(c => c.Device.Link == LinkKind.Receiver);
        var measured = fresh.Count(c => c.Active.Current.Any(x => x.Value.SampledAt.HasValue));
        var status = (fresh.Count, bluetooth, receiver, measured, paused);
        if (previous == status && now - last < TimeSpan.FromSeconds(4)) return;
        last = now;
        previous = status;
        var metrics = new
        {
            utc = now,
            paused,
            fresh = fresh.Count,
            bluetooth,
            receiver,
            measured,
            bluetoothEvidence = fresh.Where(c => c.Device.IsBluetooth).Select(c => c.Active.LastSuccess).Max()?.ToUnixTimeSeconds(),
            receiverEvidence = fresh.Where(c => c.Device.Link == LinkKind.Receiver).Select(c => c.Active.LastSuccess).Max()?.ToUnixTimeSeconds(),
            utcSeconds = now.ToUnixTimeSeconds()
        };
        try
        {
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(metrics));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
