using System.IO;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.Shell;

// Explicit local test mode. No device IDs, names, values, credentials or paths in sample data.
internal sealed class Measurement
{
    private DateTimeOffset last;
    private (int Count, bool Paused)? previous;

    public void Sample(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        var now = DateTimeOffset.UtcNow;
        var fresh = cards.Where(c => c.Active.Current.Count > 0).ToList();
        if (previous == (fresh.Count, paused) && now - last < TimeSpan.FromSeconds(4)) return;
        last = now;
        previous = (fresh.Count, paused);
        var metrics = new
        {
            utc = now,
            paused,
            fresh = fresh.Count,
            bluetooth = fresh.Count(c => c.Device.IsBluetooth),
            receiver = fresh.Count(c => c.Device.Link == LinkKind.Receiver)
        };
        try
        {
            File.WriteAllText("monitor.json.tmp", JsonSerializer.Serialize(metrics));
            File.Move("monitor.json.tmp", "monitor.json", overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
