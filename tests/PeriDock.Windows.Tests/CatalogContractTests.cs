using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Exercises the discovery/transport boundary using only in-memory descriptors.
public sealed partial class CatalogContractTests
{
    private static HidInterface Port(HidProfile p, string id, HidShape s) =>
        new(id, p.Vid, p.Pid, p.Revision ?? 1, s.Interface ?? 2, s.Page, s.Usage,
            s.Input ?? 0, s.Output ?? 0, s.Feature ?? 0) { DedicatedReport = s.DedicatedReport };

    [Fact]
    public void CompositeProductsUseTheStatusChannelsOwnNameInEitherOrder()
    {
        foreach (var p in HidCatalog.Profiles)
        {
            var port = Port(p, "status", p.Channel);
            // 0001:0004 (joystick) specifically rules out a Retro 87. Use its
            // published mouse companion for the positive case instead.
            // Audio receivers must not be part of a joystick/mouse composite.
            var extra = Port(p, "ordinary", RadioHeadsets.RequiresAudioSource(p.Protocol, p.Vid) ?
                new(12, 1, 3, 0, 0, 0) : p.Protocol == HidProtocol.Retro87 ?
                new(1, 2, 6, 0, 0, 0) : new(1, 4, 17, 0, 0, 0));
            var ports = new List<HidInterface> { extra, port };
            if (p.Companion is { } companion) ports.Add(Port(p, "second", companion));
            if (p.SecondRole is { } other) ports.Add(Port(p, "third", other));
            var array = ports.ToArray();
            const string generic = "Composite Device";
            var named = array.Select(i => (i, i == port ? p.Products[0] : generic)).ToArray();
            Assert.Equal(p.Products[0], HidInventory.SelectProduct(array, named));
            Assert.Equal(p.Products[0], HidInventory.SelectProduct(array, named.Reverse()));
            string wrong = HidInventory.SelectProduct(array, [(extra, p.Products[0]), (port, generic)]);
            var endpoint = new Endpoint(new("test", LinkKind.Usb), wrong, DeviceKind.Other, LinkState.Unknown,
                Interfaces: array);
            Assert.Null(HidCatalog.Match(endpoint));
            Assert.Equal(generic, HidInventory.SelectProduct(array, [(extra, generic), (port, "")]));
        }
    }

    [Fact]
    public void EveryRuleFitsItsOwnWindowsReportAndRejectsUnrelatedCommands()
    {
        foreach (var profile in HidCatalog.Profiles)
        {
            var collection = Port(profile, "status", profile.Channel);
            if (profile.Protocol is HidProtocol.QuantumUsb or HidProtocol.QuantumRadio)
                collection = collection with { DirectionalReports = new(0x87, 0x86) };
            var ports = new List<HidInterface> { collection };
            if (profile.Companion is { } companion) ports.Add(Port(profile, "sibling", companion));
            if (profile.SecondRole is { } role) ports.Add(Port(profile, "alternate", role));
            var device = HidCatalog.Classify(new(new("test", LinkKind.Usb), profile.Products[0], DeviceKind.Other,
                LinkState.Unknown, Interfaces: ports));
            var target = HidCatalog.Match(device)!;
            if (profile.Protocol is HidProtocol.RazerAudio or HidProtocol.RogAudio or HidProtocol.CloudClassic or HidProtocol.NinjaPower)
            {
                var charge = HidCatalog.Request(target, StatusQuery.Charging);
                Assert.True(WindowsHid.Fits(collection, charge), profile.Model);
                Assert.False(charge.IsReply(ReadOnlyMemory<byte>.Empty));
                if (target.Reports is { } reports) Assert.Equal(reports.Output, charge.Payload[0]);
            }
            else Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
            if (profile.Protocol is HidProtocol.HidPlus or HidProtocol.HidPlusAudio or HidProtocol.RazerFeature)
            {
                Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Battery));
                continue;
            }
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            var power = target.PortFor(StatusQuery.Battery);
            Assert.True(WindowsHid.Fits(power, request), profile.Model);
            Assert.Equal(HidCatalog.IsListenOnly(profile.Protocol), device.ListenOnly);
            Assert.False(request.IsReply(ReadOnlyMemory<byte>.Empty));
            if (power.DedicatedReport.HasValue)
                Assert.Equal(power.DedicatedReport, request.ExpectedReport);
            if (device.ListenOnly)
            {
                Assert.Empty(request.Payload);
                Assert.Equal(HidExchange.Listen, request.Exchange);
                Assert.Null(request.FollowUp);
            }
            if (target.Protocol is HidProtocol.QuantumUsb or HidProtocol.QuantumRadio)
            {
                Assert.Equal(0x88, request.Payload[0]);
                Assert.Equal(QuantumStatus.Reports, target.Reports);
            }
            else if (target.Reports is { } ids && request.Exchange != HidExchange.Listen)
                Assert.Equal(ids.Output, request.Payload[0]);
            if (target.Link == LinkKind.Receiver && target.Protocol is HidProtocol.CompX or HidProtocol.CompXControl or
                HidProtocol.RogReceiver or HidProtocol.NinjaPower)
                Assert.True(WindowsHid.Fits(collection, HidCatalog.Request(target, StatusQuery.ReceiverLink)));
            else Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        }
    }
}
