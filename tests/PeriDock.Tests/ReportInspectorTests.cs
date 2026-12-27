using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReportInspectorTests
{
    private static string Create(Endpoint device)
    {
        var link = new ChannelView(device, LinkState.Unknown, Failure.Pending, [], [], false);
        var card = new DeviceCard("id", "alias", new(), link, [link], false);
        return DiagnosticReport.CurrentUsb(card, new(10, 0), Failure.None, Failure.None,
            DateTimeOffset.UnixEpoch, DiagnosticProblem.NoReading);
    }

    private static string? Read(string json)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return ReportInspector.Inspect(input);
    }

    [Fact]
    public void EveryCatalogEntryCanBeComparedWithoutIncludingPrivateFieldsOrGrantingAccess()
    {
        foreach (var profile in HidCatalog.Profiles)
        {
            var original = CatalogTests.Fixture(profile);
            var json = Create(original with { Name = "PRIVATE" });
            var report = JsonNode.Parse(json)!;
            report["comment"] = "PRIVATE";
            var result = Read("\uFEFF" + report.ToJsonString());
            Assert.Contains("布局候选", result);
            Assert.Contains(profile.Protocol.ToString(), result);
            Assert.DoesNotContain("PRIVATE", result);
            Assert.Contains("不能确认", result);
        }
    }

    [Fact]
    public void DistinguishesConflictRevisionLayoutAndUnknownAndDoesNotTrustClaimedMatches()
    {
        var device = HidReplay.At(0x373b, 0x1303);
        var ports = device.Interfaces!;
        var primary = ports[0];
        var other = ports[1];
        string? Describe(params HidInterface[] all) => Read(Create(device with { Interfaces = all }));
        Assert.Contains("接口冲突", Describe(primary, primary, other));
        Assert.Contains("布局或报告长度不匹配", Describe(primary));
        Assert.Contains("硬件修订不同", Describe(primary with { Revision = 0xffff }));
        Assert.Contains("未收录", Describe(primary with { Vid = 0xeeee }));
        Assert.Contains("仅识别", Describe(primary with { Vid = 0x19f5, Pid = 0x2620 }));
        Assert.Contains("属性冲突", Read(Create(device with { UsbProperty = UsbBatteryProperty.Conflicting })));
    }

    [Fact]
    public void Node75ReportExplainsSharedHardwareWithoutInferringTheProduct()
    {
        var ports = new HidInterface[]
        {
            new("a", 0x19f5, 0x2620, 0x43, 0, 1, 6, 9, 2, 0),
            new("b", 0x19f5, 0x2620, 0x43, 1, 1, 6, 20, 2, 0),
            new("c", 0x19f5, 0x2620, 0x43, 2, 1, 2, 6, 0, 0),
            new("d", 0x19f5, 0x2620, 0x43, 2, 1, 0x80, 3, 0, 0),
            new("e", 0x19f5, 0x2620, 0x43, 2, 0xc, 1, 3, 0, 0),
            new("f", 0x19f5, 0x2620, 0x43, 3, 1, 0, 65, 65, 0)
        };
        var device = new Endpoint(new("receiver", LinkKind.Receiver), "PRIVATE", DeviceKind.Keyboard, LinkState.Unknown,
            Interfaces: ports);
        var result = Read(Create(device));
        Assert.Contains("若产品名为 Node 75 LP Dongle", result);
        Assert.Contains("FF", result);
        Assert.Contains("不能确认真实型号", result);
        Assert.DoesNotContain("PRIVATE", result);
        Assert.DoesNotContain("FF", Read(Create(device with { Interfaces = ports[1..] })));
        Assert.DoesNotContain("FF", Read(Create(device with
            { Interfaces = ports.Select(i => i with { Revision = 0x44 }).ToArray() })));
        var cable = device with { Interfaces = [ports[5] with { Pid = 0x1030, Revision = 0x28 }] };
        Assert.Contains("同修订有线", Read(Create(cable)));
    }

    [Fact]
    public void RejectsPartialMultiDeviceOrOversizedInput()
    {
        var endpoint = HidReplay.At(0x046d, 0xc548);
        var ports = endpoint.Interfaces!;
        Assert.Null(Read(Create(endpoint with { Interfaces = Enumerable.Repeat(ports[0], 33).ToArray() })));
        Assert.Null(Read(Create(endpoint with { Interfaces = [ports[0], ports[1] with { Pid = 1 }] })));
        var valid = Create(endpoint);
        Assert.Null(Read(valid + new string(' ', ReportInspector.Limit)));
        Assert.Null(Read(valid[..^1]));
        var tree = JsonNode.Parse(valid)!;
        var devices = tree["devices"]!.AsArray();
        devices.Add(devices[0]!.DeepClone());
        Assert.Null(Read(tree.ToJsonString()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"schema\":1,\"devices\":{}}")]
    [InlineData("{\"schema\":1,\"schema\":2,\"devices\":[]}")]
    [InlineData("{\"schema\":1,\"devices\":[{\"connections\":[{}]}]}")]
    public void UnknownAndOrdinaryReportsAreRejected(string value) => Assert.Null(Read(value));
}
