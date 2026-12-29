using System.ComponentModel;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.Shell;

// One message-only window, alive only while an eligible receiver is waiting.
// Always preserve the normal window procedure. No keyboard or pointer hook.
internal sealed class ReceiverWakeWindow : Forms.NativeWindow, IReceiverWakeWindow
{
    private readonly Action<ReceiverWakeTarget, uint> post;
    private readonly SourceGate sources = new();
    private IReadOnlyList<ReceiverWakeTarget> targets = [];
    private bool mouse, keyboard, releaseMouse, releaseKeyboard;

    private ReceiverWakeWindow(Action<ReceiverWakeTarget, uint> post) => this.post = post;

    internal static ReceiverWakeWindow? Create(Action<ReceiverWakeTarget, uint> post)
    {
        var window = new ReceiverWakeWindow(post);
        try
        {
            window.CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) });
            return window;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            window.Dispose();
            return null;
        }
    }

    public (bool Mouse, bool Keyboard) Update(IReadOnlyList<ReceiverWakeTarget> next,
        bool needMouse, bool needKeyboard, bool verify)
    {
        targets = next;
        if (Handle == 0) return (false, false);
        Set(DeviceKind.Mouse, needMouse, verify, ref mouse, ref releaseMouse);
        Set(DeviceKind.Keyboard, needKeyboard, verify, ref keyboard, ref releaseKeyboard);
        return (mouse, keyboard);
    }

    private void Set(DeviceKind kind, bool needed, bool verify, ref bool active, ref bool release)
    {
        if (!needed)
        {
            // A failed owner check can be transient. On teardown recheck
            // previously acquired classes and remove only our exact entry.
            if (release) ReceiverActivity.Unregister(Handle, kind);
            release = active = false;
            return;
        }
        if (active && !verify) return;
        active = ReceiverActivity.TryRegister(Handle, kind);
        release |= active;
    }

    protected override void WndProc(ref Forms.Message message)
    {
        try
        {
            if (message.Msg == ReceiverActivity.Message && targets.Count != 0 &&
                ReceiverActivity.TrySource(message.LParam, out var kind, out var source) &&
                (kind == DeviceKind.Mouse ? mouse : keyboard) &&
                sources.ShouldResolve(source, Environment.TickCount64) &&
                ReceiverActivity.TryInterfaceKey(source, kind, out var key))
            {
                for (int i = 0; i < targets.Count; i++)
                    if (targets[i].Matches(kind, key))
                    {
                        post(targets[i], ReceiverActivity.MessageTimestamp());
                        break;
                    }
            }
        }
        finally { base.WndProc(ref message); }
    }

    public void Dispose()
    {
        Update([], false, false, false);
        if (Handle != 0) DestroyHandle();
        GC.SuppressFinalize(this);
    }

    // Do not resolve an unrelated high-rate mouse's name on every message.
    // A second mouse or keyboard gets a separate slot. Never cache a *match*.
    internal sealed class SourceGate
    {
        private readonly (nint Device, long Next)[] slots = new (nint, long)[8];
        private int write;

        internal bool ShouldResolve(nint device, long now)
        {
            if (device == 0) return false;
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Device != device) continue;
                if (now < slots[i].Next) return false;
                slots[i].Next = now + 250;
                return true;
            }
            slots[write] = (device, now + 250);
            write = (write + 1) % slots.Length;
            return true;
        }
    }
}
