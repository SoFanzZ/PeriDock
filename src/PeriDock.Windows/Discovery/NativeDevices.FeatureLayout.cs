using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    [LibraryImport("hid.dll")]
    private static unsafe partial int HidP_InitializeReportForID(int type, byte id, nint data, byte* report, uint length);

    // The parser initialises local memory only. Both IDs must exist on the
    // same freshly opened receiver, even if other reports are much longer.
    internal static unsafe bool HasQuantumReports(SafeFileHandle handle, int length)
    {
        if (length is < 2 or > 256 || HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            byte* report = stackalloc byte[length];
            return HidP_InitializeReportForID(FeatureReport, QuantumLegacy.Link, data, report, (uint)length) == HidSuccess &&
                report[0] == QuantumLegacy.Link &&
                HidP_InitializeReportForID(FeatureReport, QuantumLegacy.Level, data, report, (uint)length) == HidSuccess &&
                report[0] == QuantumLegacy.Level;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    // Read only the Feature descriptor. The mouse input collection is owned
    // by Windows. No input data, GET or SET is needed to validate this layout.
    internal static bool HasRazerFeature(SafeFileHandle handle, HidCaps caps, ushort pid, int mi, byte? pointer)
    {
        if (FixedMouseFeature(caps, pid, mi, pointer)) return true;
        if (caps is not { Feature: 91, Output: 0, FeatureButtons: 0, FeatureValues: >= 1 and <= 64 } ||
            caps is not ({ Page: 1, Usage: 2, Input: > 0 } or { Page: 12, Usage: 1, Input: 0 }) ||
            HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try { return ReadReportId(data, FeatureReport, caps.FeatureValues, caps.Feature) == 0; }
        finally { HidD_FreePreparsedData(data); }
    }

    // Constant 90-byte arrays can have no reported value or button caps on
    // Windows. Permit only trace-backed MI00 layouts with unnumbered mouse
    // fields. A parser failure, numbered feature or padding alone cannot pass.
    internal static bool FixedMouseFeature(HidCaps caps, ushort pid, int mi, byte? pointer) =>
        mi == 0 && pointer == 0 && caps is { Page: 1, Usage: 2, Output: 0, Feature: 91,
            FeatureButtons: 0, FeatureValues: 0, FeatureIndices: 0, InputValues: >= 1 and <= 64,
            InputButtons: >= 1 and <= 64 } && caps.Input switch
        {
            14 => pid == 0x007a,
            9 => pid is 0x007a or 0x007b or 0x007c or 0x007d or 0x0083 or 0x0088 or 0x008f or 0x009a or
                0x009c or 0x009f or 0x00a5 or 0x00a6 or 0x00a7 or 0x00a8 or 0x00aa or 0x00ab or
                0x00b0 or 0x00b4 or 0x00b6 or 0x00b7 or 0x00b8 or 0x00b9 or 0x00be or 0x00bf or 0x00c0 or 0x00c1 or
                0x00c2 or 0x00c3 or 0x00c4 or 0x00c5 or 0x00c7 or 0x00c8 or 0x00cc or 0x00d1 or 0x00d4 or
                0x00d6 or 0x00d7 or 0x00db or 0x00de or 0x00df,
            _ => false
        };

    internal static unsafe byte? PointerReportId(SafeFileHandle handle, HidCaps caps)
    {
        if (caps is not { Page: 1, Usage: 2, Input: > 0, Output: 0, InputButtons: >= 1 and <= 64,
                InputValues: >= 1 and <= 64 } || HidD_GetPreparsedData(handle, out var data) == 0) return null;
        try
        {
            ushort buttons = caps.InputButtons;
            BinaryCaps* entries = stackalloc BinaryCaps[buttons];
            if (ReadReportId(data, 0, caps.InputValues, 0) is not byte id ||
                HidP_GetButtonCaps(0, entries, ref buttons, data) != HidSuccess ||
                buttons != caps.InputButtons) return null;
            for (int i = 0; i < buttons; i++)
                if (entries[i].IsAlias != 0 || entries[i].Report != id) return null;
            return id;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    // Validate the per-ID fields on the freshly opened handle. Merely seeing
    // a large enough collection or a report with the right ID never suffices.
    internal static unsafe bool HasFeatureLayout(SafeFileHandle handle, FeatureReportLayout required,
        bool soraMinimumFingerprint, HidProtocol? protocol = null)
    {
        if (HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            if (HidP_GetCaps(data, out var caps) != HidSuccess ||
                caps is not { FeatureButtons: 0, FeatureValues: >= 1 and <= 64 } ||
                caps.Page < 0xff00 && protocol != HidProtocol.Telink)
                return false;
            ushort count = caps.FeatureValues;
            ValueCaps* fields = stackalloc ValueCaps[count];
            if (HidP_GetValueCaps(FeatureReport, fields, ref count, data) != HidSuccess || count != caps.FeatureValues)
                return false;
            var values = new ReadOnlySpan<ValueCaps>(fields, count);
            if (protocol == HidProtocol.Telink) return TelinkFields(values, caps, required);
            if (MatchesFeatureLayout(values, caps.Feature, required) ||
                HasNumberedStatus(values, caps.Feature, required, protocol)) return true;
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

    internal static bool TelinkFields(ReadOnlySpan<ValueCaps> fields, HidCaps caps, FeatureReportLayout required)
    {
        if (caps is not { Page: 0x008c, Usage: 1, Feature: 1001, Input: 33, Output: 33 } ||
            required != new FeatureReportLayout(0x51, 21) || !HasStatusFields(fields, 0x51, 21)) return false;
        foreach (ref readonly var field in fields)
            if (field.Report == 0 || field.IsAlias != 0 ||
                field.Report == 0x51 && (field.Bits != 8 || field.IsRange != 0 || (field.Flags & 1) != 0)) return false;
        return true;
    }

    // Some mice expose additional, separately numbered features. Require the
    // entire selected report to be a vendor byte array. No access to its peers.
    internal static bool HasNumberedStatus(ReadOnlySpan<ValueCaps> fields, int maximum, FeatureReportLayout required,
        HidProtocol? protocol)
    {
        if (!required.Fits(maximum) || required.OtherId != 0 || (protocol, required.Id, maximum) is not
            ((HidProtocol.BeiYing, 3, 64) or (HidProtocol.Eweadn09, 9, 520) or (HidProtocol.DeluxInfo, 12, 33) or
             (HidProtocol.VaxeePower, 0x0e, 64) or (HidProtocol.QuantumUsb or HidProtocol.QuantumRadio, 0x88, 64)))
            return false;
        bool other = false;
        foreach (ref readonly var field in fields)
        {
            if (field.Report == 0 || field.Page < 0xff00 || field.IsAlias != 0) return false;
            if (field.Report != required.Id) { other = true; continue; }
            if (field.Bits != 8 || field.IsRange != 0 || (field.Flags & 1) != 0) return false;
        }
        return other && HasStatusFields(fields, required.Id, maximum);
    }

    internal static bool MatchesFeatureLayout(ReadOnlySpan<ValueCaps> fields, int maximum, FeatureReportLayout required)
    {
        if (!required.Fits(maximum) || fields.Length is 0 or > 64) return false;
        foreach (ref readonly var field in fields)
            if (field.Report != required.Id && (required.OtherId == 0 || field.Report != required.OtherId) ||
                field.IsRange != 0 || field.IsAlias != 0 || field.Bits != 8 || field.Count == 0) return false;
        return HasStatusFields(fields, required.Id, required.Length) &&
            (required.OtherId == 0 || HasStatusFields(fields, required.OtherId, required.OtherLength));
    }
}
