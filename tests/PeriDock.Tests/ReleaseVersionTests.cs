using PeriDock.Application.Updates;

namespace PeriDock.Tests;

public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PublicBetaDoesNotReplaceTheStableChannel(bool prerelease)
    {
        var stable = new ReleaseInfo("v1.2.0", false, false);
        var beta = new ReleaseInfo("v2.0.0-beta.1", prerelease, false);
        var next = new ReleaseInfo("v2.0.0-beta.2", true, false);
        var final = new ReleaseInfo("v2.0.0", false, false);
        Assert.Same(stable, ReleaseSelector.Select("1.2.0", [beta, stable])?.Release);
        Assert.Null(ReleaseSelector.Select("1.2.0", [beta]));
        Assert.Equal(VersionRelation.Current, ReleaseSelector.Select("2.0.0-beta.1", [stable, beta])?.Relation);
        Assert.Same(next, ReleaseSelector.Select("2.0.0-beta.1", [next, beta, stable])?.Release);
        Assert.Same(final, ReleaseSelector.Select("2.0.0-beta.1", [next, final, beta])?.Release);
    }

    [Theory]
    [InlineData("0.4.0-preview.9", "v0.4.0-preview.10", VersionRelation.NewerAvailable)]
    [InlineData("0.4.0-preview.6", "v0.4.0-preview.2", VersionRelation.LocalNewer)]
    [InlineData("0.4.0-preview.6+abc", "v0.4.0-preview.6+007.X", VersionRelation.Current)]
    [InlineData("0.4.0-preview.6", "v0.4.0", VersionRelation.NewerAvailable)]
    [InlineData("v1.0.0", "V1.0.0+build-alpha.5", VersionRelation.Current)]
    [InlineData("1.9.10", "1.10.0", VersionRelation.NewerAvailable)]
    [InlineData("1.0.0", "0.999.999", VersionRelation.LocalNewer)]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1", VersionRelation.NewerAvailable)]
    [InlineData("1.0.0-alpha.1", "1.0.0-alpha.beta", VersionRelation.NewerAvailable)]
    [InlineData("1.0.0-rc.1", "1.0.0-beta.11", VersionRelation.LocalNewer)]
    [InlineData("1.0.0-A", "1.0.0-a", VersionRelation.NewerAvailable)]
    [InlineData("1.0.0-alpha-1", "1.0.0-alpha-10", VersionRelation.NewerAvailable)]
    [InlineData("1.0.0-99999999999999999999", "1.0.0-100000000000000000000", VersionRelation.NewerAvailable)]
    public void UsesSemanticVersionPrecedence(string local, string tag, VersionRelation expected)
    {
        var release = new ReleaseInfo(tag, false, false);
        var result = ReleaseSelector.Select(local, [release]);
        Assert.NotNull(result);
        Assert.Equal(expected, result.Relation);
        Assert.Same(release, result.Release);
    }

    [Fact]
    public void TakesHighestEligibleVersionRegardlessOfOrderAndRetainsAssets()
    {
        var stable = new ReleaseInfo("v1.2.0", false, false)
        {
            Assets = [new("package.zip", null, 2048)]
        };
        var preview = new ReleaseInfo("v1.3.0-preview.10", true, false);
        ReleaseInfo[] releases =
        [
            new("v1.3.0-preview.1", false, false), stable, new("v1.3.0", false, true),
            new("v1.2.1", true, false), preview, new("latest", false, false), new("v1.0.0", false, false)
        ];

        Assert.Same(stable, ReleaseSelector.Select("1.1.0", releases)?.Release);
        Assert.Same(preview, ReleaseSelector.Select("1.1.0-preview.1", releases)?.Release);
        Assert.Same(stable, ReleaseSelector.Select("1.2.0-preview.9", [stable, new("1.2.0-rc.1", true, false)])?.Release);
    }

    [Fact]
    public void NoMatchingReleaseDoesNotImplyCurrent()
    {
        Assert.Null(ReleaseSelector.Select("1.0.0", []));
        Assert.Null(ReleaseSelector.Select("1.0.0",
            [new("2.0.0-preview.1", false, false), new("2.0.0", true, false), new("3.0.0", false, true)]));
        Assert.Null(ReleaseSelector.Select("1.0.0", [new("1.0.0+" + new string('x', 128), false, false)]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("01.2.3")]
    [InlineData("1.02.3")]
    [InlineData("1.2.03")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3-preview.01")]
    [InlineData("1.2.3-preview..1")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3+x+y")]
    [InlineData("1.2.3+abc..def")]
    [InlineData("1.2.3+国")]
    [InlineData("1.2.3-１")]
    [InlineData("1.2.3+tag/../path")]
    [InlineData("1.2.3+tag%2f")]
    [InlineData("1.2.3?file=a")]
    [InlineData("1.2.3+tag#anchor")]
    [InlineData("1.2.3\n")]
    public void RejectsMalformedOrUnsafeVersions(string tag)
    {
        Assert.Null(ReleaseSelector.Select("0.1.0-preview.1", [new(tag, false, false)]));
        Assert.Throws<ArgumentException>(() => ReleaseSelector.Select(tag, []));
    }
}
