using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal sealed record LevelSnapshot(IReadOnlyList<BluetoothInventory.Node> Items, Failure Error);

// Native enumeration is always invoked on a worker. Tests replace these entry points without opening a radio.
internal sealed class InventorySources
{
    internal GamepadInventory Gamepads { get; init; } = new();
    internal Func<CancellationToken, Task<IReadOnlyList<BluetoothInventory.Node>>> Levels { get; init; } =
        ct => Task.FromResult(BluetoothInventory.ReadLevels(ct));
    internal Func<Dictionary<string, string>, CancellationToken, Task<IReadOnlyList<Endpoint>>> Hid { get; init; } =
        (paths, ct) => Task.FromResult(HidInventory.Enumerate(paths, ct));
    internal Func<bool, Task<LevelSnapshot>, Dictionary<string, string>, CancellationToken, Task<IReadOnlyList<Endpoint>>>
        Bluetooth { get; init; } = BluetoothInventory.EnumerateAsync;
}
