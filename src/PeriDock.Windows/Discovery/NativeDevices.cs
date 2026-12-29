using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

// Query-only SetupAPI view. No device file paths leave the Windows assembly.
internal static partial class NativeDevices
{
    internal const uint Present = 2, AllClasses = 4, DeviceInterface = 16;
    internal const int NoMoreItems = 259;
    internal static readonly PropertyKey Container = new(new Guid("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), 2);
    internal static readonly PropertyKey Battery = new(new Guid("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), 2);
    // PKEY_Devices_BatteryLife (System.Devices.BatteryLife), distinct from the Bluetooth property.
    internal static readonly PropertyKey BatteryLife = new(new Guid("49CD1F76-5626-4B17-A4E8-18B4AA1A2213"), 10);
    internal static readonly PropertyKey ChargingState = new(BatteryLife.Type, 11);
    internal static readonly PropertyKey BusName = new(new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"), 4);
    internal static readonly PropertyKey FriendlyName = new(new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct PropertyKey(Guid type, uint id)
    {
        public readonly Guid Type = type;
        public readonly uint Id = id;
    }

    // SP_DEVINFO_DATA and SP_DEVICE_INTERFACE_DATA have identical native layouts.
    [StructLayout(LayoutKind.Sequential)]
    internal struct DeviceData
    {
        public uint Size;
        public Guid ClassGuid;
        public uint Value;
        public nuint Reserved;
        public static DeviceData New() => new() { Size = (uint)Marshal.SizeOf<DeviceData>() };
    }

    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct HidCaps
    {
        public ushort Usage;
        public ushort Page;
        public ushort Input;
        public ushort Output;
        public ushort Feature;
        private fixed ushort reserved[17 + 1];
        public ushort InputButtons;
        public ushort InputValues;
        public ushort InputIndices;
        public ushort OutputButtons;
        public ushort OutputValues;
        public ushort OutputIndices;
        public ushort FeatureButtons;
        public ushort FeatureValues;
        public ushort FeatureIndices;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Attributes
    {
        public int Size;
        public ushort Vid;
        public ushort Pid;
        public ushort Revision;
    }

    internal sealed class DeviceSet : SafeHandleZeroOrMinusOneIsInvalid
    {
        public DeviceSet() : base(true) { }
        protected override bool ReleaseHandle() => SetupDiDestroyDeviceInfoList(handle) != 0;
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial DeviceSet GetInterfaces(in Guid id, string? enumerator, nint window, uint flags);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetClassDevsW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial DeviceSet GetNodes(nint id, string? enumerator, nint window, uint flags);

    [LibraryImport("setupapi.dll")]
    private static partial int SetupDiDestroyDeviceInfoList(nint set);

    [LibraryImport("setupapi.dll")]
    private static partial DeviceSet SetupDiCreateDeviceInfoList(nint deviceClass, nint window);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiOpenDeviceInterfaceW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int OpenInterface(DeviceSet set, string path, uint flags, ref DeviceData data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiEnumDeviceInfo(DeviceSet set, uint index, ref DeviceData data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    internal static partial int SetupDiEnumDeviceInterfaces(DeviceSet set, nint filter, in Guid id, uint index, ref DeviceData data);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInterfaceDetailW", SetLastError = true)]
    internal static unsafe partial int Detail(DeviceSet set, ref DeviceData iface, byte* detail, uint size, out uint needed, ref DeviceData device);

    internal static unsafe string? InterfacePath(DeviceSet set, DeviceData data, out DeviceData device)
    {
        device = DeviceData.New();
        const int capacity = 8192;
        byte* buffer = stackalloc byte[capacity];
        *(int*)buffer = IntPtr.Size == 8 ? 8 : 6;
        if (Detail(set, ref data, buffer, capacity, out var needed, ref device) == 0 ||
            needed is < 8 or > capacity || (needed & 1) != 0) return null;
        return new string((char*)(buffer + 4), 0, ((int)needed - 4) / 2).TrimEnd('\0');
    }

    // Recheck a missing or generic HID product against the enumerated bus identity.
    // Query this interface's live devnode without a second global enumeration.
    internal static (string? Name, string? Container) CurrentBusProduct(string path)
    {
        const uint active = 1, removed = 4;
        using var set = SetupDiCreateDeviceInfoList(0, 0);
        var data = DeviceData.New();
        if (set.IsInvalid || OpenInterface(set, path, 0, ref data) == 0 || (data.Value & (active | removed)) != active ||
            !string.Equals(InterfacePath(set, data, out var device), path, StringComparison.OrdinalIgnoreCase))
            return default;
        return (Name(set, device, BusName), DeviceNames.ContainerHint(ContainerId(set, device)));
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDeviceInstanceIdW", SetLastError = true)]
    internal static unsafe partial int InstanceId(DeviceSet set, ref DeviceData device, char* buffer, uint size, out uint needed);

    [LibraryImport("setupapi.dll", EntryPoint = "SetupDiGetDevicePropertyW", SetLastError = true)]
    internal static unsafe partial int Property(DeviceSet set, ref DeviceData device, in PropertyKey key, out uint type,
        byte* buffer, uint size, out uint needed, uint flags);

    [LibraryImport("hid.dll")]
    internal static partial void HidD_GetHidGuid(out Guid guid);

    [LibraryImport("hid.dll", SetLastError = true)]
    internal static partial byte HidD_GetAttributes(SafeFileHandle handle, ref Attributes attributes);

    [LibraryImport("hid.dll", SetLastError = true)]
    internal static unsafe partial byte HidD_GetProductString(SafeFileHandle handle, char* buffer, int size);

    [LibraryImport("hid.dll", SetLastError = true)]
    private static partial byte HidD_GetPreparsedData(SafeFileHandle handle, out nint data);

    [LibraryImport("hid.dll")]
    private static partial byte HidD_FreePreparsedData(nint data);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetCaps(nint data, out HidCaps caps);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    internal static partial SafeFileHandle Open(string path, uint access, uint share, nint security, uint creation, uint flags, nint template);

    internal static bool TryCaps(SafeFileHandle handle, out HidCaps caps, out BatteryFeature? battery,
        byte? expectedStatusReport = null, StatusReportPair? reports = null, HidReportIds? expectedDirectional = null,
        bool hidPlus = false, HidReportIds? expectedShared = null)
    {
        if (expectedShared is { } shared && (expectedDirectional != null ||
            reports != new StatusReportPair(shared.Output, shared.Input) ||
            expectedStatusReport != (shared.Input == shared.Output ? shared.Input : (byte?)null)))
            throw new DeviceException(Failure.Unsupported);
        if (!TryCaps(handle, out caps, out battery, out _, out var actual, out _, false, expectedDirectional.HasValue,
            expectedStatusReport, reports, hidPlus, expectedShared: expectedShared)) return false;
        if (expectedDirectional is { } expected && (actual != expected ||
            reports != new StatusReportPair(expected.Output, expected.Input)))
            throw new DeviceException(Failure.Unsupported);
        return true;
    }

    internal static bool TryCaps(SafeFileHandle handle, out HidCaps caps, out BatteryFeature? battery,
        out byte? dedicatedReport, out HidReportIds? directional, out HidReportIds? sharedReports,
        bool inspectReports, bool inspectDirectional, byte? expectedStatusReport = null,
        StatusReportPair? reports = null, bool hidPlus = false, Attributes? identity = null,
        HidReportIds? expectedShared = null)
    {
        caps = default;
        battery = null;
        dedicatedReport = null;
        directional = null;
        sharedReports = null;
        if (HidD_GetPreparsedData(handle, out var data) == 0) return false;
        try
        {
            if (HidP_GetCaps(data, out caps) != HidSuccess) return false;
            if (expectedShared is { } checkedPair)
            {
                if (!HasSharedPair(data, caps, checkedPair)) throw new DeviceException(Failure.Unsupported);
                sharedReports = checkedPair;
            }
            else if (inspectDirectional)
            {
                directional = DirectionalReports(data, caps);
                if (inspectReports && directional == null && caps is
                    { Page: 0xffa0, Usage: 2, Input: 128, Output: 128 } && identity is { Vid: 0x363c })
                    dedicatedReport = DedicatedReport(data, caps, false);
            }
            else if (inspectReports || expectedStatusReport.HasValue)
                dedicatedReport = DedicatedReport(data, caps, hidPlus);
            if (inspectReports && identity is { } attrs && dedicatedReport == null && directional == null &&
                SharedBattery.ExpectedPair(attrs.Vid, attrs.Pid, caps.Page, caps.Usage, caps.Input,
                    caps.Output, caps.Feature) is { } pairToInspect && HasSharedPair(data, caps, pairToInspect))
                sharedReports = pairToInspect;
            if (expectedShared == null && expectedStatusReport is byte report && dedicatedReport != report)
                throw new DeviceException(Failure.Unsupported);
            if (expectedShared == null && !inspectDirectional && reports is { } pair && (!MayHaveStatusReports(caps) ||
                !HasStatusReport(data, 0, caps.InputValues, pair.Input, caps.Input) ||
                !HasStatusReport(data, 1, caps.OutputValues, pair.Output, caps.Output)))
                throw new DeviceException(Failure.Unsupported);
            battery = DescribeFeature(data, caps);
            return true;
        }
        finally { HidD_FreePreparsedData(data); }
    }

    internal static unsafe string? DeviceId(DeviceSet set, DeviceData device)
    {
        char* buffer = stackalloc char[512];
        return InstanceId(set, ref device, buffer, 512, out var needed) != 0 && needed is > 1 and <= 512
            ? new string(buffer, 0, (int)needed - 1) : null;
    }

    internal static unsafe string? Name(DeviceSet set, DeviceData device, PropertyKey key)
    {
        char* buffer = stackalloc char[512];
        return Property(set, ref device, key, out var type, (byte*)buffer, 1024, out var size, 0) != 0
            && type == 18 && size is > 2 and <= 1024 ? new string(buffer, 0, (int)size / 2 - 1) : null;
    }

    internal static unsafe Guid? ContainerId(DeviceSet set, DeviceData device)
    {
        Guid value;
        return Property(set, ref device, Container, out var type, (byte*)&value, 16, out var size, 0) != 0
            && type == 13 && size == 16 && DeviceNames.ValidContainer(value)
            ? value : null;
    }

    internal static int? Level(DeviceSet set, DeviceData device) =>
        ByteProperty(set, device, Battery) is int percent and <= 100 ? percent : null;

    internal static unsafe int? ByteProperty(DeviceSet set, DeviceData device, PropertyKey key)
    {
        byte level;
        return Property(set, ref device, key, out var type, &level, 1, out var size, 0) != 0
            && type == 3 && size == 1 ? level : null;
    }

    internal static unsafe string? Product(SafeFileHandle handle)
    {
        char* name = stackalloc char[128];
        new Span<char>(name, 128).Clear();
        return HidD_GetProductString(handle, name, 252) != 0 ? new string(name).Trim() : null;
    }
}
