using System.ComponentModel;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.Shell;

// One message-only window, alive only while an eligible receiver is waiting.
// Always preserve the normal window procedure. No keyboard or pointer hook.
internal sealed class ReceiverWakeWindow : Forms.NativeWindow, IDisposable
{
    private readonly Action<ReceiverWakeTarget, uint> post;
    private readonly SourceGate sources = new();
    private IReadOnlyList<ReceiverWakeTarget> targets = [];
    private bool mouse, keyboard;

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

    internal void Update(IReadOnlyList<ReceiverWakeTarget> next)
    {
        targets = next;
        Set(DeviceKind.Mouse, next.Any(t => t.Kind == DeviceKind.Mouse), ref mouse);
        Set(DeviceKind.Keyboard, next.Any(t => t.Kind == DeviceKind.Keyboard), ref keyboard);
    }

    private void Set(DeviceKind kind, bool needed, ref bool active)
    {
        if (active == needed) return;
        if (!needed) ReceiverActivity.Unregister(Handle, kind);
        active = needed && ReceiverActivity.TryRegister(Handle, kind);
    }

    protected override void WndProc(ref Forms.Message message)
    {
        try
        {
            if (message.Msg == ReceiverActivity.Message && targets.Count != 0 &&
                ReceiverActivity.TrySource(message.LParam, out var kind, out var source) &&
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
        Update([]);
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
