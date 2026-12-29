using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HidPlusSessionScopeTests
{
    [Theory]
    [InlineData(0x046d, 0xc09b)]
    [InlineData(0x046d, 0xc539)]
    [InlineData(0x1532, 0x00c1)]
    public async Task GetterHintsArePrivateToOneApprovedConnection(int vid, int pid)
    {
        var clock = new Clock();
        var device = HidReplay.At((ushort)vid, (ushort)pid);
        var inventory = new Inventory(device);
        var hints = new List<BatterySessionHint?>();
        var adapter = new TestBrand((endpoint, _) =>
        {
            hints.Add(endpoint.ReadSessionHint);
            return Task.FromResult(Observation.Report(clock.Cell(63)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.Empty(hints);
        monitor.SetPreview(device.Id, true);
        await monitor.RefreshAsync(true);
        var first = Assert.Single(hints);
        Assert.NotNull(first);
        Assert.Null(Assert.Single(monitor.Snapshot()).Device.ReadSessionHint);
        Assert.DoesNotContain(nameof(Endpoint.ReadSessionHint),
            JsonSerializer.Serialize(device with { ReadSessionHint = first }), StringComparison.Ordinal);

        clock.Advance();
        await monitor.RefreshAsync(true);
        Assert.Equal(2, hints.Count);
        Assert.Same(first, hints[1]);
        inventory.Remove(new(device.BusId));
        await monitor.RefreshAsync(true);
        Assert.Equal(2, hints.Count);
        monitor.SetPreview(device.Id, true);
        clock.Advance();
        await monitor.RefreshAsync(true);
        Assert.Equal(3, hints.Count);
        Assert.NotNull(hints[2]);
        Assert.NotSame(first, hints[2]);
    }
}
