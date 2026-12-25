using System.Reflection;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DiagnosticTests
{
    [Fact]
    public void PackageVersionIsIdentifiableWithoutSourceRevision()
    {
        string label = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
        Assert.Equal(label, AppVersion.Current);
        Assert.Matches(@"^\d+\.\d+\.\d+(-preview\.\d+)?$", AppVersion.Current);
    }

    [Fact]
    public void NoStringsFromHardwareOrUsersCanEnterPreview()
    {
        var clock = new Clock();
        var now = clock.GetUtcNow();
        var device = new Endpoint(new("SECRETKEY", LinkKind.Receiver, 1, "SECRETCHILD"),
            "AA:BB:CC:44:55:66", DeviceKind.Mouse, LinkState.Online, Vendor.Atk, 87,
            Interfaces: [new("SECRETPIPE", 0x1111, 0x2222, 3, 0, 1, 1, 1, 1, 1)],
            ConfirmedIdentity: "SECRETIDENTITY", Label: @"C:\Users\SECRETUSER\Documents");
        var t = new Telemetry();
        t.Apply(Observation.Report(clock.Cell(87, "SECRETPART")) with
            { Features = new(Firmware: "SECRETSERIAL") }, now);
        var card = Assert.Single(DeviceLayout.Cards([t.View(device, false, now)], new())) with
            { Title = "SECRETALIAS", Options = new(Alias: "SECRETALIAS") };
        var scoped = DiagnosticReport.Create([card], new(10, 0, 19045), Failure.None, Failure.None,
            now, DiagnosticProblem.Disconnects, true);
        Assert.Contains("Disconnects", scoped);
        Assert.Contains("1111:2222", scoped);
        Assert.DoesNotContain("SECRET", scoped);
        Assert.DoesNotContain("AA:BB", scoped);
        var output = DiagnosticReport.Create([card], new(10, 0, 19045), Failure.None, Failure.Timeout, now);
        Assert.DoesNotContain("SECRET", output);
        Assert.DoesNotContain("AA:BB", output);
        Assert.DoesNotContain("1111", output);
        Assert.DoesNotContain("87", output);
        Assert.DoesNotContain("Users", output);
        Assert.DoesNotContain("2026", output);
        using var doc = JsonDocument.Parse(output);
        Assert.Equal(AppVersion.Current, doc.RootElement.GetProperty("app").GetString());
        Assert.Equal("Timeout", doc.RootElement.GetProperty("usb").GetString());
        var channel = doc.RootElement.GetProperty("devices")[0].GetProperty("connections")[0];
        Assert.Equal("Receiver", channel.GetProperty("transport").GetString());
        Assert.Equal("VendorHid", channel.GetProperty("sources")[0].GetString());
    }
}
