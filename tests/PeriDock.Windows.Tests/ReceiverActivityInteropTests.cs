using System.Runtime.InteropServices;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class ReceiverActivityInteropTests
{
    private const string Id = @"\\?\HID#VID_1234&PID_ABCD&MI_01&Col02#7&331bba3&0&0001#";
    private const string Hid = "{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Mouse = "{378DE44C-56EF-11D1-BC8C-00A0C91405DD}";
    private const string Keyboard = "{884b96c3-56ef-11d1-bc8c-00a0c91405dd}";

    [Theory]
    [InlineData(DeviceKind.Mouse, Mouse)]
    [InlineData(DeviceKind.Mouse, Hid)]
    [InlineData(DeviceKind.Keyboard, Keyboard)]
    [InlineData(DeviceKind.Keyboard, Hid)]
    [InlineData(DeviceKind.Keyboard, Hid + @"\KBD")]
    [InlineData(DeviceKind.Mouse, Hid + @"\MOUSE")]
    public void MatchesFullHidInventoryKey(DeviceKind kind, string suffix)
    {
        string expected = DeviceNames.Key(Id + Hid);
        Assert.True(ReceiverActivity.TryKey(Id + suffix, kind, out string key));
        Assert.Equal(expected, key);
        Assert.True(ReceiverActivity.TryKey(@"\??\" + Id[4..].ToLowerInvariant() + suffix, kind, out string nt));
        Assert.Equal(expected, nt);
    }

    [Fact]
    public void KeyboardClassReferenceIsOnlyAnAliasForTheSameCollection()
    {
        string hid = Id + Hid;
        Assert.True(ReceiverActivity.TryKey(Id + Keyboard, DeviceKind.Keyboard, out var key));
        Assert.Equal(key, DeviceNames.InputSourceAlias(hid + @"\KBD", 1, 6));
        Assert.Equal(key, DeviceNames.InputSourceAlias(hid + @"\kbd", 1, 6));
        Assert.Null(DeviceNames.InputSourceAlias(hid + @"\KBD", 1, 2));
        Assert.Null(DeviceNames.InputSourceAlias(hid + @"\KBD", 0xff00, 6));
        Assert.Null(DeviceNames.InputSourceAlias(hid + @"\KBD2", 1, 6));
        Assert.Null(DeviceNames.InputSourceAlias(hid, 1, 6));
        Assert.False(ReceiverActivity.TryKey(hid + @"\KBD", DeviceKind.Mouse, out _));
        Assert.False(ReceiverActivity.TryKey(hid + @"\MOUSE", DeviceKind.Keyboard, out _));
    }

    [Theory]
    [InlineData("MI_01", "MI_00")]
    [InlineData("Col02", "Col01")]
    [InlineData("331bba3", "331bba4")]
    [InlineData("0001", "0002")]
    public void OtherInterfacesAndInstancesAreDistinct(string original, string replacement)
    {
        string id = Id.Replace(original, replacement, StringComparison.Ordinal);
        Assert.True(ReceiverActivity.TryKey(id + Mouse, DeviceKind.Mouse, out var key));
        Assert.Equal(DeviceNames.Key(id + Hid), key);
        Assert.NotEqual(DeviceNames.Key(Id + Hid), key);
    }

    [Theory]
    [InlineData(DeviceKind.Mouse, Id + Keyboard)]
    [InlineData(DeviceKind.Keyboard, Id + Mouse)]
    [InlineData(DeviceKind.Gamepad, Id + Hid)]
    [InlineData(DeviceKind.Other, Id + Mouse)]
    [InlineData(DeviceKind.Keyboard, Id + "{00000000-0000-0000-0000-000000000000}")]
    [InlineData(DeviceKind.Mouse, Id + Mouse + "#extra")]
    [InlineData(DeviceKind.Mouse, Id + "extra#" + Mouse)]
    [InlineData(DeviceKind.Mouse, Id + Mouse + "\0")]
    [InlineData(DeviceKind.Mouse, @"\\?\USB#VID_1234&PID_ABCD#1#" + Hid)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_ABCD##" + Mouse)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_ABCD#../x#" + Mouse)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_ABCD#1\0#" + Mouse)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_ABCD#1" + "\0#" + Mouse)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_123G#1#" + Hid)]
    [InlineData(DeviceKind.Mouse, @"\\?\HID#VID_1234&PID_ABCD#" + Hid)]
    [InlineData(DeviceKind.Mouse, "")]
    public void RejectsPartialUnknownAndMismatchedInterfaces(DeviceKind kind, string path)
    {
        Assert.False(ReceiverActivity.TryKey(path, kind, out var key));
        Assert.Empty(key);
    }

    [Fact]
    public void AcceptsSimpleIdsAndBoundsLongInput()
    {
        const string first = @"\\?\HID#VID_1234&PID_ABCD#";
        Assert.True(ReceiverActivity.TryKey(first + "1#" + Keyboard, DeviceKind.Keyboard, out var key));
        Assert.Equal(DeviceNames.Key(first + "1#" + Hid), key);
        Assert.False(ReceiverActivity.TryKey(first + new string('A', 1024) + "#" + Hid, DeviceKind.Mouse, out _));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public void HealthReviewNeverWritesOverAnOwnerOrRefreshesOurValidRegistration(ushort usage)
    {
        var ours = new ReceiverActivity.Registration { Page = 1, Usage = usage, Flags = 0x100, Target = 99 };
        Assert.Equal(ReceiverActivity.RegistrationAction.AlreadyOwned, ReceiverActivity.PlanRegistration([ours], usage, 99, false));
        Assert.Equal(ReceiverActivity.RegistrationAction.Change, ReceiverActivity.PlanRegistration([ours], usage, 99, true));
        Assert.Equal(ReceiverActivity.RegistrationAction.Change, ReceiverActivity.PlanRegistration([], usage, 99, false));
        foreach (var other in new[] { ours with { Target = 100 }, ours with { Flags = 0 }, ours with { Usage = 0 } })
        foreach (bool remove in new[] { true, false })
        {
            Assert.Equal(ReceiverActivity.RegistrationAction.Unavailable, ReceiverActivity.PlanRegistration([other], usage, 99, remove));
            Assert.Equal(ReceiverActivity.RegistrationAction.Unavailable, ReceiverActivity.PlanRegistration([ours, other], usage, 99, remove));
        }
    }

    [Theory]
    [InlineData(2, 6)]
    [InlineData(6, 2)]
    public void DoesNotReplaceAnotherRegistrationOrRemoveAnotherOwner(ushort usage, ushort other)
    {
        var ours = new ReceiverActivity.Registration { Page = 1, Usage = usage, Flags = 0x100, Target = 99 };
        Assert.True(ReceiverActivity.CanChange([], usage, 99, false));
        Assert.False(ReceiverActivity.CanChange([], usage, 99, true));
        Assert.True(ReceiverActivity.CanChange([ours], other, 99, false));
        Assert.False(ReceiverActivity.CanChange([ours], usage, 99, false));
        Assert.False(ReceiverActivity.CanChange([ours], usage, 100, false));
        Assert.True(ReceiverActivity.CanChange([ours], usage, 99, true));
        Assert.False(ReceiverActivity.CanChange([ours], usage, 100, true));
        Assert.False(ReceiverActivity.CanChange([ours with { Flags = 0 }], usage, 99, true));
        Assert.False(ReceiverActivity.CanChange([ours with { Target = 0 }], usage, 99, false));
        Assert.False(ReceiverActivity.CanChange([ours with { Usage = 0 }], usage, 99, false));
        Assert.False(ReceiverActivity.CanChange([ours, ours with { Target = 100 }], usage, 99, true));
    }

    [Theory]
    [InlineData(0u, DeviceKind.Mouse)]
    [InlineData(1u, DeviceKind.Keyboard)]
    public void UsesOnlyAnIntactMouseOrKeyboardHeader(uint type, DeviceKind expected)
    {
        uint bytes = (uint)Marshal.SizeOf<ReceiverActivity.Header>();
        Assert.Equal(8 + IntPtr.Size * 2, (int)bytes);
        var header = new ReceiverActivity.Header { Type = type, Device = 123, Size = bytes + 24 };
        Assert.True(ReceiverActivity.TryDecodeSource(header, bytes, out var kind, out var device));
        Assert.Equal(expected, kind);
        Assert.Equal(123, device);
        Assert.False(ReceiverActivity.TryDecodeSource(header, uint.MaxValue, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header, bytes - 1, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header, bytes + 1, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header with { Size = bytes - 1 }, bytes, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header with { Device = 0 }, bytes, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header with { Device = -1 }, bytes, out _, out _));
        Assert.False(ReceiverActivity.TryDecodeSource(header with { Type = 2 }, bytes, out kind, out device));
        Assert.Equal(DeviceKind.Other, kind);
        Assert.Equal(0, device);
    }

    [Fact]
    public void UnsupportedSourcesReturnBeforeNativeCalls()
    {
        Assert.False(ReceiverActivity.TryRegister(0, DeviceKind.Mouse));
        Assert.False(ReceiverActivity.TryRegister(1, DeviceKind.Gamepad));
        Assert.False(ReceiverActivity.TrySource(0, out var kind, out var device));
        Assert.Equal(DeviceKind.Other, kind);
        Assert.Equal(0, device);
        Assert.False(ReceiverActivity.TryInterfaceKey(0, DeviceKind.Keyboard, out var key));
        Assert.Empty(key);
        Assert.False(ReceiverActivity.TryInterfaceKey(1, DeviceKind.Headset, out _));
    }
}
