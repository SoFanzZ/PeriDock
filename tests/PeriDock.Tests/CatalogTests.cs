using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic, descriptor-only tests. Never enumerate or open HID devices here.
public sealed class CatalogTests
{
    private static HidInterface Make(HidProfile profile, HidShape shape, string key) =>
        new(key, profile.Vid, profile.Pid, profile.Revision ?? 1, shape.Interface ?? 1,
            shape.Page, shape.Usage, shape.Input ?? 0, shape.Output ?? 0, shape.Feature ?? 0)
            { DedicatedReport = shape.DedicatedReport };

    internal static Endpoint Fixture(HidProfile profile, string? name = null)
    {
        var ports = new List<HidInterface> { Make(profile, profile.Channel, "channel") };
        if (profile.Companion is { } companion) ports.Add(Make(profile, companion, "second"));
        if (profile.SecondRole is { } second) ports.Add(Make(profile, second, "third"));
        return new(new("usb", LinkKind.Usb), name ?? profile.Products[0], DeviceKind.Other,
            LinkState.Unknown, Interfaces: ports);
    }

    internal static Endpoint ApprovedFixture(HidProfile p)
    {
        bool keychron = p is { Vid: 0x3434, Pid: 0xd028 };
        var raw = Fixture(p, keychron ? "Keychron M6 8K" : null);
        var ports = raw.Interfaces!.ToList();
        var status = ports[0];
        if (p.Protocol == HidProtocol.RazerFeature)
        {
            ports[0] = status with { UnnumberedFeature = true, InputLength = status.Page == 1 ? 9 : 0 };
            if (status.Page == 12) ports.Add(Make(p, new(1, 2, 9, 0, 0, 0), "pointer"));
            return raw with { Interfaces = ports };
        }
        if (p.Protocol == HidProtocol.HidPlus && p.AutoReadCandidate)
        {
            ports[0] = status with { DedicatedReport = 0x11 };
            ports[1] = ports[1] with { DedicatedReport = 0x10 };
            if (p.Pid == 0xc54f)
            {
                ports.Add(Make(p, new(1, 2, 14, 0, 0, 0), "pointer"));
                ports.Add(Make(p, new(1, 6, 17, 2, 0, 1), "keyboard"));
                ports.Add(Make(p, new(12, 1, 5, 0, 0, 1), "media"));
            }
            else if (p.Link == LinkKind.Receiver)
                ports.Add(Make(p, new(1, 2, 8, 0, 0, 0), "pointer"));
            return raw with { Interfaces = ports };
        }
        if (p is { Vid: 0x3837, Pid: 0x4031 }) ports[0] = status with { CollectionNumber = 2 };
        else if (p.Reports is { } ids && ids.Input != ids.Output && p.AutoReadCandidate)
            ports[0] = status with { DirectionalReports = new(ids.Output, ids.Input) };
        else if (p.Reports is { } pair && pair.Output == pair.Input)
            ports[0] = status with { DedicatedReport = pair.Input };
        if (p.Link == LinkKind.Cable)
        {
            if (p.Protocol is HidProtocol.CounterBoard or HidProtocol.VgnBoard or HidProtocol.NuPhy)
                ports.Add(Make(p, new(1, 6, 9, 2, 0, 0), "keyboard"));
            if (p.Protocol == HidProtocol.NuPhy)
            {
                ports.Add(Make(p, new(1, 2, 8, 0, 0, 2), "pointer"));
                ports.Add(Make(p, new(12, 1, 3, 0, 0, 2), "media"));
                ports.Add(Make(p, new(1, 6, 16, 0, 0, 2), "aux"));
                ports.Add(Make(p, new(1, 0x80, 3, 0, 0, 2), "power"));
                ports.Add(Make(p, new(1, 12, 2, 0, 0, 2), "extra"));
            }
            if (p.Protocol == HidProtocol.ByV4)
            {
                ports.Add(Make(p, new(1, 6, 9, 2, 0, 1), "keyboard"));
                ports.Add(Make(p, new(0xff00, 1, 0, 0, 64, 3), "feature"));
            }
            if (p.Pid == 0xd048) ports.Add(Make(p, new(1, 2, 8, 0, 0, 0), "pointer"));
        }
        if (p.FamilyMatch && p.Kind == DeviceKind.Headset)
            ports.Add(Make(p, new(0x0b, 5, 9, 0, 0, 0), "headset"));
        else if ((p.FamilyMatch || p.InputQuery) && p.Kind == DeviceKind.Keyboard)
            ports.Add(Make(p, new(1, 6, 9, 2, 0, 0), "keyboard"));
        else if (keychron || p.FamilyMatch || p.Protocol == HidProtocol.DriverCore || AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Activity)
            ports.Add(Make(p, new(1, 2, 8, 0, 0, 0), "pointer"));
        return raw with { Interfaces = ports };
    }

