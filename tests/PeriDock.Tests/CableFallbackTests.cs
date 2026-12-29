using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Fictional dual-channel descriptor and replies. No claim that the fixture model exposes both.
public sealed class CableFallbackTests
{
    private static Endpoint Dual()
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x373b && p.Pid == 0x1015);
        var raw = CatalogTests.Fixture(profile);
        var port = raw.Interfaces![0] with { DedicatedReport = 8 };
        var battery = new HidInterface("independent", port.Vid, port.Pid, port.Revision, 2, 1, 2, 7, 0, 3)
            { BatteryFeature = new(4, 0, 8, 0, 100, true) };
        return HidCatalog.Classify(raw with
        {
            Key = new(new string('D', 32), LinkKind.Usb), ContainerHint = new string('B', 32),
            Interfaces = [port, battery, raw.Interfaces[1]]
        });
    }

    private sealed class Transport : IStatusTransport, IStandardBatteryReader
    {
        public List<string> Calls { get; } = [];
        public Failure CatalogFault = Failure.Unsupported;
        public Failure StandardFault;
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            Calls.Add("catalog");
            if (CatalogFault != Failure.None) throw new DeviceException(CatalogFault);
            return Task.FromResult<ReadOnlyMemory<byte>>(PreviewProtocolTests.CompXFrame(4, 71, 0));
        }
        public BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token)
        {
            Calls.Add("standard");
            Assert.Equal("independent", StandardBatteryAdapter.Select(endpoint)?.HandleKey);
            if (StandardFault != Failure.None) throw new DeviceException(StandardFault);
            return new(73);
        }
    }

    [Fact]
    public async Task FallbackSurvivesRestartButCannotGrantPermissionOrFollowAnotherContainer()
    {
        var d = Dual();
        Assert.True(d.AutoReadCandidate);
        Assert.Null(StandardBatteryAdapter.Select(d));
        var clock = new Clock();
        var transport = new Transport();
        async Task<Preferences> Run(Endpoint device, Preferences settings, int? expected)
        {
            await using var inventory = new Inventory { Items = [device] };
            await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(transport, clock)],
                settings, clock, automaticReadReady: () => true);
            await monitor.RefreshAsync();
            Assert.Equal(expected, Assert.Single(monitor.Snapshot()).Percent);
            return monitor.Settings;
        }
        var saved = await Run(d, new(), 73);
        Assert.Equal(["catalog", "standard"], transport.Calls);
        var last = Assert.Single(saved.Last[d.Id]);
        Assert.Equal(Origin.StandardHid, last.Value.Source);
        Assert.Equal(64, last.StandardCableFingerprint?.Length);
        Assert.Empty(saved.ReadingChoices);
        var folder = Directory.CreateTempSubdirectory("PeriDock-cable-");
        try
        {
            var store = new JsonSettings(folder.FullName);
            store.Save(saved);
            var loaded = store.Load();
            Assert.Equal(LoadStatus.Loaded, loaded.Status);
            saved = loaded.Value;
        }
        finally { folder.Delete(true); }
        transport.Calls.Clear();
        clock.Advance(300);
        await Run(d, saved, 73);
        Assert.Equal(["standard"], transport.Calls);
        transport.Calls.Clear();
        await Run(d, saved with { AutomaticReading = false }, null);
        Assert.Empty(transport.Calls);
        var remembered = saved with { ReadingChoices = new() { [d.Id] = new(last.StandardCableFingerprint!, true) } };
        await Run(d, remembered, 73);
        Assert.Equal(["standard"], transport.Calls);
        transport.Calls.Clear();
        await Run(d, remembered with { AutomaticReading = false }, null);
        Assert.Equal(["catalog"], transport.Calls);
        transport.Calls.Clear();
        await Run(d with { ContainerHint = new string('E', 32) }, saved, 73);
        Assert.Equal(["catalog", "standard"], transport.Calls);
    }

    [Theory]
    [InlineData(Failure.Busy)]
    [InlineData(Failure.Disconnected)]
    [InlineData(Failure.InvalidReport)]
    [InlineData(Failure.Timeout)]
    [InlineData(Failure.AccessDenied)]
    [InlineData(Failure.SystemError)]
    [InlineData(Failure.PreviewDisabled)]
    public async Task NeverRetryAnUnsafeFailure(Failure error)
    {
        var io = new Transport { CatalogFault = error };
        await using var adapter = new HidBatteryAdapter(io, new Clock());
        var observation = await adapter.ReadAsync(Dual() with { CablePlan = CableReadPlan.CatalogFirst }, default);
        Assert.Equal(error, observation.Error);
        Assert.Equal(["catalog"], io.Calls);
    }

    [Fact]
    public async Task SameBudgetReverseFallbackAndConflictingLayouts()
    {
        var d = Dual() with { CablePlan = CableReadPlan.StandardFirst };
        var io = new Transport { CatalogFault = Failure.None, StandardFault = Failure.Unavailable };
        await using var adapter = new HidBatteryAdapter(io, new Clock());
        var report = await adapter.ReadAsync(d, default);
        Assert.Equal(["standard", "catalog"], io.Calls);
        Assert.Equal(71, Assert.Single(report.Cells).Percent);
        var ports = d.Interfaces!;
        foreach (var changed in new[]
        {
            d with { CablePlan = CableReadPlan.CatalogOnly }, d with { AutoReadCandidate = false },
            d with { UsbProperty = UsbBatteryProperty.Conflicting }, d with { PollSensitive = true },
            d with { Interfaces = [.. ports, ports[1] with { HandleKey = "extra" }] },
            d with { Interfaces = [ports[0], ports[1] with { HandleKey = ports[0].HandleKey }, ports[2]] },
            d with { Interfaces = [ports[0], ports[1] with { HandleKey = ports[2].HandleKey }, ports[2]] },
            d with { Interfaces = [ports[0], ports[1] with { Usage = 6 }, ports[2]] },
            d with { Interfaces = [ports[0], ports[1] with { BatteryProductKey = "other" }, ports[2]] }
        })
        {
            io.Calls.Clear();
            await adapter.ReadAsync(changed, default);
            Assert.DoesNotContain("standard", io.Calls);
        }
    }
}
