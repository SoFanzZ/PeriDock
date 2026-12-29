using System.Runtime.InteropServices;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Shell;

// A hint about an interface in the current inventory. It cannot establish link or battery state.
public static partial class ReceiverActivity
{
    public const int Message = 0x00FF; // WM_INPUT
    private const uint HeaderOnly = 0x10000005; // RID_HEADER
    private const uint DeviceName = 0x20000007; // RIDI_DEVICENAME
    private const uint InputSink = 0x100;
    private const uint Remove = 1;
    private const ushort DesktopPage = 1;
    private const int MaxName = 1024;
    private const string Hid = "{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Mouse = "{378de44c-56ef-11d1-bc8c-00a0c91405dd}";
    private const string Keyboard = "{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";
    private static readonly Lock Gate = new();

    // Message timestamps and GetTickCount use the same wrapping Windows clock.
    [LibraryImport("user32.dll")]
    private static partial uint GetMessageTime();
    public static uint MessageTimestamp() => GetMessageTime();

    [LibraryImport("kernel32.dll")]
    private static partial uint GetTickCount();

    public static uint QueueAge(uint messageTime) => unchecked(GetTickCount() - messageTime);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Registration
    {
        public ushort Page;
        public ushort Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Header
    {
        public uint Type;
        public uint Size;
        public nint Device;
        public nuint Parameters;
    }

    [LibraryImport("user32.dll")]
    private static unsafe partial uint GetRegisteredRawInputDevices(Registration* devices, ref uint count, uint size);

    [LibraryImport("user32.dll")]
    private static unsafe partial int RegisterRawInputDevices(Registration* devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint message, uint command, out Header header, ref uint bytes, uint headerSize);

    [LibraryImport("user32.dll")]
    private static unsafe partial uint GetRawInputDeviceInfoW(nint device, uint command, char* name, ref uint characters);

    public static bool TryRegister(nint window, DeviceKind kind) => ChangeRegistration(window, kind, remove: false);

    public static void Unregister(nint window, DeviceKind kind) => ChangeRegistration(window, kind, remove: true);

    // Inspect ownership at the end of an observation. Re-registering here
    // would incorrectly treat a gap in delivery as a quiet pointer.
    public static bool OwnsMouse(nint window) => ChangeRegistration(window, DeviceKind.Mouse, remove: false, inspect: true);

    private static unsafe bool ChangeRegistration(nint window, DeviceKind kind, bool remove, bool inspect = false)
    {
        ushort usage = kind switch { DeviceKind.Mouse => 2, DeviceKind.Keyboard => 6, _ => 0 };
        if (window is 0 or -1 || usage == 0) return false;
        lock (Gate)
        {
            // One registration per class in this process. Fail closed if we cannot inspect every owner.
            const int limit = 64;
            uint count = limit;
            uint size = (uint)sizeof(Registration);
            Registration* current = stackalloc Registration[limit];
            uint found = GetRegisteredRawInputDevices(current, ref count, size);
            if (found > limit) return false;
            var action = PlanRegistration(new(current, (int)found), usage, window, remove);
            if (inspect || action != RegistrationAction.Change) return action == RegistrationAction.AlreadyOwned;
            var registration = new Registration
            {
                Page = DesktopPage, Usage = usage, Flags = remove ? Remove : InputSink, Target = remove ? 0 : window
            };
            return RegisterRawInputDevices(&registration, 1, size) != 0;
        }
    }

    internal enum RegistrationAction { Unavailable, AlreadyOwned, Change }

    internal static RegistrationAction PlanRegistration(ReadOnlySpan<Registration> current, ushort usage,
        nint window, bool remove)
    {
        // An exact match on a periodic check needs no API write. A changed
        // target or flags means the class now belongs to another component.
        if (CanChange(current, usage, window, remove: true))
            return remove ? RegistrationAction.Change : RegistrationAction.AlreadyOwned;
        return !remove && CanChange(current, usage, window, remove: false)
            ? RegistrationAction.Change : RegistrationAction.Unavailable;
    }

    internal static bool CanChange(ReadOnlySpan<Registration> current, ushort usage, nint window, bool remove)
    {
        bool ours = false;
        foreach (var entry in current)
        {
            if (entry.Page != DesktopPage) continue;
            if (entry.Usage == 0) return false; // A page-wide registration may also cover this class.
            if (entry.Usage != usage) continue;
            if (!remove || ours || entry.Target != window || entry.Flags != InputSink) return false;
            ours = true;
        }
        return remove == ours;
    }

    public static unsafe bool TrySource(nint messageData, out DeviceKind kind, out nint device)
    {
        Header header = default;
        uint bytes = (uint)sizeof(Header);
        // The buffer and the command are fixed to RAWINPUTHEADER. Never request the report payload.
        uint copied = messageData is 0 or -1 ? 0 :
            GetRawInputData(messageData, HeaderOnly, out header, ref bytes, (uint)sizeof(Header));
        return TryDecodeSource(in header, copied, out kind, out device);
    }

    internal static unsafe bool TryDecodeSource(in Header header, uint copied, out DeviceKind kind, out nint device)
    {
        kind = DeviceKind.Other;
        device = 0;
        if (copied != sizeof(Header) || header.Size < sizeof(Header) || header.Device is 0 or -1) return false;
        kind = header.Type switch { 0 => DeviceKind.Mouse, 1 => DeviceKind.Keyboard, _ => DeviceKind.Other };
        if (kind == DeviceKind.Other) return false;
        device = header.Device;
        return true;
    }

    public static unsafe bool TryInterfaceKey(nint device, DeviceKind kind, out string key)
    {
        key = string.Empty;
        if (device is 0 or -1 || kind is not (DeviceKind.Mouse or DeviceKind.Keyboard)) return false;
        char* name = stackalloc char[MaxName];
        var buffer = new Span<char>(name, MaxName);
        buffer.Clear();
        uint capacity = MaxName;
        uint written = GetRawInputDeviceInfoW(device, DeviceName, name, ref capacity);
        if (written is 0 or uint.MaxValue) return false;
        // RIDI_DEVICENAME supplies a terminated Unicode name. Do not interpret
        // the result as a character count or read beyond the supplied buffer.
        int end = buffer.IndexOf('\0');
        return end > 0 && TryKey(buffer[..end], kind, out key);
    }

    // Replace only the interface class. Matching VID/PID alone could wake a different receiver.
    internal static bool TryKey(ReadOnlySpan<char> path, DeviceKind kind, out string key)
    {
        key = string.Empty;
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        const string prefix = @"\\?\HID#";
        string? deviceClass = kind switch { DeviceKind.Mouse => Mouse, DeviceKind.Keyboard => Keyboard, _ => null };
        var reference = kind == DeviceKind.Keyboard ? @"\KBD" : @"\MOUSE";
        if (path.EndsWith(reference, ignoreCase)) path = path[..^reference.Length];
        if (deviceClass is null || path.Length >= MaxName ||
            !(path.StartsWith(prefix, ignoreCase) || path.StartsWith(@"\??\HID#", ignoreCase)) ||
            path.Length <= prefix.Length + Hid.Length + 1 || path[^(Hid.Length + 1)] != '#') return false;
        var suffix = path[^Hid.Length..];
        if (!suffix.Equals(Hid, ignoreCase) && !suffix.Equals(deviceClass, ignoreCase)) return false;

        var identity = path[prefix.Length..^(Hid.Length + 1)];
        int split = identity.IndexOf('#');
        if (split < 17 || split == identity.Length - 1 || !identity.StartsWith("VID_", ignoreCase) ||
            !identity.Slice(8, 5).Equals("&PID_", ignoreCase) || split > 17 && identity[17] != '&') return false;
        foreach (char c in identity.Slice(4, 4))
            if (!char.IsAsciiHexDigit(c)) return false;
        foreach (char c in identity.Slice(13, 4))
            if (!char.IsAsciiHexDigit(c)) return false;
        for (int i = 17; i < identity.Length; i++)
            if (i != split && !char.IsAsciiLetterOrDigit(identity[i]) && identity[i] is not ('&' or '_' or '-')) return false;

        key = DeviceNames.Key($"{prefix}{identity}#{Hid}");
        return true;
    }
}
