namespace PeriDock.Windows.Discovery;

// Merge only properties from an already matched external device. Reject an
// ambiguous level, but an ambiguous charging bit need not hide a valid level.
internal struct BatteryProperties
{
    private int? percent;
    private bool charging, notCharging;

    internal bool Invalid { readonly get; private set; }
    internal bool Conflicting { readonly get; private set; }
    internal readonly int? Percent => Invalid || Conflicting ? null : percent;
    internal readonly bool? Charging => Percent.HasValue && charging != notCharging ? charging : null;

    internal void Add(int? level, int? chargingState)
    {
        if (level == null) return;
        if (level is < 0 or > 100)
        {
            Invalid = true;
            return;
        }
        if (percent != null && level != percent) Conflicting = true;
        percent = level;
        // PKEY_Devices_ChargingState is a byte. 2 is explicitly unknown.
        charging |= chargingState == 1;
        notCharging |= chargingState == 0;
    }
}