    [Fact]
    public void OnlyTwoPreviouslyValidatedAtksBypassThePreviewGate()
    {
        var defaults = HidCatalog.Profiles.Where(p => !p.Preview).ToArray();
        Assert.Equal(2, defaults.Length);
        Assert.All(defaults, p =>
        {
            Assert.Equal(0x373b, p.Vid);
            Assert.Equal(HidProtocol.CompX, p.Protocol);
            Assert.True((p.Pid, p.Revision) is (0x1303, 0x0120) or (0x12f7, 0x0200));
        });
    }

    [Fact]
    public void AutomaticCandidatesRequireAnExplicitReviewAndASingleSafeStatusPath()
    {
        int listeners = 0, manual = 0, ninja = 0, pushes = 0, activity = 0, special = 0;
        int razer = 0, logitech = 0, families = 0;
        var receivers = new List<string>();
        var cables = new List<string>();
        var asus = new List<ushort>();
        foreach (var profile in HidCatalog.Profiles)
        {
            var raw = ApprovedFixture(profile);
            var ports = raw.Interfaces!;
            var first = ports[0];
            var endpoint = HidCatalog.Classify(raw);
            Assert.Equal(profile.Protocol.ToString(), endpoint.BatteryProtocol);
            Assert.True(profile.AutoReadCandidate == endpoint.AutoReadCandidate, $"{profile.Model} {profile.Link}");
            Assert.Equal(profile.Preview, endpoint.PreviewProtocol);
            if (!endpoint.AutoReadCandidate)
            {
                if (endpoint.PreviewProtocol) manual++;
                continue;
            }
            Assert.False((profile with { ReviewedForAutomatic = false }).AutoReadCandidate);
            Assert.True(endpoint.PreviewProtocol);
            if (endpoint.AutomaticTrigger != AutomaticReadTrigger.Push) Assert.False(endpoint.PollSensitive);
            Assert.False(endpoint.FixedReceiverRoles);
            if (profile.InputQuery)
            {
                Assert.Equal(LinkKind.Receiver, endpoint.Link);
                Assert.Equal(AutomaticReadTrigger.Activity, endpoint.AutomaticTrigger);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                Assert.False((profile with { Slots = 2 }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first] }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Name = "Unknown" }).AutoReadCandidate);
                if (profile.Reports.HasValue)
                    Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with
                        { DedicatedReport = null }, .. ports.Skip(1)] }).AutoReadCandidate);
                continue;
            }
            if (profile.FamilyMatch)
            {
                families++;
                Assert.Equal(profile.Link == LinkKind.Cable ? AutomaticReadTrigger.Poll : AutomaticReadTrigger.Activity,
                    endpoint.AutomaticTrigger);
                Assert.False(HidCatalog.Classify(raw with { Name = "Unknown" }).AutoReadCandidate);
                if (profile.Kind != DeviceKind.Headset)
                    Assert.False(HidCatalog.Classify(raw with { Interfaces = [first] }).AutoReadCandidate);
                else
                    Assert.False(HidCatalog.Classify(raw with { Interfaces = [first, ports[1] with { Page = 1, Usage = 2 }] }).AutoReadCandidate);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                Assert.False((profile with { Slots = 2 }).AutoReadCandidate);
                if (profile.Reports != null)
                    Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with
                        { DedicatedReport = null, DirectionalReports = null }, .. ports.Skip(1)] }).AutoReadCandidate);
                continue;
            }
            if (profile.Protocol is HidProtocol.RazerFeature or HidProtocol.HidPlus)
            {
                if (profile.Protocol == HidProtocol.RazerFeature) razer++;
                else logitech++;
                Assert.Equal(profile.Link == LinkKind.Receiver ? AutomaticReadTrigger.Activity : AutomaticReadTrigger.Poll,
                    endpoint.AutomaticTrigger);
                Assert.Equal(profile is { Protocol: HidProtocol.HidPlus, Link: LinkKind.Receiver } ? 1 : 0,
                    endpoint.ReceiverSlots);
                var sequence = HidCatalog.Match(endpoint)!;
                Assert.True(sequence.AutoReadCandidate, profile.Model);
                Assert.True(sequence.RequiresPreview);
                Assert.Equal(BatteryMethod.StatusSequence, endpoint.Method);
                foreach (var query in new[] { StatusQuery.Battery, StatusQuery.Charging, StatusQuery.ReceiverLink })
                    Assert.Throws<DeviceException>(() => HidCatalog.Request(sequence, query));
                Assert.False(HidCatalog.Classify(raw with { Name = "Unknown" }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { SystemPercent = 80 }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. ports, first with { HandleKey = "alias" }] }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with { DedicatedReport = null,
                    UnnumberedFeature = false }, .. ports.Skip(1)] }).AutoReadCandidate);
                continue;
            }
            Assert.Equal(0, endpoint.ReceiverSlots);
            Assert.True(first.Page >= 0xff00 || profile.Protocol == HidProtocol.NuPhy && NuPhyWh80.AllowsSource(profile, endpoint));
            bool push = endpoint.AutomaticTrigger == AutomaticReadTrigger.Push;
            var target = HidCatalog.Match(push ? endpoint with { ListenOnly = true } :
                endpoint with { AutomaticRead = endpoint.Link == LinkKind.Cable })!;
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            Assert.True(target.RequiresPreview);
            if (profile.Protocol == HidProtocol.Aula8K) Assert.NotNull(request.FollowUp);
            else Assert.Null(request.FollowUp);
            if (profile is { Protocol: HidProtocol.CompX, Link: LinkKind.Receiver })
                Assert.Equal((byte)8, HidCatalog.Request(target, StatusQuery.ReceiverLink).ExpectedReport);
            else Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
            Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
            Assert.False(HidCatalog.Classify(raw with { Name = "Unknown" }).AutoReadCandidate);
            Assert.False(HidCatalog.Classify(raw with { SystemPercent = 80 }).AutoReadCandidate);
            Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. raw.Interfaces!, first with { HandleKey = "alias" }] }).AutoReadCandidate);
            if (endpoint.ListenOnly || push)
            {
                if (push) pushes++;
                else listeners++;
                Assert.Equal(HidExchange.Listen, request.Exchange);
                Assert.Empty(request.Payload);
                continue;
            }
            if (target.Protocol == HidProtocol.DriverCore)
            {
                if (target.Link == LinkKind.Receiver) activity++;
                Assert.Equal(target.Link == LinkKind.Receiver ? AutomaticReadTrigger.Activity : AutomaticReadTrigger.Poll,
                    endpoint.AutomaticTrigger);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first] }).AutoReadCandidate);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                Assert.False((profile with { Slots = 1 }).AutoReadCandidate);
                Assert.Equal(HidExchange.Feature, request.Exchange);
                Assert.Equal(new FeatureReportLayout(0, 65), request.FeatureLayout);
                continue;
            }
            if (endpoint.AutomaticTrigger == AutomaticReadTrigger.Activity)
            {
                activity++;
                Assert.Equal(LinkKind.Receiver, target.Link);
                Assert.Equal(DeviceKind.Mouse, target.Kind);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. ports.SkipLast(1)] }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with { DedicatedReport = null },
                    .. ports.Skip(1)] }).AutoReadCandidate);
                Assert.False((profile with { Link = LinkKind.Cable }).AutoReadCandidate);
                Assert.False((profile with { Slots = 1 }).AutoReadCandidate);
                continue;
            }
            if (target.Link == LinkKind.Receiver)
            {
                receivers.Add(first.ProductId);
                Assert.Equal(DeviceKind.Mouse, target.Kind);
                Assert.Null(profile.Companion);
                Assert.False((profile with { Link = LinkKind.Cable }).AutoReadCandidate);
                Assert.False((profile with { Kind = DeviceKind.Keyboard }).AutoReadCandidate);
                Assert.False((profile with { Slots = 1 }).AutoReadCandidate);
            }
            else Assert.Equal(LinkKind.Cable, target.Link);
            if (target.Protocol == HidProtocol.NinjaStatus)
            {
                ninja++;
                if (target.Link == LinkKind.Cable)
                    Assert.True(first.ProductId is "1915:AE11" or "1915:AC11" or "1915:AC12" or "1915:AC13");
                else Assert.Equal("1915:AE1C", first.ProductId);
                Assert.Equal(HidExchange.Feature, request.Exchange);
                Assert.Equal(new FeatureReportLayout(5, 32, 4, 704), request.FeatureLayout);
                Assert.Equal(32, request.Payload.Length);
                if (target.Link == LinkKind.Cable) Assert.False((profile with { Link = LinkKind.Receiver }).AutoReadCandidate);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                Assert.False((profile with { Channel = profile.Channel with { Interface = null } }).AutoReadCandidate);
                continue;
            }
            if (target.Protocol is HidProtocol.Aurora or HidProtocol.NinjaPower)
            {
                Assert.Equal(HidExchange.Feature, request.Exchange);
                Assert.Equal(target.Protocol == HidProtocol.Aurora ? new FeatureReportLayout(0, 65) :
                    new FeatureReportLayout(6, 16), request.FeatureLayout);
                Assert.Equal(first.FeatureLength, request.Payload.Length);
                Assert.Equal(LinkKind.Cable, target.Link);
                continue;
            }
            if (target.Protocol is HidProtocol.CounterBoard or HidProtocol.VgnBoard or HidProtocol.ByV4 or
                HidProtocol.Evision or HidProtocol.Keychron8K or HidProtocol.VgnKc2 or HidProtocol.Haste2 or
                HidProtocol.Pulsefire or HidProtocol.Aerox or HidProtocol.RazerAudio or HidProtocol.NuPhy)
            {
                Assert.Equal(LinkKind.Cable, target.Link);
                Assert.True(HidCatalog.NeedsReportMetadata(first.Vid, first.Pid));
                Assert.Equal(profile.Reports!.Value.Output, request.Payload[0]);
                Assert.Equal(first.OutputLength, request.Payload.Length);
                Assert.Equal(first.InputLength, request.ReplyLength);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with { DedicatedReport = null,
                    DirectionalReports = null }, .. ports.Skip(1)] }).AutoReadCandidate);
                Assert.False((profile with { Link = LinkKind.Receiver }).AutoReadCandidate);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                continue;
            }
            Assert.Equal(HidExchange.Output, request.Exchange);
            Assert.True(HidCatalog.NeedsReportMetadata(first.Vid, first.Pid));
            if (target.Protocol == HidProtocol.RogDirect)
            {
                if (target.Link == LinkKind.Cable) asus.Add(first.Pid);
                Assert.Equal(0x0b05, first.Vid);
                Assert.Equal((byte)0, request.ExpectedReport);
                Assert.Equal((byte)0, first.DedicatedReport);
                Assert.Single(profile.Products);
                Assert.Equal(first.OutputLength, request.Payload.Length);
                Assert.Equal(0, request.Payload[0]);
                Assert.Equal(0x12, request.Payload[1]);
                Assert.Equal(profile.Kind == DeviceKind.Mouse ? 7 : 1, request.Payload[2]);
                Assert.False(request.Payload.AsSpan(3).ContainsAnyExcept((byte)0));
                if (target.Link == LinkKind.Cable) Assert.False((profile with { Link = LinkKind.Receiver }).AutoReadCandidate);
                Assert.False((profile with { Products = [.. profile.Products, "alias"] }).AutoReadCandidate);
                Assert.False((profile with { Channel = profile.Channel with { Interface = null } }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with { DedicatedReport = null }] }).AutoReadCandidate);
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first, first with { HandleKey = "shared", DedicatedReport = 1 }] }).AutoReadCandidate);
                continue;
            }
            if (target.Protocol is HidProtocol.MchoseInfo or HidProtocol.Retro87)
            {
                special++;
                Assert.False(HidCatalog.Classify(Fixture(profile)).AutoReadCandidate);
                continue;
            }
            cables.Add(first.ProductId);
            Assert.Equal((byte)8, request.ExpectedReport);
            Assert.Equal(HidProtocol.CompX, target.Protocol);
            Assert.Equal(17, request.Payload.Length);
            Assert.Equal(8, request.Payload[0]);
            Assert.Equal(4, request.Payload[1]);
            Assert.False(request.Payload.AsSpan(2, 14).ContainsAnyExcept((byte)0));
            Assert.Equal(0x49, request.Payload[16]);
            foreach (byte? report in new byte?[] { null, 0, 7, 9 })
            {
                var missing = HidCatalog.Classify(raw with { Interfaces = [first with { DedicatedReport = report }, .. ports.Skip(1)] });
                Assert.True(missing.PreviewProtocol);
                Assert.False(missing.AutoReadCandidate);
            }
        }
        Assert.Equal(803, families);
        Assert.Equal(159, listeners);
        Assert.Equal(34, HidCatalog.Profiles.Count(p => p.InputQuery));
        Assert.Equal((58, 23, 181), (razer, logitech, manual));
        Assert.Equal((5, 15, 18, 2), (ninja, pushes, activity, special));
        Assert.Equal(["0B05:18E5", "0B05:1979", "0B05:197F", "0B05:1A1A", "0B05:1A68", "0B05:1A72",
            "0B05:1A8D", "0B05:1A94", "0B05:1AF5", "0B05:1B0C", "0B05:1CD3", "1915:AE1C"],
            receivers.Order(StringComparer.Ordinal));
        Assert.Equal<ushort>([0x18e3, 0x1906, 0x193c, 0x1947, 0x195e, 0x1977, 0x197d, 0x1a18,
            0x1a57, 0x1a66, 0x1a70, 0x1a83, 0x1a92, 0x1aae, 0x1af3, 0x1b04, 0x1b0a, 0x1b16,
            0x1b3f, 0x1b63, 0x1b67, 0x1b78, 0x1c0c, 0x1c24, 0x1c69, 0x1cd5, 0x1cef, 0x1d4c], asus.Order());
        Assert.Equal(["3554:F50F", "3554:F511", "3554:F5F6", "373B:1015", "373B:10C7", "373B:11E4",
            "373B:1293", "373B:12A9", "3770:0100"],
            cables.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ADisambiguatedStatusSiblingStaysManualAndDiscoveryMetadataIsTransient()
    {
        var raw = Fixture(HidCatalog.Profiles.Single(p => p.Protocol == HidProtocol.RapooLegacy && p.Pid == 0x1205));
        var first = raw.Interfaces![0];
        var candidate = HidCatalog.Classify(raw);
        Assert.True(candidate.AutoReadCandidate);
        var shared = HidCatalog.Classify(raw with { Interfaces = [first,
            first with { HandleKey = "also", InputLength = 10, OutputLength = 10 }] });
        Assert.True(shared.ListenOnly);
        Assert.True(shared.PreviewProtocol);
        Assert.False(shared.AutoReadCandidate);
        var json = System.Text.Json.JsonSerializer.Serialize(candidate);
        Assert.DoesNotContain(nameof(Endpoint.AutoReadCandidate), json, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(Endpoint.BatteryProtocol), json, StringComparison.Ordinal);
        var changed = HidCatalog.Classify(candidate with { Name = "New product" });
        Assert.Null(changed.BatteryProtocol);
        Assert.False(changed.AutoReadCandidate);
    }

    [Fact]
    public void CatalogueCannotShadowAnotherProfileOrAuthorizeOrdinaryInputReads()
    {
        var signatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in HidCatalog.Profiles)
        {
            Assert.False(string.IsNullOrWhiteSpace(profile.Source));
            Assert.NotEmpty(profile.Products);
            Assert.True(profile.Channel.Page >= 0xff00 || profile.Protocol == HidProtocol.NuPhy &&
                profile.Channel is { Page: 1, Usage: 0, Interface: 1 } && profile.Pid == 0xa011 ||
                profile is { Protocol: HidProtocol.QuantumLegacy, Vid: 0x0ecb, Pid: 0x206b or 0x2115 or 0x205c or 0x2069,
                    Preview: true, AutoReadCandidate: false, Channel: { Page: 1, Usage: 0 or 1,
                        Interface: 3 or 5, Input: 0, Output: 0, Feature: 2 } } ||
                profile.Protocol == HidProtocol.Telink && profile.Vid == 0x248a &&
                profile.Channel is { Page: 0x008c, Usage: 1, Input: 33, Output: 33, Feature: 1001 } &&
                profile.Pid is 0xff41 or 0xff43 or 0xff4b or 0xff4c or 0xff4e ||
                profile.Protocol == HidProtocol.MchoseGlw && profile is { Vid: 0x3837, Pid: 0x2015, Link: LinkKind.Cable }
                && profile.Channel is { Page: 1, Usage: 0, Interface: 1, Input: 65, Output: 65, Feature: 0 } ||
                profile.Protocol == HidProtocol.RazerFeature && profile.Vid == 0x1532 && profile.Preview &&
                profile.Channel is { Feature: 91, Output: 0 } &&
                profile.Channel is { Page: 1, Usage: 2, Interface: 0 } or { Page: 0x0c, Usage: 1, Interface: 3 });
            Assert.NotEqual(Capability.None, profile.Capabilities);
            foreach (var product in profile.Products)
            {
                Assert.False(string.IsNullOrWhiteSpace(product));
                // An exact ID can serve two different protocol generations.
                // The fixtures must independently select exactly one rule.
                Assert.True(signatures.Add($"{profile.Vid}:{profile.Pid}:{profile.Revision}:{product}:{profile.Channel}"));
                var raw = Fixture(profile, product.ToLowerInvariant());
                var target = Assert.IsType<HidTarget>(HidCatalog.Match(raw));
                Assert.Equal(profile.Protocol, target.Protocol);
                Assert.Equal(profile.Model == "LunaFury TYPE33" ? "LunaFury " + product : profile.Model, target.Model);
                Assert.Equal(profile.Preview, target.RequiresPreview);
                Assert.Equal(profile.Capabilities, target.Capabilities);
                Assert.Equal("channel", target.Collection.HandleKey);
                Assert.Equal(profile.Link, target.Link);
                var endpoint = HidCatalog.Classify(raw);
                Assert.Equal(profile.Preview, endpoint.PreviewProtocol);
                Assert.Equal(profile.Preview ? UsbMatch.Preview : UsbMatch.VerifiedPath, endpoint.UsbMatch);
                Assert.Equal(target, HidCatalog.Match(endpoint));
                Assert.Null(endpoint.ConfirmedIdentity);
            }
        }
    }

    [Fact]
    public void NearMatchesNeverAuthorizeFallbackOrFirstDuplicate()
    {
        foreach (var profile in HidCatalog.Profiles)
        {
            var raw = Fixture(profile);
            Assert.Null(HidCatalog.Match(raw with { Name = "Unknown Upgrader" }));
            Assert.Null(HidCatalog.Match(raw with { Name = raw.Name + " firmware" }));
            Assert.Null(HidCatalog.Match(raw with { Key = new("ble", LinkKind.BluetoothLE) }));
            var ports = raw.Interfaces!;
            var wrongUsage = raw with { Interfaces = [ports[0] with { Page = 1, Usage = 6 }, .. ports.Skip(1)] };
            Assert.Null(HidCatalog.Match(wrongUsage, out var reason));
            Assert.Equal(UsbMatch.LayoutMismatch, reason);
            Assert.Null(HidCatalog.Match(raw with { Interfaces = [.. ports, ports[0] with { Revision = 0xffff }] }));
            foreach (var pipe in ports)
            {
                var ambiguous = raw with { Interfaces = [.. ports, pipe with { HandleKey = "ambiguous" }] };
                Assert.Null(HidCatalog.Match(ambiguous, out var conflict));
                Assert.Equal(UsbMatch.Ambiguous, conflict);
                Assert.Null(HidCatalog.Match(raw with { Interfaces = ports.Except([pipe]).ToArray() }));
            }
        }
    }
}
