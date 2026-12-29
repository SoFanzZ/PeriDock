using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    private const int HidSuccess = 0x110000, FeatureReport = 2;
    private const ushort DeviceControls = 0x06, BatteryStrength = 0x20;
    private const ushort BatterySystem = 0x85, RelativeState = 0x64;

    // ABI offsets from HIDP_VALUE_CAPS (hidpi.h). Usage and DataIndex are
    // also the start of a range. Access the two end fields only for ranges.
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    internal struct ValueCaps
    {
        [FieldOffset(0)] public ushort Page;
        [FieldOffset(2)] public byte Report;
        [FieldOffset(3)] public byte IsAlias;
        [FieldOffset(4)] public ushort Flags;
        [FieldOffset(6)] public ushort Collection;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(15)] public byte Absolute;
        [FieldOffset(16)] public byte HasNull;
        [FieldOffset(18)] public ushort Bits;
        [FieldOffset(20)] public ushort Count;
        [FieldOffset(32)] public uint UnitsExponent;
        [FieldOffset(36)] public uint Units;
        [FieldOffset(40)] public int Minimum;
        [FieldOffset(44)] public int Maximum;
        [FieldOffset(56)] public ushort Usage;
        [FieldOffset(58)] public ushort LastUsage;
        [FieldOffset(68)] public ushort DataIndex;
        [FieldOffset(70)] public ushort LastDataIndex;
    }

    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_GetValueCaps(int type, ValueCaps* values, ref ushort count, nint data);

    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_GetUsageValue(int type, ushort page, ushort collection, ushort usage,
        out uint value, nint data, byte* report, uint length);

    // Only inspect the parser's descriptor metadata. Never read an input report
    // to learn its ID. Reject mixed or ambiguous reports before the first write.
    // The WH80 uses an undefined top-level usage on the desktop page. Never
    // let ordinary keyboard / mouse collections through the vendor-page gate.
    internal static bool Wh80Arrays(Attributes attr, int mi, HidCaps caps) =>
        attr is { Vid: 0x19f5, Pid: 0xa011, Revision: 0x0116 } && mi == 1 &&
        caps is { Page: 1, Usage: 0, Input: 65, Output: 65, Feature: 0,
            InputButtons: 0, OutputButtons: 0, InputValues: 1, OutputValues: 1, FeatureButtons: 0, FeatureValues: 0 };

    internal static bool HasWh80Arrays(SafeFileHandle file) => HasStatusArrays(file, IsWh80Field);

    internal static bool IsWh80Field(ValueCaps field) => field is
        { Report: 0, IsAlias: 0, IsRange: 0, Page: 1 or >= 0xff00, Bits: 8, Count: 64 };

    private static byte? DedicatedReport(nint data, HidCaps caps, bool hidPlus)
    {
        if (hidPlus && HidPlusReport(caps) is byte report)
            return HidPlusDirection(data, 0, caps.InputValues, caps.InputButtons, report, caps.Input) &&
                HidPlusDirection(data, 1, caps.OutputValues, caps.OutputButtons, report, caps.Output) ? report : null;
        if (!MayHaveStatusReports(caps)) return null;
        byte? input = ReadReportId(data, 0, caps.InputValues, 0);
        return input is byte id && ReadReportId(data, 1, caps.OutputValues, 0) == id ? id : null;
    }

    internal static byte? HidPlusReport(HidCaps caps) => caps switch
    {
        { Input: 7, Output: 7, Feature: 0 } when (caps.Page, caps.Usage) is
            (0xff00, 1) or (0xff43, 0x301) => 0x10,
        { Input: 20, Output: 20, Feature: 0 } when (caps.Page, caps.Usage) is
            (0xff00, 2) or (0xff43, 0x302) => 0x11,
        _ => null
    };

    // HID++ is often a single Data,Array,Absolute item. Windows can expose it
    // as a button array with no value widths. Never infer a size for a mixed
    // report, multiple arrays or a different top-level collection.
    private static unsafe bool HidPlusDirection(nint data, int direction, ushort values, ushort buttons,
        byte id, int length)
    {
        if (buttons == 0 && values is >= 1 and <= 64)
            return ReadReportId(data, direction, values, length) == id;
        if (values != 0 || buttons != 1) return false;
        BinaryCaps field;
        return HidP_GetButtonCaps(direction, &field, ref buttons, data) == HidSuccess &&
            buttons == 1 && HidPlusArray(field, id);
    }

    internal static bool HidPlusArray(BinaryCaps field, byte id) => id is 0x10 or 0x11 &&
        field.Report == id && field.IsAlias == 0 && (field.Flags & 0x107) == 0;

    private static unsafe HidReportIds? DirectionalReports(nint data, HidCaps caps)
    {
        if (!MayHaveStatusReports(caps)) return null;
        ushort ic = caps.InputValues, oc = caps.OutputValues;
        ValueCaps* input = stackalloc ValueCaps[ic];
        ValueCaps* output = stackalloc ValueCaps[oc];
        if (HidP_GetValueCaps(0, input, ref ic, data) != HidSuccess || ic != caps.InputValues ||
            HidP_GetValueCaps(1, output, ref oc, data) != HidSuccess || oc != caps.OutputValues) return null;
        return DirectionalReports(new ReadOnlySpan<ValueCaps>(input, ic), caps.Input,
            new ReadOnlySpan<ValueCaps>(output, oc), caps.Output);
    }

    // Each direction must contain just one nonzero ID with a full payload.
    // Seeing the required IDs somewhere on a shared mailbox is insufficient.
    internal static HidReportIds? DirectionalReports(ReadOnlySpan<ValueCaps> input, int inputBytes,
        ReadOnlySpan<ValueCaps> output, int outputBytes)
    {
        if (input.Length is 0 or > 64 || output.Length is 0 or > 64) return null;
        byte read = input[0].Report, write = output[0].Report;
        return read != 0 && write != 0 && read != write &&
            MatchesReportFields(input, read) && HasStatusFields(input, read, inputBytes) &&
            MatchesReportFields(output, write) && HasStatusFields(output, write, outputBytes)
            ? new(write, read) : null;
    }

    // The collection is vendor-defined. Prove both byte arrays, not just
    // that the requested numbers occur somewhere in the report descriptor.
    private static unsafe bool HasSharedPair(nint data, HidCaps caps, HidReportIds pair)
    {
        if (!MayHaveStatusReports(caps)) return false;
        ushort ic = caps.InputValues, oc = caps.OutputValues;
        ValueCaps* input = stackalloc ValueCaps[ic];
        ValueCaps* output = stackalloc ValueCaps[oc];
        return HidP_GetValueCaps(0, input, ref ic, data) == HidSuccess && ic == caps.InputValues &&
            HidP_GetValueCaps(1, output, ref oc, data) == HidSuccess && oc == caps.OutputValues &&
            SharedFields(new ReadOnlySpan<ValueCaps>(input, ic), caps.Input,
                new ReadOnlySpan<ValueCaps>(output, oc), caps.Output, pair);
    }

    internal static bool SharedFields(ReadOnlySpan<ValueCaps> input, int inputBytes,
        ReadOnlySpan<ValueCaps> output, int outputBytes, HidReportIds pair)
    {
        bool other = false;
        return Check(input, inputBytes, pair.Input, ref other) && Check(output, outputBytes, pair.Output, ref other) && other;

        static bool Check(ReadOnlySpan<ValueCaps> fields, int length, byte id, ref bool other)
        {
            if (id == 0 || !HasStatusFields(fields, id, length)) return false;
            foreach (ref readonly var field in fields)
            {
                if (field.Page < 0xff00 || field.Report == 0 || field.IsAlias != 0) return false;
                if (field.Report != id) { other = true; continue; }
                if (field.IsRange != 0 || field.Bits != 8 || (field.Flags & 1) != 0) return false;
            }
            return true;
        }
    }

    internal static bool MayHaveStatusReports(HidCaps caps) => caps is
        { Page: >= 0xff00, InputButtons: 0, OutputButtons: 0,
          InputValues: >= 1 and <= 64, OutputValues: >= 1 and <= 64 };

    private static unsafe byte? ReadReportId(nint data, int direction, ushort expected, int bytes)
    {
        ushort count = expected;
        ValueCaps* fields = stackalloc ValueCaps[expected];
        if (HidP_GetValueCaps(direction, fields, ref count, data) != HidSuccess || count != expected) return null;
        byte id = fields[0].Report;
        return SinglePayload(new ReadOnlySpan<ValueCaps>(fields, count), id, bytes) ? id : null;
    }

    internal static bool SinglePayload(ReadOnlySpan<ValueCaps> fields, byte id, int bytes)
    {
        if (!MatchesReportFields(fields, id)) return false;
        if (bytes == 0) return true;
        foreach (ref readonly var field in fields)
            if (field.IsRange != 0 || field.Bits != 8) return false;
        return HasStatusFields(fields, id, bytes);
    }

    // Unlike a dedicated report, a numbered status channel can contain several
    // commands. Check both directions of the exact pair on the handle in use.
    private static unsafe bool HasStatusReport(nint data, int direction, ushort expected, byte id, int bytes)
    {
        if (expected is 0 or > 64) return false;
        ushort count = expected;
        ValueCaps* fields = stackalloc ValueCaps[expected];
        return HidP_GetValueCaps(direction, fields, ref count, data) == HidSuccess && count == expected &&
            HasStatusFields(new ReadOnlySpan<ValueCaps>(fields, count), id, bytes);
    }

    internal static bool HasStatusFields(ReadOnlySpan<ValueCaps> fields, byte id, int bytes)
    {
        if (fields.Length is 0 or > 64 || bytes is < 2 or > ushort.MaxValue) return false;
        long bits = 0;
        foreach (ref readonly var field in fields)
        {
            if (field.Report != id) continue;
            if (field.IsAlias != 0 || field.Bits == 0 || field.Count == 0) return false;
            bits += (long)field.Bits * field.Count;
        }
        return bits == (bytes - 1) * 8L;
    }

    internal static bool MatchesReportFields(ReadOnlySpan<ValueCaps> fields, byte id)
    {
        if (fields.IsEmpty) return false;
        foreach (ref readonly var field in fields)
            if (field.Report != id || field.IsAlias != 0) return false;
        return true;
    }

    internal static bool IsNode75Status(SafeFileHandle handle) => HasStatusArrays(handle, IsNode75Field);

    // Both products have an undefined desktop usage. Prove each direction
    // independently. The model-specific field checks and commands stay separate.
    private static unsafe bool HasStatusArrays(SafeFileHandle handle, Func<ValueCaps, bool> matches)
    {
        if (HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            if (HidP_GetCaps(data, out var caps) != HidSuccess || caps is not
                { Page: 1, Usage: 0, Input: 65, Output: 65, Feature: 0, InputButtons: 0, OutputButtons: 0,
                    InputValues: 1, OutputValues: 1, FeatureButtons: 0, FeatureValues: 0 }) return false;
            for (int direction = 0; direction < 2; direction++)
            {
                ushort count = 1;
                ValueCaps field;
                if (HidP_GetValueCaps(direction, &field, ref count, data) != HidSuccess || count != 1 ||
                    !matches(field)) return false;
            }
            return true;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    internal static bool IsNode75Field(ValueCaps field) => field is
        { Report: 0, IsAlias: 0, IsRange: 0, Page: 1, Usage: 2, Bits: 8, Count: 64 };

    private static unsafe BatteryFeature? DescribeFeature(nint data, HidCaps caps)
    {
        if (!Eligible(caps)) return DescribeBatteryInput(data, caps);
        ushort count = caps.FeatureValues;
        ValueCaps* entries = stackalloc ValueCaps[count];
        if (HidP_GetValueCaps(FeatureReport, entries, ref count, data) != HidSuccess || count != caps.FeatureValues)
            return null;
        if (caps.FeatureButtons > 0)
        {
            // Do not enumerate optional binary fields unless this collection
            // first declares a standard battery value.
            bool battery = false;
            for (int i = 0; i < count; i++)
                if (Measure(entries[i]) != null) { battery = true; break; }
            if (!battery) return null;
        }
        ushort binaryCount = caps.FeatureButtons;
        BinaryCaps* binary = stackalloc BinaryCaps[binaryCount];
        if (binaryCount > 0 && (HidP_GetButtonCaps(FeatureReport, binary, ref binaryCount, data) != HidSuccess ||
            binaryCount != caps.FeatureButtons)) return null;
        return FindBattery(caps, new ReadOnlySpan<ValueCaps>(entries, count), new ReadOnlySpan<BinaryCaps>(binary, binaryCount));
    }

    private static bool Eligible(HidCaps caps) => caps is
        { Feature: >= 2 and <= 65, FeatureButtons: <= 16, FeatureValues: >= 1 and <= 32 } &&
        caps.FeatureIndices >= caps.FeatureValues + caps.FeatureButtons && caps.FeatureIndices <= caps.FeatureValues + 64 &&
        StandardBatteryAdapter.SupportedCollection(caps.Page, caps.Usage);

    private static BatteryField? Measure(ValueCaps entry) => (entry.Page, entry.Usage) switch
    {
        (DeviceControls, BatteryStrength) => BatteryField.Strength,
        (BatterySystem, RelativeState) => BatteryField.RelativeStateOfCharge,
        _ => null
    };

    internal static BatteryFeature? FindBattery(HidCaps caps, ReadOnlySpan<ValueCaps> values,
        ReadOnlySpan<BinaryCaps> binary = default)
    {
        if (!Eligible(caps) || values.Length != caps.FeatureValues || binary.Length != caps.FeatureButtons) return null;
        BatteryFeature? found = null;
        foreach (var field in values)
        {
            // The gauge itself is always one scalar. Unrelated ranges can
            // coexist only in a different, explicitly numbered Feature.
            if (field.IsAlias != 0 || field.IsRange > 1 || (field.Report == 0) != (values[0].Report == 0)) return null;
            if (field.IsRange == 1)
            {
                if (field.Report == 0 || field.Page is not (0x08 or 0x09 or 0x0c or >= 0xff00) ||
                    field.Absolute != 1 || (field.Flags & 0x107) != 2 || field.Usage == 0 ||
                    field.Count < 2 || field.LastUsage - field.Usage + 1 != field.Count ||
                    field.LastDataIndex - field.DataIndex + 1 != field.Count) return null;
                continue;
            }
            if (Measure(field) is not { } measure) continue;
            if (found != null || field.Count != 1 || field.Absolute != 1 || (field.Flags & 0x107) != 2 ||
                field.Units != 0 || field.UnitsExponent != 0 || field.HasNull > 1 ||
                caps.Feature < 1 + (field.Bits + 7) / 8) return null;
            found = new(field.Report, field.Collection, field.Bits, field.Minimum, field.Maximum, field.HasNull != 0)
                { Field = measure };
        }
        if (found is not { IsValid: true }) return null;
        if (!DistinctFeatureIndices(caps, found.ReportId, values, binary)) return null;
        // Only a battery value and optional standard state bits may share this report.
        return WithPowerSignals(caps, found, values, binary);
    }

    // Windows assigns one index per usage across the collection's Feature
    // reports, including scalar values, buttons and ranges. A usage value
    // array has a single index. This step only inspects descriptor metadata.
    private static bool DistinctFeatureIndices(HidCaps caps, byte gauge, ReadOnlySpan<ValueCaps> values,
        ReadOnlySpan<BinaryCaps> binary)
    {
        // Eligible limits the total to 32 value descriptors plus 64 indices.
        Span<bool> occupied = stackalloc bool[caps.FeatureIndices];
        occupied.Clear();
        foreach (ref readonly var field in values)
        {
            if (field.IsRange == 1 && field.Report == gauge) return false;
            if (!Reserve(occupied, field.DataIndex, field.IsRange == 1 ? field.LastDataIndex : field.DataIndex))
                return false;
        }
        foreach (ref readonly var field in binary)
        {
            if (field.IsRange == 1 && field.LastDataIndex - field.DataIndex != field.Last - field.First)
                return false;
            if (!Reserve(occupied, field.DataIndex, field.IsRange == 1 ? field.LastDataIndex : field.DataIndex))
                return false;
        }
        return !occupied.Contains(false);

        static bool Reserve(Span<bool> used, int first, int last)
        {
            if (first > last || last >= used.Length) return false;
            for (int i = first; i <= last; i++)
            {
                if (used[i]) return false;
                used[i] = true;
            }
            return true;
        }
    }

    internal static unsafe BatteryFeatureSample BatteryValue(SafeFileHandle handle, BatteryFeature feature, ReadOnlySpan<byte> report)
    {
        if (!feature.IsValid || report.Length < feature.MinimumBytes || report[0] != feature.ReportId)
            throw new DeviceException(Failure.InvalidReport);
        var (page, usage) = feature.Field == BatteryField.RelativeStateOfCharge
            ? (BatterySystem, RelativeState) : (DeviceControls, BatteryStrength);
        if (HidD_GetPreparsedData(handle, out var data) == 0) throw new DeviceException(Failure.Disconnected);
        try
        {
            fixed (byte* bytes = report)
            {
                if (HidP_GetUsageValue(feature.InputOnly ? InputReport : FeatureReport, page, feature.Collection, usage,
                    out uint value, data, bytes, (uint)report.Length) != HidSuccess)
                    throw new DeviceException(Failure.InvalidReport);
                return new(value, feature.InputOnly ? BatterySignals.None : PowerSignals(feature, data, bytes, (uint)report.Length));
            }
        }
        finally { HidD_FreePreparsedData(data); }
    }
}
