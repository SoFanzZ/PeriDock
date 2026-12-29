using System.Reflection;
using System.Text.Json;
using PeriDock.Adapters.Hid;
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

    private static string SnapshotReport(ChannelView channel, bool detailed)
    {
        var card = new DeviceCard("private-id", "private-alias", new(), channel, [channel], false);
        var output = DiagnosticReport.Create([card], new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UnixEpoch, DiagnosticProblem.NoReading, detailed);
        Assert.DoesNotContain("private-", output);
        return output;
    }

    private static JsonElement Connection(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(1, doc.RootElement.GetProperty("schema").GetInt32());
        return doc.RootElement.GetProperty("devices")[0].GetProperty("connections")[0].Clone();
    }

    [Theory]
    [InlineData(ReadingMode.Automatic, ActivityIssue.ListenerUnavailable)]
    [InlineData(ReadingMode.Remembered, ActivityIssue.SourceUnclear)]
    public void ActivityAdviceContainsOnlyStateCodesAndLeavesHardwareOptIn(ReadingMode mode, ActivityIssue problem)
    {
        var profile = DriverCore.Profiles.Single(p => p.Vid == 0x373e && p.Pid == 0x0084);
        var endpoint = HidCatalog.Classify(CatalogTests.ApprovedFixture(profile)) with
        {
            Name = "private-name", BatteryProtocol = "private-protocol", PhysicalIdentity = "private-key"
        };
        var channel = new ChannelView(endpoint, LinkState.Unknown, Failure.Pending, [], [], false, true)
        {
            ReadingMode = mode, AutomaticCandidate = true, ActivityProblem = problem
        };
        var summary = Connection(SnapshotReport(channel, false));
        Assert.Equal(mode.ToString(), summary.GetProperty("readingMode").GetString());
        Assert.Equal(problem.ToString(), summary.GetProperty("activityIssue").GetString());
        foreach (var field in new[] { "hardware", "batteryMethod", "automaticTrigger", "automaticCandidate",
            "activityCooling", "readStage" }) Assert.False(summary.TryGetProperty(field, out _));
        var details = SnapshotReport(channel with
        {
            Error = Failure.Timeout, ActivityCooling = true, ActivityProblem = ActivityIssue.None, ReadStage = ReadStage.Echo
        }, true);
        var route = Connection(details);
        Assert.True(route.GetProperty("automaticCandidate").GetBoolean());
        Assert.Equal("Activity", route.GetProperty("automaticTrigger").GetString());
        Assert.Equal("StatusReport", route.GetProperty("batteryMethod").GetString());
        Assert.True(route.GetProperty("activityCooling").GetBoolean());
        Assert.False(route.TryGetProperty("activityIssue", out _));
        Assert.Equal("Echo", route.GetProperty("readStage").GetString());
        using var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(details));
        Assert.Contains("回显", ReportInspector.Inspect(input));
    }

    [Fact]
    public void SystemReadFallbackDoesNotClaimAManualTrialOrPolling()
    {
        var device = new Endpoint(new("private-key", LinkKind.BluetoothLE), "private-name", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 87) { RadioHint = "private-radio" };
        var row = new ChannelView(device, LinkState.Online, Failure.None, [], [], false)
            { DirectReadError = Failure.AccessDenied };
        var route = Connection(SnapshotReport(row, false));
        Assert.Equal("AccessDenied", route.GetProperty("directReadError").GetString());
        Assert.False(route.TryGetProperty("readingMode", out _));
        Assert.False(route.TryGetProperty("automaticTrigger", out _));

        var manual = Connection(SnapshotReport(row with
        {
            Device = HidReplay.At(0x046d, 0xc548) with { AutoReadCandidate = false },
            DirectReadError = Failure.None
        }, true));
        Assert.Equal("Manual", manual.GetProperty("readingMode").GetString());
        Assert.False(manual.TryGetProperty("directReadError", out _));
        Assert.False(manual.TryGetProperty("automaticTrigger", out _));
    }

    [Fact]
    public void UnknownReadingStateCodesAreNotSerializedAsNumbers()
    {
        var endpoint = HidReplay.At(0x046d, 0xc548) with
        {
            AutoReadCandidate = true, AutomaticTrigger = (AutomaticReadTrigger)255
        };
        var channel = new ChannelView(endpoint, LinkState.Unknown, Failure.Pending, [], [], false)
        {
            ReadingMode = (ReadingMode)255, ActivityProblem = (ActivityIssue)255,
            DirectReadError = (Failure)255, ReadStage = (ReadStage)255
        };
        var route = Connection(SnapshotReport(channel, true));
        foreach (var field in new[] { "readingMode", "automaticTrigger", "activityIssue", "directReadError", "readStage" })
            Assert.False(route.TryGetProperty(field, out _));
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
