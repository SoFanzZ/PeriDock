using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Adapters.Hid;

namespace PeriDock.Tests;

public sealed class RuleReviewTests
{
    private static string Read(string sample)
    {
        using var input = typeof(RuleReviewTests).Assembly.GetManifestResourceStream($"RuleSamples.{sample}.json")!;
        using var reader = new StreamReader(input);
        return reader.ReadToEnd();
    }

    private static RuleVerdict Inspect(string text)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return RuleReview.Inspect(input);
    }

    private static RuleVerdict Modify(Action<JsonObject> change, string sample = "status")
    {
        var rule = JsonNode.Parse(Read(sample))!.AsObject();
        change(rule);
        return Inspect(rule.ToJsonString());
    }

    [Theory]
    [InlineData("status")]
    [InlineData("listen")]
    public void CanReviewAnotherRevisionWithoutInstallingIt(string sample)
    {
        var initial = HidCatalog.Profiles.ToArray();
        Assert.Equal(RuleVerdict.Accepted, Inspect(Read(sample)));
        Assert.Equal(RuleVerdict.Accepted, Modify(r => r["revision"] = "9003", sample));
        Assert.Equal(RuleVerdict.Accepted, Modify(r => r["version"] = 2, sample));
        Assert.Equal(initial, HidCatalog.Profiles);
        Assert.DoesNotContain(initial, p => p.Model.StartsWith("Synthetic ", StringComparison.Ordinal));
    }

    [Fact]
    public void RefusesPermissionEscalationAtAnyLevelOrUndeclaredCode()
    {
        Assert.Equal(RuleVerdict.Malformed, Inspect(Read("rejected")));
        foreach (string name in new[] { "source", "script", "automatic", "rawCommand", "url", "path", "permissions" })
        {
            Assert.Equal(RuleVerdict.Malformed, Modify(r => r[name] = "untrusted"));
            Assert.Equal(RuleVerdict.Malformed, Modify(r => r["collection"]![name] = true));
            Assert.Equal(RuleVerdict.Malformed, Modify(r => r["positive"]![name] = "untrusted"));
        }
        Assert.Equal(RuleVerdict.Malformed, Inspect(Read("status").Replace("{", "{\"schema\":1,", StringComparison.Ordinal)));
        Assert.Equal(RuleVerdict.Malformed, Modify(r => r.Remove("revision")));
        Assert.Equal(RuleVerdict.Malformed, Modify(r => r["collection"] = null));
        Assert.Equal(RuleVerdict.Malformed, Modify(r => r["positive"]!["charge"] = null));
        Assert.Equal(RuleVerdict.Malformed, Modify(r => r["name"] = null));
        Assert.Equal(RuleVerdict.Malformed, Inspect("null"));
        Assert.Equal(RuleVerdict.Malformed, Inspect(new string('[', 8) + new string(']', 8)));
        Assert.Equal(RuleVerdict.Malformed, Inspect(Read("status") + new string(' ', RuleReview.Limit)));
    }

    [Fact]
    public void RequiresAReviewedFamilyAndRejectsKnownCollisionsAndRefusedHardware()
    {
        Assert.Equal(RuleVerdict.Version, Modify(r => r["schema"] = 2));
        Assert.Equal(RuleVerdict.Version, Modify(r => r["behavior"] = 2));
        Assert.Equal(RuleVerdict.Version, Modify(r => r["version"] = 0));
        Assert.Equal(RuleVerdict.Template, Modify(r => r["protocol"] = "NinjaPower"));
        Assert.Equal(RuleVerdict.Template, Modify(r => r["protocol"] = "5"));
        Assert.Equal(RuleVerdict.Template, Modify(r => r["link"] = "Cable"));
        Assert.Equal(RuleVerdict.Template, Modify(r => r["vid"] = "0001"));
        Assert.Equal(RuleVerdict.Conflict, Modify(r => r["pid"] = "AE1C"));
        foreach (var pid in new[] { "1030", "2620", "3247" })
            Assert.Equal(RuleVerdict.Reserved, Modify(r => { r["vid"] = "19F5"; r["pid"] = pid; }));
        Assert.Equal(RuleVerdict.Identity, Modify(r => r["name"] = "private\r\nrow"));
        Assert.Equal(RuleVerdict.Identity, Modify(r => r["evidence"] = "../report"));
        Assert.Equal(RuleVerdict.Malformed, Modify(r => r["vid"] = "abcd."));
        Assert.Equal(RuleVerdict.Layout, Modify(r => r["collection"]!["number"] = 2));
        Assert.Equal(RuleVerdict.Layout, Modify(r => r["collection"]!["page"] = "0001"));
        Assert.Equal(RuleVerdict.Layout, Modify(r => r["collection"]!["feature"] = 703));
        Assert.Equal(RuleVerdict.Layout, Modify(r => r["collection"]!["input"] = -1, "listen"));
    }

    [Theory]
    [InlineData("status")]
    [InlineData("listen")]
    public void BothRepliesMustBeCheckedByTheExistingDecoder(string sample)
    {
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["percent"] = 58, sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["charge"] = "Charging", sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["invalidReport"] = "BAD", sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["invalidReport"] = r["positive"]!["report"]!.DeepClone(), sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["report"] = r["invalidReport"]!.DeepClone(), sample));
    }
}
