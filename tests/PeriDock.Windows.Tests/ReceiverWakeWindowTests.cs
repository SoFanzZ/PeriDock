using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class ReceiverWakeWindowTests
{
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
