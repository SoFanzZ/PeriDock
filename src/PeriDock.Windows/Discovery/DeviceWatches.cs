using PeriDock.Application;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public readonly record struct WatchReadiness(bool Classic, bool LowEnergy, bool Hid)
{
    public bool Complete => Classic && LowEnergy && Hid;
}

internal enum WatchSource { Classic, LowEnergy, Hid }

internal interface IDeviceWatch : IDisposable
{
    DeviceWatcherStatus Status { get; }
    void Start();
}

// Lifecycle calls come from the desktop dispatcher. The transport may also read HidReady.
internal sealed class DeviceWatches(TimeProvider time, Func<WatchSource, IDeviceWatch> create) : IDisposable
{
    private readonly Slot classic = new(WatchSource.Classic, time, create);
    private readonly Slot lowEnergy = new(WatchSource.LowEnergy, time, create);
    private readonly Slot hid = new(WatchSource.Hid, time, create);
    private bool enabled, disposed;

    public bool HidReady => hid.Ready;
    public WatchReadiness Readiness => new(classic.Ready, lowEnergy.Ready, hid.Ready);
    public bool IsCurrent(IDeviceWatch sender) => classic.Owns(sender) || lowEnergy.Owns(sender) || hid.Owns(sender);

    public bool Start()
    {
        if (disposed) return false;
        enabled = true;
        return Maintain();
    }

    public bool Maintain()
    {
        if (!enabled) return false;
        // Always visit all three sources, even if one is missing.
        return classic.Maintain() & lowEnergy.Maintain() & hid.Maintain();
    }

    public void Stop()
    {
        enabled = false;
        classic.Reset();
        lowEnergy.Reset();
        hid.Reset();
    }

    public void Dispose()
    {
        disposed = true;
        Stop();
    }

    private sealed class Slot(WatchSource source, TimeProvider time, Func<WatchSource, IDeviceWatch> create)
    {
        private volatile IDeviceWatch? current;
        private PollDelay retry, startup;
        private int failures;

        private DeviceWatcherStatus Status
        {
            get
            {
                try { return current?.Status ?? DeviceWatcherStatus.Stopped; }
                catch (Exception) { return DeviceWatcherStatus.Aborted; }
            }
        }

        public bool Ready => Status == DeviceWatcherStatus.EnumerationCompleted;
        public bool Owns(IDeviceWatch sender) => ReferenceEquals(current, sender);

        public bool Maintain()
        {
            if (current == null)
            {
                if (!retry.Due) return false;
                try
                {
                    current = create(source);
                    startup = new(time, TimeSpan.FromMinutes(2));
                    current.Start();
                }
                catch (Exception) { return Retire(); }
            }
            switch (Status)
            {
                case DeviceWatcherStatus.EnumerationCompleted:
                    failures = 0;
                    return true;
                case DeviceWatcherStatus.Started when !startup.Due:
                    return true;
                default:
                    return Retire();
            }
        }

        private bool Retire()
        {
            Close();
            retry = new(time, TimeSpan.FromSeconds(Math.Min(900, 30 << failures)));
            failures = Math.Min(5, failures + 1);
            return false;
        }

        private void Close()
        {
            var old = current;
            current = null;
            try { old?.Dispose(); }
            catch (Exception) { /* A disconnected radio cannot prevent disposal of other sources. */ }
        }

        public void Reset()
        {
            Close();
            failures = 0;
            retry = default;
        }
    }
}
