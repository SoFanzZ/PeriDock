using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BatteryProtocolTests
{
    [Fact]
    public void RegisteredSourcesDriveRequestsAndOptionalExplanations()
    {
        foreach (var profile in BatteryProtocols.Profiles())
        {
            var plan = Assert.IsType<StatusProtocol>(BatteryProtocols.Find(profile.Protocol));
            var basis = CatalogTests.Fixture(profile);
            var raw = basis with { Interfaces = [basis.Interfaces![0] with { HandleKey = "private-pipe" }] };
            var endpoint = HidCatalog.Classify(raw);
            var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
            Assert.Equal(plan.Method, endpoint.Method);
            Assert.Equal(UsbMatch.Preview, HidCatalog.ReviewProfile(raw, profile));
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            Assert.Equal(plan.Method == BatteryMethod.PassiveReport, endpoint.ListenOnly);
            Assert.Equal(endpoint.ListenOnly, request.Exchange == HidExchange.Listen);
            Assert.Equal(endpoint.ListenOnly, request.Payload.Length == 0);
            if (endpoint.ListenOnly)
            {
                Assert.Null(request.FollowUp);
                Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
            }
            var channel = new ChannelView(endpoint, LinkState.Unknown, Failure.PreviewDisabled, [], [], false);
            var card = Assert.Single(DeviceLayout.Cards([channel], new()));
            string Report(bool include) => DiagnosticReport.Create([card], new(10, 0), Failure.None,
                Failure.None, DateTimeOffset.UnixEpoch, includeHardware: include);
            Assert.DoesNotContain("batteryMethod", Report(false), StringComparison.Ordinal);
            Assert.Contains(plan.Method.ToString(), Report(true), StringComparison.Ordinal);
            Assert.DoesNotContain("private-pipe", Report(true), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NewRevisionCanBeReplayedWithoutChangingRunningCatalogOrPermission()
    {
        var known = HidCatalog.Profiles.First(p => p.Protocol == HidProtocol.NinjaStatus);
        var profile = known with
        {
            Pid = 0xfffe, Revision = 95, Products = ["Offline Fixture"], Model = "Offline Fixture",
            ReviewedForAutomatic = false
        };
        var raw = CatalogTests.Fixture(profile);
        var collection = raw.Interfaces![0];
        Assert.False(profile.AutoReadCandidate);
        Assert.Equal(UsbMatch.Preview, HidCatalog.ReviewProfile(raw, profile));
        Assert.Equal(UsbMatch.LayoutMismatch, HidCatalog.ReviewProfile(raw, profile with { Pid = 0xfffd }));
        Assert.Equal(UsbMatch.LayoutMismatch, HidCatalog.ReviewProfile(raw, profile with { Vid = 0xfffd }));
        Assert.Equal(UsbMatch.LayoutMismatch, HidCatalog.ReviewProfile(raw with
            { Interfaces = [collection with { Revision = 96 }] }, profile));
        Assert.Equal(UsbMatch.LayoutMismatch, HidCatalog.ReviewProfile(raw with
            { Interfaces = [collection with { Interface = 6 }] }, profile));
        Assert.Equal(UsbMatch.Ambiguous, HidCatalog.ReviewProfile(raw with
            { Interfaces = [collection, collection with { HandleKey = "duplicate" }] }, profile));
        Assert.Null(HidCatalog.Match(raw));
        Assert.NotNull(HidCatalog.Match(CatalogTests.Fixture(known)));
    }

    [Theory]
    [InlineData(0x1030, 0x0028)]
    [InlineData(0x2620, 0x0043)]
    public void ARefusedRevisionCannotAcquireAVendorCommandFromAnotherProtocol(int pid, int revision)
    {
        var known = HidCatalog.Profiles.First(p => p.Protocol == HidProtocol.NinjaStatus);
        var blocked = known with { Vid = 0x19f5, Pid = (ushort)pid, Revision = (ushort)revision };
        var raw = CatalogTests.Fixture(blocked);
        Assert.Equal(UsbMatch.Unknown, HidCatalog.ReviewProfile(raw, blocked));
        var target = HidCatalog.Match(CatalogTests.Fixture(known))! with { Collection = raw.Interfaces![0] };
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Battery));
        Assert.True(BatteryProtocols.RestrictedIdentity(blocked.Vid, blocked.Pid));
        Assert.False(BatteryProtocols.RefusedRevision(0x19f5, 0xa011, 0x0116));
    }

    [Fact]
    public void StandardFeatureDecoderPreservesTierAndRejectsUnsupportedSignals()
    {
        var plan = BatteryProtocols.Standard;
        var feature = new BatteryFeature(2, 0, 8, 0, 4, true);
        var result = plan.Decode(feature, new(3), DateTimeOffset.UnixEpoch);
        var cell = Assert.Single(result.Cells);
        Assert.Null(cell.Percent);
        Assert.NotNull(cell.Tier);
        Assert.Equal(Origin.StandardHid, cell.Source);
        Assert.Empty(plan.Decode(feature, new(5), DateTimeOffset.UnixEpoch).Cells);
        Assert.Empty(plan.Decode(feature, new(3, BatterySignals.Full), DateTimeOffset.UnixEpoch).Cells);
    }
}
