using PeriDock.Application.DeviceEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EndpointTransitionTests
{
    private static readonly Endpoint Radio = new(new("fixture", LinkKind.Receiver), "fixture",
        DeviceKind.Mouse, LinkState.Unknown, PreviewProtocol: true) { BatteryProtocol = "verified" };

    [Fact]
    public void AChangedPermissionIsIndependentOfPhysicalIdentity()
    {
        var next = Radio with { AutoReadCandidate = true };
        Assert.True(Radio.SameHardware(next));
        var change = EndpointTransition.Compare(Radio, next, true, false, false);
        Assert.True(change.RevokeTrial && change.EndSession);
        Assert.False(change.ResetPoll || change.BluetoothReturning || change.ReviewUsbBinding);
        Assert.False(EndpointTransition.Compare(Radio, Radio, true, true, false).EndSession);
        Assert.True(EndpointTransition.Compare(Radio, Radio, false, false, false).RevokeTrial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangedPropertyReschedulesButOnlyEndsAnInFlightRead(bool inFlight)
    {
        var bt = new Endpoint(new("bt", LinkKind.BluetoothLE), "keyboard", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 48);
        var change = EndpointTransition.Compare(bt, bt with { SystemPercent = 47 }, true, inFlight, true);
        Assert.False(change.RevokeTrial);
        Assert.True(change.ResetPoll);
        Assert.Equal(inFlight, change.EndSession);
        Assert.False(change.BluetoothReturning);
        change = EndpointTransition.Compare(bt with { Connection = LinkState.Offline }, bt, true, inFlight, true);
        Assert.True(change.BluetoothReturning && change.EndSession);
        Assert.False(change.RevokeTrial || change.RememberPrevious);
    }

    [Fact]
    public void OnlyTheOriginalEmptyGuardMayBeReviewedForAnUpgrade()
    {
        var port = new HidInterface("opaque", 1, 2, 3, 1, 1, 1, 0, 0, 0);
        var guard = Radio with { UsbMatch = UsbMatch.LayoutMismatch, Interfaces = [port] };
        var found = guard with { Label = "receiver" };
        Assert.True(EndpointTransition.Compare(guard, found, true, false, false).ReviewUsbBinding);
        Assert.False(EndpointTransition.Compare(guard, found, true, false, true).ReviewUsbBinding);
        Assert.False(EndpointTransition.Compare(guard, found with { Interfaces = [port with { Revision = 4 }] },
            true, false, false).ReviewUsbBinding);
        Assert.False(EndpointTransition.Compare(guard, found with { ContainerHint = "other" },
            true, false, false).ReviewUsbBinding);
    }
}
