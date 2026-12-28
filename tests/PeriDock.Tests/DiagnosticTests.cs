using System.Reflection;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DiagnosticTests
{
    [Fact]
    public void CurrentCompatibilityReportOmitsOtherConnectionsAndUserOrPhysicalIdentifiers()
    {
        var endpoint = HidReplay.At(0x046d, 0xc548) with
        {
            Name = "private-name", Key = new("private-path", LinkKind.Receiver, 4, "private-binding"),
            ContainerHint = "private-container", RadioHint = "private-radio"
        };
        var active = new ChannelView(endpoint, LinkState.Unknown, Failure.InvalidReport, [], [], false);
        var second = active with { Device = HidReplay.At(0x373b, 0x10c9) };
        var card = new DeviceCard("private-id", "private-alias", new(), active, [active, second], false);
        var json = DiagnosticReport.CurrentUsb(card, new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UnixEpoch, DiagnosticProblem.NoReading);
        Assert.DoesNotContain("private-", json);
        Assert.DoesNotContain("373B:10C9", json);
        using var doc = JsonDocument.Parse(json);
        var route = Assert.Single(doc.RootElement.GetProperty("devices")[0].GetProperty("connections").EnumerateArray());
        Assert.Equal("Preview", route.GetProperty("usbMatch").GetString());
        Assert.Equal(4, route.GetProperty("slot").GetInt32());
        Assert.Equal(6, route.GetProperty("slotCount").GetInt32());
        var normal = DiagnosticReport.Create([card], new(10, 0), Failure.None, Failure.None, DateTimeOffset.UnixEpoch);
        foreach (var key in new[] { "046D:C548", "usbMatch", "slot", "private-" }) Assert.DoesNotContain(key, normal);
        Assert.True(DriverAddress.TryParse(DiagnosticReport.FeedbackUrl, out var target));
        Assert.Equal("https://github.com/SoFanzZ/PeriDock/issues/new?template=device.yml", target.AbsoluteUri);
    }

    [Fact]
    public void PackageVersionIsIdentifiableWithoutSourceRevision()
    {
        string label = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
        Assert.Equal(label, AppVersion.Current);
        Assert.Matches(@"^\d+\.\d+\.\d+(-(?:preview|beta)\.[1-9]\d*)?$", AppVersion.Current);
    }

    [Theory]
    [InlineData("2.0.0-preview.4", "2.0.0-preview.4")]
    [InlineData("2.0.0-beta.1", "2.0.0-beta.1")]
    [InlineData("2.0.0-beta.10", "2.0.0-beta.10")]
    [InlineData("2.0.0-beta.0", "2.0.0")]
    [InlineData("2.0.0-beta.01", "2.0.0")]
    [InlineData("2.0.0-beta.1.2", "2.0.0")]
    [InlineData("3.0.0-beta.1", "2.0.0")]
    [InlineData(null, "2.0.0")]
    public void DisplayedVersionRetainsOnlyKnownPackageLabels(string? label, string expected) =>
        Assert.Equal(expected, AppVersion.DisplayVersion("2.0.0", label));

    [Fact]
    public void InterfaceSummaryIsExplicitLimitedAndContainsNoReportOrIdentifiers()
    {
        var collection = new HidInterface("private-pipe", 0x1234, 0x5566, 0x55, 2, 1, 6, 9, 2, 65)
        {
            BatteryFeature = new(123, 456, 8, 0, 100, false)
        };
        var usb = new Endpoint(new("private-key", LinkKind.Usb), "private-name", DeviceKind.Keyboard,
            LinkState.Unknown, Interfaces: Enumerable.Repeat(collection, 41).ToArray())
            { UsbProperty = UsbBatteryProperty.Conflicting };
        var card = Assert.Single(DeviceLayout.Cards([new(usb, LinkState.Unknown, Failure.Unsupported, [], [], false)], new()));
        string Generate(bool include) => DiagnosticReport.Create([card], new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UnixEpoch, DiagnosticProblem.NoReading, include);
        var normal = Generate(false);
        foreach (string field in new[] { "hardware", "usbProperty", "collections", "1234:5566", "private-" })
            Assert.DoesNotContain(field, normal);
        var extra = Generate(true);
        Assert.DoesNotContain("private-", extra);
        Assert.DoesNotContain("reportId", extra, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("456", extra);
        using var doc = JsonDocument.Parse(extra);
        var connection = doc.RootElement.GetProperty("devices")[0].GetProperty("connections")[0];
        Assert.Equal("Conflicting", connection.GetProperty("usbProperty").GetString());
        var hardware = connection.GetProperty("hardware")[0];
        Assert.Equal("1234:5566", hardware.GetProperty("usb").GetString());
        Assert.Equal("0055", hardware.GetProperty("revision").GetString());
        Assert.True(hardware.GetProperty("truncated").GetBoolean());
        var descriptors = hardware.GetProperty("collections");
        Assert.Equal(32, descriptors.GetArrayLength());
        var item = descriptors[0];
        Assert.Equal(2, item.GetProperty("number").GetInt32());
        Assert.Equal("0006", item.GetProperty("usage").GetString());
        Assert.Equal(65, item.GetProperty("featureBytes").GetInt32());
        Assert.True(item.GetProperty("batteryField").GetBoolean());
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
