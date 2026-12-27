using System.ComponentModel;
using PeriDock.Application;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.Shell;

// A message-only window exists only for a registered combination. No keyboard hook.
internal sealed class GlanceRegistration(Action show, Func<GlanceShortcut, Action, IDisposable?> acquire) : IDisposable
{
    internal GlanceRegistration(Action show) : this(show, ShortcutWindow.Create) { }
    private IDisposable? lease;
    internal GlanceShortcut Active { get; private set; }
    private bool disposed;

    internal bool TrySelect(GlanceShortcut choice)
    {
        if (disposed || !choice.IsValid) return false;
        if (choice == Active) return true;
        IDisposable? next = null;
        if (choice != GlanceShortcut.Disabled)
        {
            try
            {
                next = acquire(choice, () => { if (!disposed && Active == choice) show(); });
            }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
            {
                return false;
            }
            if (next == null) return false;
        }
        var old = lease;
        lease = next;
        Active = choice;
        old?.Dispose();
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Active = GlanceShortcut.Disabled;
        lease?.Dispose();
        lease = null;
    }

    private sealed class ShortcutWindow(GlanceShortcut shortcut, Action run) : Forms.NativeWindow, IDisposable
    {
        private bool registered;
        internal static ShortcutWindow? Create(GlanceShortcut key, Action action)
        {
            var host = new ShortcutWindow(key, action);
            try
            {
                host.CreateHandle(new Forms.CreateParams { Parent = new IntPtr(-3) });
                host.registered = GlanceKeys.Register(host.Handle, key);
                return host.registered ? host : null;
            }
            finally { if (!host.registered) host.Dispose(); }
        }

        protected override void WndProc(ref Forms.Message message)
        {
            if (registered && GlanceKeys.Matches(message.Msg, message.WParam, message.LParam, shortcut))
            {
                run();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (registered)
            {
                registered = false;
                GlanceKeys.Release(Handle);
            }
            if (Handle != IntPtr.Zero) DestroyHandle();
            GC.SuppressFinalize(this);
        }
    }
}
