using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Application.Services;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows;

namespace PeriDock.Windows.Tests;

public sealed class ArchitectureTests
{
    private static readonly string[] DesktopAssemblies = ["PresentationCore", "PresentationFramework",
        "System.Windows.Forms", "WindowsBase", "WinRT.Runtime", "Microsoft.Windows.SDK.NET"];

    [Fact]
    public void CompiledProductionDependenciesRespectTheFiveProjectBoundary()
    {
        static void Check(Type marker, bool portable, params string[] allowed)
        {
            foreach (var reference in marker.Assembly.GetReferencedAssemblies())
            {
                var name = Assert.IsType<string>(reference.Name);
                if (name.StartsWith("PeriDock", StringComparison.Ordinal)) Assert.Contains(name, allowed);
                if (portable) Assert.DoesNotContain(name, DesktopAssemblies);
            }
        }
        Check(typeof(Endpoint), true);
        Check(typeof(DeviceMonitor), true, "PeriDock.Core");
        Check(typeof(HidBatteryAdapter), true, "PeriDock.Core");
        Check(typeof(WindowsPlatform), false, "PeriDock.Core", "PeriDock.Application", "PeriDock.Adapters");
        Check(typeof(PanelViewModel), false, "PeriDock.Core", "PeriDock.Application", "PeriDock.Windows");
    }
}

public sealed partial class CatalogContractTests
{
    [Fact]
    public void SampleReferenceRequiresTheSameRuleModelRevisionAndCompleteInterfaces()
    {
        var defaults = HidCatalog.Profiles.Where(p => !p.Preview && p.Vendor == Vendor.Atk).ToArray();
        Assert.Equal(2, defaults.Length);
        foreach (var profile in defaults)
        {
            var endpoint = Discovered(profile);
            Assert.Equal(SampleOutcome.PreviouslyRead, WindowsPlatform.ReferenceSample(endpoint));
            Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(endpoint with { Name = "other" }));
            Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(endpoint with
                { Interfaces = [endpoint.Interfaces![0]] }));
            Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(endpoint with
                { DiscoveryError = Failure.Unavailable }));
        }
    }

    [Fact]
    public void BlockedCableEvidenceCannotBeInferredFromAProductIdOrAlias()
    {
        var cable = HidCatalog.Classify(new Endpoint(new("node", LinkKind.Usb), "Node 75 LP", DeviceKind.Other,
            LinkState.Unknown, Interfaces:
            [
                new("keys", 0x19f5, 0x1030, 0x28, 0, 1, 6, 9, 2, 0),
                new("status", 0x19f5, 0x1030, 0x28, 3, 1, 0, 65, 65, 0)
            ]));
        Assert.Equal(SampleOutcome.Blocked, WindowsPlatform.ReferenceSample(cable));
        Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(cable with { Vendor = Vendor.Other }));
        Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(cable with { Name = "Node 75 HP" }));
        Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(cable with
            { Interfaces = [cable.Interfaces![0]] }));
        Assert.Equal(SampleOutcome.Unrecorded, WindowsPlatform.ReferenceSample(cable with
            { Interfaces = cable.Interfaces!.Select(i => i with { Revision = 0x29 }).ToArray() }));
    }
}
