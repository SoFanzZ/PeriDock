using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    // Validate the exact per-ID byte counts on the opened handle. Merely seeing
    // a large enough maximum report length never authorizes a short transfer.
    internal static unsafe bool HasFeatureLayout(SafeFileHandle handle, FeatureReportLayout required)
    {
        if (HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            if (HidP_GetCaps(data, out var caps) != HidSuccess ||
                caps is not { Page: >= 0xff00, FeatureButtons: 0, FeatureValues: >= 1 and <= 64 })
                return false;
            ushort count = caps.FeatureValues;
            ValueCaps* fields = stackalloc ValueCaps[count];
            return HidP_GetValueCaps(FeatureReport, fields, ref count, data) == HidSuccess && count == caps.FeatureValues &&
                MatchesFeatureLayout(new ReadOnlySpan<ValueCaps>(fields, count), caps.Feature, required);
        }
        finally { HidD_FreePreparsedData(data); }
    }

    internal static bool MatchesFeatureLayout(ReadOnlySpan<ValueCaps> fields, int maximum, FeatureReportLayout required)
    {
        if (!required.Fits(maximum) || fields.Length is 0 or > 64) return false;
        foreach (ref readonly var field in fields)
            if (field.Report == 0 || field.Report != required.Id && field.Report != required.OtherId ||
                field.IsRange != 0 || field.IsAlias != 0 || field.Bits != 8 || field.Count == 0) return false;
        return HasStatusFields(fields, required.Id, required.Length) &&
            (required.OtherId == 0 || HasStatusFields(fields, required.OtherId, required.OtherLength));
    }
}
