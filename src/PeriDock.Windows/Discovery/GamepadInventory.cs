using PeriDock.Core;
using Windows.Devices.Power;
using Windows.Gaming.Input;
using Windows.System.Power;

namespace PeriDock.Windows.Discovery;

internal readonly record struct GamepadPower(BatteryStatus Status, int? Remaining, int? Full);

// The callable is scoped to one enumeration. Neither WinRT objects nor controller IDs are
// retained between reads. Discovery never invokes the battery property or reads any input.
internal sealed record GamepadEntry(Endpoint Device, Func<GamepadPower?> Battery)
{
    internal static GamepadEntry? Create(string? id, string? name, bool wireless, Func<GamepadPower?> read)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var key = new ChannelKey(DeviceNames.OpaqueKey("gamepad:" + id),
            wireless ? LinkKind.GamepadWireless : LinkKind.GamepadWired);
        return new(new(key, DeviceNames.Display(name, "游戏手柄"), DeviceKind.Gamepad, LinkState.Online), read);
    }
}

internal sealed class GamepadInventory
{
    internal Func<CancellationToken, IReadOnlyList<GamepadEntry>> Enumerate { get; init; } = EnumerateWindows;
    internal Func<Action, Action<DeviceRemoval>, IDisposable> Subscribe { get; init; } = NativeEvents.Start;

    internal IReadOnlyList<Endpoint> Discover(CancellationToken token) =>
        Enumerate(token).GroupBy(item => item.Device.BusId, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).Select(group => group.First().Device).ToArray();

    internal Observation Read(Endpoint device, TimeProvider time, CancellationToken token)
    {
        // Do not use the player index, name, VID/PID or a stale controller object.
        var found = Enumerate(token).Where(item => item.Device.BusId == device.BusId).Take(2).ToArray();
        if (found is not [var match] || match.Device.Key != device.Key)
            return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        token.ThrowIfCancellationRequested();
        var power = match.Battery();
        token.ThrowIfCancellationRequested();
        return Interpret(power, time.GetUtcNow());
    }

    internal static Observation Interpret(GamepadPower? power, DateTimeOffset now)
    {
        if (power is not { } data || data.Status == BatteryStatus.NotPresent ||
            data.Remaining is not int left || data.Full is not int full)
            return Observation.Fault(Failure.Unsupported, LinkState.Online);
        if (!Enum.IsDefined(data.Status) || BatteryScale.FromRange(left, 0, full) is not { } level)
            return Observation.Fault(Failure.InvalidReport, LinkState.Online);
        var (charge, source) = data.Status switch
        {
            BatteryStatus.Charging => (ChargeState.Charging, PowerSource.External),
            BatteryStatus.Discharging => (ChargeState.Discharging, PowerSource.Battery),
            _ => (ChargeState.NotCharging, PowerSource.Unknown)
        };
        return Observation.Report(new Cell(Cell.Main, level.Percent, level.Tier,
            Origin.Windows, now, null, charge, source)
        {
            Steps = level.Tier.HasValue ? new(left, full) : null,
            Gauge = new(GaugeKind.WindowsCapacity, left, 0, full)
        });
    }

    // Windows can expose one controller through several projections. Walk the
    // raw catalogue once and use the typed view only for its power property.
    internal static GamepadPower? ReadPower(Func<GamepadPower?>? typed, Func<GamepadPower?> raw, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (typed != null)
        {
            try
            {
                if (typed() is { } result)
                {
                    // Only a missing capacity warrants another projection. A missing
                    // battery or a malformed value must not be masked by another read.
                    if (result.Status == BatteryStatus.NotPresent || !Enum.IsDefined(result.Status) ||
                        result.Remaining is < 0 || result.Full is <= 0 ||
                        result.Remaining.HasValue && result.Full.HasValue)
                        return result;
                    // Raw is bound to the same controller. Never mix its denominator,
                    // level or charge state with the partial typed report.
                }
            }
            catch (NotSupportedException) { /* A raw controller may have no Gamepad view. */ }
        }
        token.ThrowIfCancellationRequested();
        return raw();
    }

    // Windows can present a permanent synthetic full battery for this pad in
    // both radio and wired modes. Do not reject genuine 100% on other pads.
    internal static GamepadPower? WithoutPlaceholder(GamepadPower power, ushort vid, ushort pid, int? rate) =>
        vid == 0x37d7 && pid == 0x2401 && rate == null &&
        power is { Status: BatteryStatus.Discharging, Remaining: 1000, Full: 1000 } ? null : power;

    private static GamepadPower? Power(RawGameController source, BatteryReport? report)
    {
        if (report == null) return null;
        GamepadPower power = new(report.Status, report.RemainingCapacityInMilliwattHours,
            report.FullChargeCapacityInMilliwattHours);
        if (power is not { Status: BatteryStatus.Discharging, Remaining: 1000, Full: 1000 }) return power;
        return WithoutPlaceholder(power, source.HardwareVendorId, source.HardwareProductId,
            report.ChargeRateInMilliwatts);
    }

    private static IReadOnlyList<GamepadEntry> EnumerateWindows(CancellationToken token)
    {
        var results = new List<GamepadEntry>();
        foreach (var raw in RawGameController.RawGameControllers)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var entry = GamepadEntry.Create(raw.NonRoamableId, raw.DisplayName, raw.IsWireless, () =>
                    ReadPower(() => Power(raw, Gamepad.FromGameController(raw)?.TryGetBatteryReport()),
                        () => Power(raw, raw.TryGetBatteryReport()), token));
                if (entry != null) results.Add(entry);
            }
            catch (Exception ex) when (DeviceErrors.From(ex) == Failure.Disconnected)
            {
                // A different controller can still be available during hot unplug.
            }
        }
        return results;
    }

    private sealed class NativeEvents(Action changed, Action<DeviceRemoval> removed) : IDisposable
    {
        private volatile bool stopped;
        internal static NativeEvents Start(Action changed, Action<DeviceRemoval> removed)
        {
            var events = new NativeEvents(changed, removed);
            try
            {
                RawGameController.RawGameControllerAdded += events.Added;
                RawGameController.RawGameControllerRemoved += events.Removed;
                return events;
            }
            catch { events.Dispose(); throw; }
        }

        private void Added(object? sender, RawGameController pad)
        {
            if (!stopped) changed();
        }

        private void Removed(object? sender, RawGameController pad)
        {
            if (stopped) return;
            string? id = null;
            try { id = pad.NonRoamableId; }
            catch (Exception) { /* Already gone. Reconcile via discovery. */ }
            if (!stopped && !string.IsNullOrWhiteSpace(id)) removed(new(DeviceNames.OpaqueKey("gamepad:" + id)));
            if (!stopped) changed();
        }

        public void Dispose()
        {
            if (stopped) return;
            stopped = true;
            try { RawGameController.RawGameControllerRemoved -= Removed; } catch (Exception) { }
            try { RawGameController.RawGameControllerAdded -= Added; } catch (Exception) { }
        }
    }
}
