using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class GattBatteryLayoutTests
{
    private sealed record Attribute(ushort Handle);
    private static GattBatteryLayout<Attribute> Layout(int count = 1) => new(count, a => a.Handle);

    [Theory]
    [InlineData("0201002C", 44, Failure.None, false)]
    [InlineData("02290000", 0, Failure.None, false)]
    [InlineData("002900", null, Failure.Unsupported, false)]
    [InlineData("000000", null, Failure.None, true)]
    [InlineData("0200002C", null, Failure.InvalidReport, false)]
    [InlineData("02010065", null, Failure.InvalidReport, false)]
    [InlineData("020100", null, Failure.InvalidReport, false)]
    public async Task AStatusOnlyServiceMustSupplyItsOwnLevel(string frame, int? expected, Failure error, bool absent)
    {
        var layout = Layout();
        layout.AddService([], [new(27)]);
        var path = Assert.Single(layout.Paths);
        Assert.Null(path.Level);
        Assert.Same(path.Status, path.Primary);
        Assert.Equal("bas-S001B", path.Part);
        int calls = 0;
        var part = new GattBatteryComponent(path.Part, BatteryPosition.Unspecified, null);
        var reading = await part.ReadAsync(path.Level != null, path.Status != null, TimeProvider.System, status =>
        {
            Assert.True(status);
            calls++;
            return Task.FromResult((Failure.None, Convert.FromHexString(frame)));
        });
        Assert.Equal(1, calls);
        Assert.Equal(error, reading.Error);
        Assert.Equal(expected, reading.Cell?.Percent);
        Assert.Equal(absent, reading.Absent != null);
        if (expected != null) Assert.Equal(path.Part, reading.Cell!.Part);
    }

    [Fact]
    public void MultipleServicesNeverLoanAnotherComponentTheirStatus()
    {
        var layout = Layout(4);
        layout.AddService([new(9)], []);
        layout.AddService([], [new(10)]);
        layout.AddService([new(14), new(16)], [new(12)]);
        layout.AddService([new(17)], [new(21)]);
        Assert.Equal(["bas-0009", "bas-S000A", "bas-000E", "bas-0010", "bas-0011"],
            layout.Paths.Select(p => p.Part));
        Assert.Equal([null, 10, null, null, 21], layout.Paths.Select(p => (int?)p.Status?.Handle));
        Assert.Equal([9, null, 14, 16, 17], layout.Paths.Select(p => (int?)p.Level?.Handle));
        var one = Layout();
        one.AddService([new(4)], [new(6), new(8)]);
        Assert.Null(Assert.Single(one.Paths).Status);
        Assert.Equal(Cell.Main, one.Paths[0].Part);
        var unsupported = Layout();
        unsupported.AddService([], [new(7), new(9)]);
        Assert.Empty(unsupported.Paths);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AServiceRefusalDoesNotRenameTheAccessibleBatteryOrClaimFullCoverage(bool first)
    {
        var layout = Layout(2);
        if (first) layout.DeniedService();
        layout.AddService([new(23)], [new(24)]);
        if (!first) layout.DeniedService();
        layout.Validate();
        var path = Assert.Single(layout.Paths);
        Assert.Equal("bas-0017", path.Part);
        Assert.Equal(24, path.Status!.Handle);
        Assert.True(layout.Multiple);
        Assert.False(layout.Complete);
        var recovered = Layout(2);
        recovered.AddService([new(23)], [new(24)]);
        recovered.AddService([new(28)], []);
        recovered.Validate();
        Assert.Equal(path, recovered.Paths[0]);
        Assert.True(recovered.Complete);
    }

    [Fact]
    public void MissingOrDeniedServicesCannotBeConvertedToFullLevelCoverage()
    {
        var partial = Layout(2);
        partial.AddService([new(9)], []);
        Assert.False(partial.Complete);
        Assert.Equal(Failure.InvalidReport, Assert.Throws<DeviceException>(partial.Validate).Reason);
        partial.AddService([], []);
        partial.Validate();
        Assert.False(partial.Complete);
        Assert.Throws<DeviceException>(partial.DeniedService);
        var refusal = Layout(2);
        refusal.DeniedService();
        refusal.DeniedService();
        Assert.Equal(Failure.AccessDenied, Assert.Throws<DeviceException>(refusal.Validate).Reason);
        var absent = Layout();
        absent.AddService([], []);
        Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(absent.Validate).Reason);
        var status = Layout();
        status.AddService([], [new(6)]);
        status.Validate();
        Assert.False(status.Complete);
        Assert.False(status.Multiple);
    }

    [Fact]
    public void UnpairedStatusHandlesCannotBeReusedByAnotherService()
    {
        var layout = Layout(2);
        layout.AddService([new(2)], [new(3), new(4)]);
        Assert.Throws<DeviceException>(() => layout.AddService([new(4)], []));
    }

    [Fact]
    public void DuplicateHandlesAndUnboundedDiscoveryAreRejectedBeforeAnyRead()
    {
        var two = Layout(2);
        two.AddService([new(4)], [new(5)]);
        Assert.Throws<DeviceException>(() => two.AddService([], [new(4)]));
        Assert.Throws<DeviceException>(() => Layout().AddService([new(5)], [new(5)]));
        Assert.Throws<DeviceException>(() => Layout().AddService([], [new(0)]));
        Assert.Throws<DeviceException>(() => Layout().AddService([new(0)], []));
        Assert.Throws<DeviceException>(() => Layout(Observation.MaxParts + 1).AddService([], [new(5)]));
        var tooMany = Enumerable.Range(1, Observation.MaxParts + 1).Select(i => new Attribute((ushort)i)).ToArray();
        Assert.Throws<DeviceException>(() => Layout().AddService(tooMany, []));
        Assert.Throws<DeviceException>(() => Layout().AddService([], tooMany));
        var full = Layout(2);
        full.AddService(tooMany[1..], []);
        Assert.Throws<DeviceException>(() => full.AddService([], [new(1)]));
    }
}
