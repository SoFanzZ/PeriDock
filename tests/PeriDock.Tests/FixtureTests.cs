using System.Text.Json;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class FixtureTests
{
    [Fact]
    public void SyntheticFixtureUsesProductionDecoderWithoutTransport()
    {
        using var file = GetType().Assembly.GetManifestResourceStream("PeriDock.Tests.Fixtures.compx.synthetic.json");
        Assert.NotNull(file);
        using var doc = JsonDocument.Parse(file);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schema").GetInt32());
        Assert.Equal("synthetic", root.GetProperty("provenance").GetString());
        Assert.Equal("compx", root.GetProperty("protocol").GetString());
        Assert.Equal("Battery", root.GetProperty("query").GetString());
        var cases = root.GetProperty("cases");
        Assert.True(cases.GetArrayLength() > 0);
        foreach (var test in cases.EnumerateArray())
        {
            var reply = Convert.FromHexString(test.GetProperty("replyHex").GetString()!);
            var observation = CompX.Decode(reply, DateTimeOffset.UnixEpoch);
            Assert.Equal(test.GetProperty("error").GetString(), observation.Error.ToString());
            if (observation.Error != Failure.None)
            {
                Assert.Empty(observation.Cells);
                continue;
            }
            var result = Assert.Single(observation.Cells);
            Assert.Equal(test.GetProperty("percent").GetInt32(), result.Percent);
            Assert.Equal(test.GetProperty("charge").GetString(), result.Charge.ToString());
        }
    }
}
