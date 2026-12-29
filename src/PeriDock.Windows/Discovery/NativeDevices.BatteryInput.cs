using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static partial class NativeDevices
{
    private const int InputReport = 0;

    // Never enumerate ordinary mouse, keyboard or vendor input fields. A
    // dedicated top-level collection must consist of just this one scalar.
    private static bool DedicatedBatteryInput(HidCaps caps) =>
        StandardBatteryAdapter.SupportedInputCollection(caps.Page, caps.Usage) &&
        caps is { Input: 2 or 3 or 5, InputButtons: 0, InputValues: 1, InputIndices: 1,
            Output: 0, OutputButtons: 0, OutputValues: 0, OutputIndices: 0,
            Feature: 0, FeatureButtons: 0, FeatureValues: 0, FeatureIndices: 0 };

    private static unsafe BatteryFeature? DescribeBatteryInput(nint data, HidCaps caps)
    {
        if (!DedicatedBatteryInput(caps)) return null;
        ushort count = 1;
        ValueCaps field;
        return HidP_GetValueCaps(InputReport, &field, ref count, data) == HidSuccess && count == 1
            ? FindBatteryInput(caps, field) : null;
    }

    internal static BatteryFeature? FindBatteryInput(HidCaps caps, ValueCaps field)
    {
        if (!DedicatedBatteryInput(caps) || field is not
            { IsAlias: 0, IsRange: 0, Absolute: 1, Flags: 2 or 0x42, Count: 1, DataIndex: 0,
                HasNull: <= 1, Units: 0, UnitsExponent: 0 } || field.Bits != (caps.Input - 1) * 8 ||
            Measure(field) is not { } measure) return null;
        var gauge = new BatteryFeature(field.Report, field.Collection, field.Bits, field.Minimum,
            field.Maximum, field.HasNull == 1) { Field = measure, InputOnly = true };
        return gauge.IsValid ? gauge : null;
    }
}
