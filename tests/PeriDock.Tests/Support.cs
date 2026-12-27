using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

internal sealed class Clock : TimeProvider
{
    private DateTimeOffset now = new(2026, 10, 1, 1, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => now;
    private long elapsedTicks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => elapsedTicks;
    public void AdjustClock(int minutes) => now = now.AddMinutes(minutes);
    public void AdvanceSeconds(int seconds)
    {
        now = now.AddSeconds(seconds);
        elapsedTicks += TimeSpan.FromSeconds(seconds).Ticks;
    }
    public void Advance(int minutes = 1)
    {
        now = now.AddMinutes(minutes);
        elapsedTicks += TimeSpan.FromMinutes(minutes).Ticks;
    }
    public Cell Cell(int? percent, string part = Core.Cell.Main, ChargeState charge = ChargeState.NotCharging,
        Origin source = Origin.VendorHid) => new(part, percent, null, source, now, source == Origin.Windows ? null : now, charge);
}

internal sealed class Inventory(params Endpoint[] devices) : IDiscovery
{
    public Endpoint[] Items { get; set; } = devices;
    public Failure BluetoothError { get; set; }
    public Failure UsbError { get; set; }
    public event Action? Changed;
    public event Action<DeviceRemoval>? Removed;
    public void Signal() => Changed?.Invoke();
    public void Remove(DeviceRemoval removal) => Removed?.Invoke(removal);
    public int ScanCount { get; private set; }
    public Task<ScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        ScanCount++;
        return Task.FromResult(new ScanResult(Items, BluetoothError, UsbError));
    }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class TestBrand(Func<Endpoint, CancellationToken, Task<Observation>> read) : IDeviceAdapter
{
    public string Protocol => "synthetic-test-only";
    public bool Matches(Endpoint endpoint) => true;
    public Capability Capabilities(Endpoint endpoint) => Capability.Percent | Capability.Charging;
    public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken) => read(endpoint, cancellationToken);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class Notifications : INotifications
{
    public bool MayInterrupt { get; set; } = true;
    public bool Available { get; set; } = true;
    public List<Alert> Sent { get; } = [];

    public bool TryNotify(Alert alert)
    {
        if (!Available) return false;
        Sent.Add(alert);
        return true;
    }
}
