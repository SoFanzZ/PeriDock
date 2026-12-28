using PeriDock.Application;

namespace PeriDock.Tests;

// Existing bus lifecycle tests use the same guarded commands as the desktop.
internal static class TestDriverActions
{
    public static async Task<bool> ReleaseBusAsync(this DeviceMonitor monitor, string bus)
    {
        foreach (var card in monitor.Snapshot())
        {
            var target = DriverHandoff.Targets(card).FirstOrDefault(c => c.Device.BusId == bus);
            if (target != null) return await monitor.TryHandoffAsync(card, target) != null;
        }
        return false;
    }

    public static void RestoreBus(this DeviceMonitor monitor, string bus)
    {
        foreach (var card in monitor.Snapshot())
        {
            var target = card.Channels.FirstOrDefault(c => c.BusReleased && c.Device.BusId == bus);
            if (target == null) continue;
            Assert.Equal(bus, monitor.TryRestoreForDriver(card, target.Device.Id));
            return;
        }
        Assert.Fail("The expected device was not handed off.");
    }
}
