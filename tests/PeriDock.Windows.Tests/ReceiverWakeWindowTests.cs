using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class ReceiverWakeWindowTests
{
    private static readonly ReceiverWakeTarget Mouse = new(DeviceKind.Mouse, "mouse", 1);
    private static readonly ReceiverWakeTarget Keyboard = new(DeviceKind.Keyboard, "keyboard", 2);

    private sealed class FakeWindow(Action<ReceiverWakeTarget, uint> post) : IReceiverWakeWindow
    {
        public bool Disposed, FailMouse, FailKeyboard;
        public int MouseAttempts, KeyboardAttempts, Reviews;
        public void Send(ReceiverWakeTarget target) => post(target, 42);
        public IReadOnlyCollection<ReceiverWakeTarget> QuietPointers(long now) => [];
        public (bool Mouse, bool Keyboard) Update(IReadOnlyList<ReceiverWakeTarget> next, bool needMouse, bool needKeyboard, bool verify)
        {
            Assert.False(Disposed);
            if (verify) Reviews++;
            if (needMouse) MouseAttempts++;
            if (needKeyboard) KeyboardAttempts++;
            return (needMouse && !FailMouse, needKeyboard && !FailKeyboard);
        }
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void AQuietPointerNeedsAContinuousObservationWithNoActivityOrAmbiguity()
    {
        var observed = new ReceiverWakeWindow.PointerObservation();
        var a = Mouse with { ObserveOnly = true };
        var b = a with { Session = 8, InterfaceKey = "second" };
        Assert.True(observed.Update([a, b, Keyboard], 1000));
        Assert.Empty(observed.QuietPointers(3499));
        observed.Veto(a);
        Assert.False(observed.Update([b, a], 3700));
        Assert.Equal(b, Assert.Single(observed.QuietPointers(4000)));
        observed.Veto();
        Assert.Empty(observed.QuietPointers(4100));
        Assert.False(observed.Update([Mouse, Keyboard], 4200));
        Assert.False(observed.Active);
        Assert.True(observed.Update([b], 5000));
        Assert.Empty(observed.QuietPointers(5100));
        Assert.Equal(b, Assert.Single(observed.QuietPointers(8000)));
        Assert.Empty(observed.QuietPointers(10001));
        Assert.False(observed.Update([], 11000));
        Assert.False(observed.Active);
    }

    [Fact]
    public void CreationFailuresBackOffWithoutSlidingOrRetryingAfterPause()
    {
        int calls = 0;
        using var listener = new ReceiverWakeListener(_ => { calls++; return null; });
        void Tick(long now, bool retry = false) => listener.Update([Mouse], now, (_, _, _) => Assert.Fail(), retry);
        Tick(100);
        Assert.True(listener.MouseUnavailable);
        Assert.False(listener.KeyboardUnavailable);
        Assert.Equal(5100, listener.RetryAt);
        for (int i = 0; i < 5000; i++) Tick(i + 100);
        Assert.Equal(1, calls);
        Tick(5100);
        Assert.Equal(20100, listener.RetryAt);
        Tick(20100);
        Assert.Equal(80100, listener.RetryAt);
        Tick(80100);
        Assert.Equal(140100, listener.RetryAt);
        Assert.Equal(4, calls);
        Tick(80101, true);
        Assert.Equal(5, calls);
        listener.Update([], 80102, (_, _, _) => Assert.Fail());
        Assert.Null(listener.RetryAt);
        Assert.False(listener.MouseUnavailable);
        Tick(80103);
        Assert.Equal(85103, listener.RetryAt);
    }

    [Fact]
    public void RecreatedWindowRejectsOldCallbacksEvenForTheSameSession()
    {
        List<FakeWindow> windows = [];
        using var listener = new ReceiverWakeListener(post =>
        {
            var window = new FakeWindow(post) { FailMouse = windows.Count == 0 };
            windows.Add(window);
            return window;
        });
        int token = 0;
        void Queue(int generation, ReceiverWakeTarget target, uint timestamp) => token = generation;
        listener.Update([Mouse], 0, Queue);
        Assert.True(Assert.Single(windows).Disposed);
        listener.Update([Mouse], 5000, Queue);
        Assert.Equal(2, windows.Count);
        Assert.Null(listener.RetryAt);
        windows[0].Send(Mouse);
        Assert.False(listener.IsCurrent(token, Mouse));
        windows[1].Send(Mouse);
        Assert.True(listener.IsCurrent(token, Mouse));
        listener.Update([Mouse with { Session = 5 }], 5001, Queue);
        Assert.False(listener.IsCurrent(token, Mouse));
        listener.Update([], 5002, Queue);
        Assert.True(windows[1].Disposed);
        listener.Update([Mouse], 5003, Queue);
        Assert.False(listener.IsCurrent(token, Mouse));
    }

    [Fact]
    public void FailureOfOneClassRetainsTheOtherRegistrationAndItsInput()
    {
        FakeWindow? window = null;
        using var listener = new ReceiverWakeListener(post => window = new(post) { FailKeyboard = true });
        int token = 0;
        void Tick(long now, bool retry = false) =>
            listener.Update([Mouse, Keyboard], now, (generation, _, _) => token = generation, retry);
        Tick(0);
        var active = Assert.IsType<FakeWindow>(window);
        Assert.True(listener.KeyboardUnavailable);
        Assert.False(listener.MouseUnavailable);
        Assert.False(active.Disposed);
        active.Send(Mouse);
        Assert.True(listener.IsCurrent(token, Mouse));
        Assert.False(listener.IsCurrent(token, Keyboard));
        Tick(4999);
        Assert.Equal(1, active.KeyboardAttempts);
        active.FailKeyboard = false;
        Tick(4999, true);
        Assert.Same(active, window);
        Assert.True(listener.IsCurrent(token, Mouse));
        Assert.False(listener.IsCurrent(token, Keyboard));
        active.Send(Keyboard);
        Assert.True(listener.IsCurrent(token, Keyboard));
        Assert.Equal(2, active.KeyboardAttempts);
        Assert.Null(listener.RetryAt);
    }

    [Fact]
    public void SameWindowRechecksRegistrationAndRetiresOnlyTheLostClassTicket()
    {
        FakeWindow? window = null;
        using var listener = new ReceiverWakeListener(post => window = new(post));
        int token = 0;
        void Tick(long now) => listener.Update([Mouse, Keyboard], now, (ticket, _, _) => token = ticket);
        Tick(1);
        var active = Assert.IsType<FakeWindow>(window);
        active.Send(Mouse);
        int priorMouse = token;
        active.Send(Keyboard);
        int keyboard = token;
        Tick(30000);
        Assert.Equal(0, active.Reviews);
        active.FailMouse = true;
        Tick(30001);
        Assert.Equal(1, active.Reviews);
        Assert.True(listener.MouseUnavailable);
        Assert.False(listener.IsArmed(Mouse.Session));
        Assert.True(listener.IsArmed(Keyboard.Session));
        Assert.False(listener.IsArmed(99));
        Assert.True(listener.IsCurrent(keyboard, Keyboard));
        active.FailMouse = false;
        Tick(35001);
        Assert.Equal(1, active.Reviews);
        Assert.Same(active, window);
        Assert.False(listener.IsCurrent(priorMouse, Mouse));
        Assert.True(listener.IsArmed(Mouse.Session));
        Assert.True(listener.IsCurrent(keyboard, Keyboard));
        active.Send(Mouse);
        Assert.True(listener.IsCurrent(token, Mouse));
    }

    [Fact]
    public void UnrelatedHighRateInputIsThrottledWithoutSuppressingAnotherSource()
    {
        var gate = new ReceiverWakeWindow.SourceGate();
        int resolutions = 0;
        Assert.False(gate.ShouldResolve(0, 0));
        for (int i = 0; i < 8000; i++)
        {
            if (gate.ShouldResolve(1, i / 8)) resolutions++;
            if (i == 10) Assert.True(gate.ShouldResolve(2, i / 8));
        }
        Assert.Equal(4, resolutions);
        Assert.True(gate.ShouldResolve(1, 1000));
    }
}
