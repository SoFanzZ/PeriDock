using System.Text;
using System.Text.Json.Nodes;
using PeriDock.Adapters.Hid;

namespace PeriDock.Tests;

public sealed class RuleReviewTests
{
    private static readonly string[] SampleNames = ["listen", "legacy", "headset", "keyboard", "status"];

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
    [InlineData("headset")]
    [InlineData("legacy")]
    [InlineData("keyboard")]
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
    public void EveryAdvertisedTemplateCanReplayItsOwnFrameAndRejectsChanges()
    {
        var catalog = JsonNode.Parse(RuleReview.TemplateList())!.AsArray();
        var keys = new HashSet<string>();
        var samples = SampleNames
            .Select(name => JsonNode.Parse(Read(name))!.AsObject())
            .ToDictionary(r => r["protocol"]!.ToString(), StringComparer.Ordinal);
        Assert.Equal(samples.Keys.Order(), catalog.Select(e => e!["protocol"]!.ToString()).Distinct().Order());
        foreach (var item in catalog)
        {
            var entry = item!.AsObject();
            string family = entry["protocol"]!.ToString();
            var proposal = samples[family].DeepClone().AsObject();
            foreach (string name in new[] { "vid", "templatePid", "link" }) proposal[name] = entry[name]!.DeepClone();
            var key = string.Join("/", family, entry["vid"], entry["templatePid"], entry["link"]);
            Assert.True(keys.Add(key), key);
            var template = Assert.Single(HidCatalog.Profiles, p => p.Protocol.ToString() == family &&
                p.Link.ToString() == entry["link"]!.ToString() && p.Vid.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) == entry["vid"]!.ToString() &&
                p.Pid.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) == entry["templatePid"]!.ToString());
            Assert.Null(template.Companion);
            Assert.Null(template.SecondRole);
            Assert.True(template.Preview);
            Assert.Equal(0, template.Slots);
            Assert.Equal(entry["frameBytes"]!.GetValue<int>() * 2, proposal["positive"]!["report"]!.ToString().Length);
            foreach (var field in entry["collection"]!.AsObject())
                if (field.Value != null) proposal["collection"]![field.Key] = field.Value.DeepClone();
            if (family == "RapooVt")
            {
                // The wired identity inside a VT report is checked even for a receiver.
                var bytes = Convert.FromHexString(proposal["positive"]!["report"]!.ToString());
                bytes[1] = (byte)(template.Link == PeriDock.Core.LinkKind.Cable ? 2 : 0);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(13), template.StatusProduct!.Value);
                proposal["positive"]!["report"] = Convert.ToHexString(bytes);
                bytes[8] = 101;
                proposal["invalidReport"] = Convert.ToHexString(bytes);
            }
            var result = Inspect(proposal.ToJsonString());
            Assert.True(result == RuleVerdict.Accepted, $"{key} returned {result}");
            proposal["positive"]!["percent"] = 101;
            Assert.Equal(RuleVerdict.Replay, Inspect(proposal.ToJsonString()));
            proposal["collection"]!["page"] = "0001";
            Assert.Equal(RuleVerdict.Layout, Inspect(proposal.ToJsonString()));
        }
        Assert.Equal(HidCatalog.Profiles.Count(p => BatteryProtocols.Find(p.Protocol)?.ReplayBytes > 0), keys.Count);
    }

    [Fact]
    public void ByV4CableReplaysOnlyItsCompiledReportAndCannotImportPermissions()
    {
        var rule = JsonNode.Parse(Read("keyboard"))!.AsObject();
        rule["templatePid"] = "200B";
        rule["link"] = "Cable";
        rule["collection"]!["number"] = 3;
        Assert.Equal(RuleVerdict.Accepted, Inspect(rule.ToJsonString()));
        rule["collection"]!["reports"] = new JsonObject { ["input"] = 9, ["output"] = 9 };
        Assert.Equal(RuleVerdict.Malformed, Inspect(rule.ToJsonString()));
        rule["collection"]!.AsObject().Remove("reports");
        rule["automatic"] = true;
        Assert.Equal(RuleVerdict.Malformed, Inspect(rule.ToJsonString()));
        rule.Remove("automatic");
        var frame = Convert.FromHexString(rule["positive"]!["report"]!.ToString());
        frame[0]--;
        frame[^1]++; // Preserve the checksum to isolate the report-ID check.
        rule["positive"]!["report"] = Convert.ToHexString(frame);
        Assert.Equal(RuleVerdict.Replay, Inspect(rule.ToJsonString()));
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
    [InlineData("headset")]
    [InlineData("legacy")]
    [InlineData("keyboard")]
    public void BothRepliesMustBeCheckedByTheExistingDecoder(string sample)
    {
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["percent"] = 58, sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["charge"] = "Charging", sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["invalidReport"] = "BAD", sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["invalidReport"] = r["positive"]!["report"]!.DeepClone(), sample));
        Assert.Equal(RuleVerdict.Replay, Modify(r => r["positive"]!["report"] = r["invalidReport"]!.DeepClone(), sample));
    }
}
