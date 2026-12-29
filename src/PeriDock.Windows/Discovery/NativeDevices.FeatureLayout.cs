using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_InitializeReportForID(int type, byte id, nint data, byte* report, uint length);

    // Validate the per-ID fields on the freshly opened handle. Merely seeing
    // a large enough collection or a report with the right ID never suffices.
    internal static unsafe bool HasFeatureLayout(SafeFileHandle handle, FeatureReportLayout required,
        bool soraMinimumFingerprint)
    {
        if (HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            if (HidP_GetCaps(data, out var caps) != HidSuccess ||
                caps is not { Page: >= 0xff00, FeatureButtons: 0, FeatureValues: >= 1 and <= 64 })
                return false;
            ushort count = caps.FeatureValues;
            ValueCaps* fields = stackalloc ValueCaps[count];
            if (HidP_GetValueCaps(FeatureReport, fields, ref count, data) != HidSuccess || count != caps.FeatureValues)
                return false;
            var values = new ReadOnlySpan<ValueCaps>(fields, count);
            if (MatchesFeatureLayout(values, caps.Feature, required)) return true;
            if (!soraMinimumFingerprint || caps is not { Page: 0xffa0, Usage: 1, Input: 0, Output: 0 } ||
                !MatchesSoraDataMinima(values, caps.Feature, required)) return false;
            // Local parser check with the collection's maximum byte length.
            // This only initialises memory, never reads or sends report 04.
            byte* report = stackalloc byte[704];
            return HidP_InitializeReportForID(FeatureReport, required.Id, data, report, 704) == HidSuccess &&
                report[0] == required.Id &&
                HidP_InitializeReportForID(FeatureReport, required.OtherId, data, report, 704) == HidSuccess &&
                report[0] == required.OtherId;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    // HID value caps omit constant padding. For the two attested Sora
    // revisions, Windows lists 16 data bits per ID, not an exact length
    // of three bytes. Reject partial matches, extra reports and aliases.
    internal static bool MatchesSoraDataMinima(ReadOnlySpan<ValueCaps> fields, int maximum, FeatureReportLayout required)
    {
        if (maximum != 704 || required != new FeatureReportLayout(5, 32, 4, 704) || fields.Length is < 2 or > 4)
            return false;
        foreach (ref readonly var field in fields)
            if (field.Report is not (4 or 5) || field.IsAlias != 0 || field.IsRange != 0 ||
                field.Bits is not (8 or 16) || field.Count == 0) return false;
        return HasStatusFields(fields, 4, 3) && HasStatusFields(fields, 5, 3);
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
