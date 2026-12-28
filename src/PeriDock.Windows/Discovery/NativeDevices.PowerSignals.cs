using System.Runtime.InteropServices;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    // HIDP_BUTTON_CAPS describes binary HID usages. We inspect Feature
    // metadata only, never a keyboard's input report or key state.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    internal struct BinaryCaps
    {
        [FieldOffset(0)] public ushort Page;
        [FieldOffset(2)] public byte Report;
        [FieldOffset(3)] public byte IsAlias;
        [FieldOffset(4)] public ushort Flags;
        [FieldOffset(6)] public ushort Collection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(15)] public byte Absolute;
        [FieldOffset(56)] public ushort First;
        [FieldOffset(58)] public ushort Last;
        [FieldOffset(68)] public ushort DataIndex;
        [FieldOffset(70)] public ushort LastDataIndex;
    }

    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_GetButtonCaps(int type, BinaryCaps* entries, ref ushort count, nint data);

    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_GetUsages(int type, ushort page, ushort collection, ushort* usages,
        ref uint count, nint data, byte* report, uint length);

    private const ushort Charging = 0x44, Discharging = 0x45, FullyCharged = 0x46;

    private static BatterySignals Signal(ushort usage) => usage switch
    {
        Charging => BatterySignals.Charging, Discharging => BatterySignals.Discharging,
        FullyCharged => BatterySignals.Full, _ => BatterySignals.None
    };

    private static BatteryFeature? WithPowerSignals(HidCaps caps, BatteryFeature feature, ReadOnlySpan<ValueCaps> values,
        ReadOnlySpan<BinaryCaps> binary)
    {
        // The descriptor size is a per-report maximum, shared by every scalar
        // and binary control with that ID. Count metadata, not report contents.
        int limit = (caps.Feature - 1) * 8;
        Span<ushort> used = stackalloc ushort[256];
        used.Clear();
        BatterySignals scalar = default, flags = default;
        BatterySignalWidths widths = default;
        foreach (ref readonly var entry in values)
        {
            if (entry.Report != feature.ReportId)
            {
                uint bits = (uint)entry.Bits * entry.Count;
                if (bits == 0 || bits > limit - used[entry.Report]) return null;
                used[entry.Report] += (ushort)bits;
                continue;
            }
            if (Measure(entry) != null) continue;
            var flag = Signal(entry.Usage);
            if (flag == 0 || (scalar & flag) != 0 || entry.Page != BatterySystem ||
                entry.Collection != feature.Collection || entry.Absolute != 1 || (entry.Flags & 0x147) != 2 ||
                entry.Units != 0 || entry.UnitsExponent != 0 || entry.HasNull != 0 || entry.Count != 1 ||
                entry.Minimum != 0 || entry.Maximum != 1 || entry.Bits is < 2 or > 32)
                return null;
            scalar |= flag;
            if (entry.Bits != 8)
                widths = flag switch
                {
                    BatterySignals.Charging => widths with { Charging = (byte)entry.Bits },
                    BatterySignals.Discharging => widths with { Discharging = (byte)entry.Bits },
                    _ => widths with { Full = (byte)entry.Bits }
                };
        }

        foreach (ref readonly var entry in binary)
        {
            if (entry.IsAlias != 0 || entry.IsRange > 1 || entry.Absolute != 1 || (entry.Flags & 0x147) != 2) return null;
            ushort last = entry.IsRange == 1 ? entry.Last : entry.First;
            if (entry.First == 0 || entry.First > last) return null;
            if (entry.Report != feature.ReportId)
            {
                // FeatureIndices covers every report in the collection. Count independent,
                // numbered controls without ever reading them or using them as power signals.
                // A separate standard charge-status report may coexist with
                // the gauge. Never fetch it or combine asynchronously sampled flags.
                bool separateState = entry.Page == BatterySystem && entry.Collection == feature.Collection &&
                    entry.First >= Charging && last <= FullyCharged;
                if (feature.ReportId == 0 || entry.Report == 0 ||
                    !separateState && entry.Page is not (0x08 or 0x09 or 0x0c or >= 0xff00)) return null;
                int width = last - entry.First + 1;
                if (width > limit - used[entry.Report]) return null;
                used[entry.Report] += (ushort)width;
                continue;
            }
            if (entry.Page != BatterySystem || entry.Collection != feature.Collection ||
                entry.First < Charging || last > FullyCharged) return null;
            for (ushort usage = entry.First; usage <= last; usage++)
            {
                var flag = Signal(usage);
                if (flag == 0 || ((flags | scalar) & flag) != 0) return null;
                flags |= flag;
            }
        }

        var result = feature with { ValueSignals = scalar, ButtonSignals = flags, SignalWidths = widths };
        return result.IsValid && caps.Feature >= result.MinimumBytes ? result : null;
    }

    internal static BatterySignals DecodeBatteryUsages(BatterySignals allowed, ReadOnlySpan<ushort> usages)
    {
        BatterySignals result = default;
        foreach (ushort usage in usages)
        {
            var state = Signal(usage);
            if (state == 0 || (state & allowed) == 0 || (state & result) != 0)
                throw new DeviceException(Failure.InvalidReport);
            result |= state;
        }
        return result;
    }

    private static unsafe BatterySignals PowerSignals(BatteryFeature feature, nint data, byte* bytes, uint length)
    {
        BatterySignals result = default;
        if (feature.ButtonSignals != 0)
        {
            ushort* active = stackalloc ushort[3];
            uint count = 3;
            if (HidP_GetUsages(FeatureReport, BatterySystem, feature.Collection, active, ref count, data, bytes, length)
                != HidSuccess || count > 3) throw new DeviceException(Failure.InvalidReport);
            result = DecodeBatteryUsages(feature.ButtonSignals, new ReadOnlySpan<ushort>(active, (int)count));
        }
        if (feature.ValueSignals == 0) return result;
        for (ushort usage = Charging; usage <= FullyCharged; usage++)
        {
            var state = Signal(usage);
            if ((feature.ValueSignals & state) == 0) continue;
            if (HidP_GetUsageValue(FeatureReport, BatterySystem, feature.Collection, usage, out uint v, data,
                bytes, length) != HidSuccess || v > 1) throw new DeviceException(Failure.InvalidReport);
            if (v == 1) result |= state;
        }
        return result;
    }
}
