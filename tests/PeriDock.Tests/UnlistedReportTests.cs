using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class UnlistedReportTests
{
    private static HidInterface Port(string key, ushort page, ushort usage, int input, int output, int feature,
        int mi, byte? report = null) =>
        new(key, 0x1915, 0xbeef, 0x101, mi, page, usage, input, output, feature) { DedicatedReport = report };

    private static readonly HidInterface Mouse = Port("mouse", 1, 2, 7, 0, 0, 0);
    private static readonly HidInterface Status = Port("status", 0xffa0, 1, 0, 0, 704, 1);

    private static string Inspect(HidInterface[] ports, Action<JsonNode>? change = null)
    {
        var device = new Endpoint(new("USB", LinkKind.Usb), "PRIVATE", DeviceKind.Other, LinkState.Unknown,
            Interfaces: ports);
        var channel = new ChannelView(device, LinkState.Unknown, Failure.Pending, [], [], false);
        var card = new DeviceCard("id", "PRIVATE", new(), channel, [channel], false);
        var json = JsonNode.Parse(DiagnosticReport.CurrentUsb(card, new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UnixEpoch, DiagnosticProblem.NoReading))!;
        change?.Invoke(json["devices"]![0]!["connections"]![0]!);
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString()));
        var output = Assert.IsType<string>(ReportInspector.Inspect(input));
        Assert.DoesNotContain("PRIVATE", output);
        Assert.Contains("不能确认真实型号", output);
        return output;
    }

    [Fact]
    public void MatchingVendorAndFunctionGiveOnlyALabelAndCannotActivateOrIdentifyAnUnknownMouse()
    {
        foreach (var ports in new[] { new[] { Status, Mouse }, new[] { Mouse, Status } })
        {
            string output = Inspect(ports);
            Assert.Contains("未收录", output);
            Assert.Contains("NinjaStatus", output);
            Assert.DoesNotContain("Sora", output);
            var endpoint = new Endpoint(new("test", LinkKind.Usb), "Ninjutso Sora V2", DeviceKind.Mouse,
                LinkState.Unknown, Interfaces: ports);
            Assert.Null(HidCatalog.Match(endpoint));
            var classified = HidCatalog.Classify(endpoint);
            Assert.Null(classified.BatteryProtocol);
            Assert.Null(classified.Label);
            Assert.False(classified.PreviewProtocol);
            Assert.False(classified.AutoReadCandidate);
        }
    }

    [Fact]
    public void MissingOrConflictingIdentityAndPossibleUpgradePortsCannotSuggestAProtocol()
    {
        Assert.Contains("固件升级模式", Inspect([Status]));
        foreach (var ports in new HidInterface[][]
        {
            [Status], [Status, Mouse with { Usage = 6 }],
            [Status, Mouse, Mouse with { HandleKey = "game", Usage = 5 }],
            [Status with { Interface = -1 }, Mouse], [Status with { FeatureLength = 703 }, Mouse],
            [Status, Mouse, Status with { HandleKey = "duplicate" }],
            [Status, Mouse, Status with { HandleKey = "updater", Page = 0xffdd }],
            [Status with { Vid = 0xefef }, Mouse with { Vid = 0xefef }],
            [Status with { Revision = 0xffff }, Mouse with { Revision = 0xffff }]
        }) Assert.DoesNotContain("NinjaStatus", Inspect(ports));
        foreach (var change in new Action<JsonNode>[]
        {
            x => x["usbMatch"] = "Ambiguous", x => x["usbMatch"] = "VerifiedPath",
            x => x["adapterConflict"] = true, x => x["usbProperty"] = "Conflicting",
            x => x["transport"] = "Bluetooth", x => x["category"] = "Headset",
            x => x["vendor"] = "NuPhy", x => x["vendor"] = "PRIVATE",
            x => x["category"] = "999", x => x["standardBatteryFeature"] = true,
            x => x["slotCount"] = 2, x => x["candidate"] = true,
            x => x["hardware"]![0]!["collections"]![0]!["batteryField"] = true
        }) Assert.DoesNotContain("NinjaStatus", Inspect([Status, Mouse], change));
    }

    [Fact]
    public void ACompanionAndEveryLengthAreRequiredEvenWhenThePrimaryCollectionIsExact()
    {
        var main = Port("main", 0xff90, 1, 64, 64, 0, 0) with { Vid = 0x3837 };
        var second = Port("second", 0xff21, 1, 2, 16, 16, 0) with { Vid = main.Vid };
        var body = Port("headset", 0x0b, 5, 3, 0, 0, 1) with { Vid = main.Vid };
        Assert.Contains("MHub", Inspect([body, second, main]));
        Assert.DoesNotContain("MHub", Inspect([main, body]));
        Assert.DoesNotContain("MHub", Inspect([body, main, second with { OutputLength = 2 }]));
        Assert.DoesNotContain("MHub", Inspect([body, main, second with { Interface = 2 }]));
        Assert.DoesNotContain("MHub", Inspect([body, main, second, second with { HandleKey = "extra" }]));
    }

    [Fact]
    public void MissingReportNumberWrongReportNumberAndSharedProtocolsAreDifferentCases()
    {
        var main = Port("main", 0xff02, 2, 17, 17, 0, 1, 8) with { Vid = 0x373b };
        var companion = Port("second", 0xff04, 2, 0, 0, 8, 1) with { Vid = main.Vid };
        var mouse = Mouse with { Vid = main.Vid };
        var overlap = Inspect([main, companion, mouse]);
        Assert.Contains("协议族重叠", overlap);
        Assert.DoesNotContain("CompX", overlap);
        Assert.Contains("缺少专属报告编号", Inspect([main with { DedicatedReport = null }, companion, mouse]));

        var rog = Port("rog", 0xff01, 1, 65, 65, 0, 0, 0) with { Vid = 0x0b05 };
        mouse = Mouse with { Vid = rog.Vid };
        Assert.Contains("RogDirect", Inspect([rog, mouse]));
        Assert.DoesNotContain("RogDirect", Inspect([rog with { DedicatedReport = 1 }, mouse]));
        Assert.Contains("缺少专属报告编号", Inspect([rog with { DedicatedReport = null }, mouse]));
    }

    [Fact]
    public void AnUnrecognizedRevisionOfAKnownProductNeverFallsBackToLayoutSimilarity()
    {
        var primary = Port("main", 0xff02, 2, 17, 17, 0, 1, 8) with { Vid = 0x373b, Pid = 0x1303 };
        var second = Port("second", 0xff04, 2, 0, 0, 8, 1) with { Vid = primary.Vid, Pid = primary.Pid };
        var ports = new[] { primary, second, Mouse with { Vid = primary.Vid, Pid = primary.Pid } };
        Assert.Contains("硬件修订不同", Inspect(ports));
        Assert.Equal(default, HidCatalog.CompareUnlisted(ports, DeviceKind.Mouse, LinkKind.Usb, Vendor.Other));
        Assert.Equal(default, HidCatalog.CompareUnlisted([Status, Mouse with { Pid = 0x1042 }],
            DeviceKind.Mouse, LinkKind.Usb, Vendor.Other));
    }
}
