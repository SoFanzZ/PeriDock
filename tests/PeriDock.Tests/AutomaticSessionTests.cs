using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Test the scheduler and setting lifetime independently of the vendor transcripts.
public sealed class AutomaticSessionTests
{
    private static readonly string Owner = new('D', 32);
    private static Endpoint Device(HidProfile p) => HidCatalog.Classify(CatalogTests.ApprovedFixture(p) with
    {
        Key = new(new string('A', 32), LinkKind.Usb), ContainerHint = new string('B', 32)
    });

    private static Endpoint Lightspeed() => Device(HidCatalog.Profiles.Single(p => p.Pid == 0xc539 && p.Vid == 0x046d));

    [Theory]
    [InlineData(0x1532, 0xc1, true)]
    [InlineData(0x1532, 0xc1, false)]
    [InlineData(0x046d, 0xc09b, true)]
    [InlineData(0x046d, 0xc09b, false)]
    public async Task NewMetadataKeepsExactExistingChoicesButNeverTransfersThemToAnotherContainer(
        ushort vid, ushort pid, bool enabled)
    {
        var device = Device(HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid));
        var before = device with
        {
            AutoReadCandidate = false, AutomaticTrigger = AutomaticReadTrigger.Poll,
            Interfaces = device.Interfaces!.Select(p => p with { DedicatedReport = null,
                PointerReport = null, UnnumberedFeature = false }).ToArray()
        };
        var clock = new Clock();
        var options = new Preferences();
        await using (var old = new DeviceMonitor(new Inventory(before), [], options, clock, automaticReadReady: () => true))
        {
            await old.RefreshAsync();
            var action = PreviewIntent.From(Assert.Single(old.Snapshot())) with { Remember = true };
            Assert.NotNull(old.ApplyPreview(action));
            if (!enabled) old.SetPreview(device.Id, false);
            options = old.Settings;
        }
        foreach (bool changed in new[] { false, true })
        {
            var next = changed ? device with { ContainerHint = new string('C', 32) } : device;
            await using var current = new DeviceMonitor(new Inventory(next), [new TestBrand((_, _) =>
                Task.FromResult(Observation.Report(clock.Cell(62))))], options, clock, automaticReadReady: () => true);
            await current.RefreshAsync();
            var active = Assert.Single(current.Snapshot()).Active;
            Assert.Equal(changed ? ReadingMode.Protected : enabled ? ReadingMode.Remembered : ReadingMode.Disabled,
                active.ReadingMode);
        }
    }

    [Fact]
    public async Task SecondaryRazerPointerCannotAuthorizeAQuery()
    {
        var d = Device(HidCatalog.Profiles.Single(p => p.Vid == 0x1532 && p.Pid == 0xc1));
        var main = d.Interfaces![0] with { PointerReport = 0 };
        var secondary = main with { HandleKey = "macro", FeatureLength = 0, Interface = 1, PointerReport = 10,
            CollectionNumber = 2, UnnumberedFeature = false };
        var device = HidCatalog.Classify(d with { Interfaces = [secondary, main] });
        Assert.True(device.AutoReadCandidate);
        var clock = new Clock();
        int calls = 0;
        var adapter = new TestBrand((_, _) => { calls++; return Task.FromResult(Observation.Report(clock.Cell(46))); });
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var target = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.Equal(main.HandleKey, target.InterfaceKey);
        Assert.False(monitor.RequestReceiverWake(target with { InterfaceKey = "macro" }));
        Assert.Equal(0, calls);
        await MoveMouse(monitor, clock);
        Assert.Equal(1, calls);
    }

    private static async Task MoveMouse(DeviceMonitor monitor, Clock clock)
    {
        var target = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.Equal(DeviceKind.Mouse, target.Kind);
        Assert.False(monitor.RequestReceiverWake(target with { Kind = DeviceKind.Keyboard }));
        Assert.False(monitor.RequestReceiverWake(target with { InterfaceKey = "unrelated" }));
        Assert.False(monitor.RequestReceiverWake(target, 3000));
        Assert.True(monitor.RequestReceiverWake(target));
        Assert.False(monitor.RequestReceiverWake(target));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
    }

    [Fact]
    public async Task AllTypedReceiversStaySilentAcrossRefreshAndIdleThenReadOncePerFreshMovement()
    {
        var receivers = HidCatalog.Profiles.Where(p => p.Link == LinkKind.Receiver && p.AutoReadCandidate &&
            p.Protocol is HidProtocol.RazerFeature or HidProtocol.HidPlus).ToArray();
        Assert.Equal(42, receivers.Length);
        foreach (var profile in receivers)
        {
            var d = Device(profile);
            var clock = new Clock();
            var reads = new List<Endpoint>();
            var adapter = new TestBrand((e, _) =>
            {
                reads.Add(e);
                var report = Observation.Report(clock.Cell(61));
                return Task.FromResult(e.ReceiverSlots == 1 ? report with
                    { BindingToken = Owner, ReportedKind = DeviceKind.Mouse } : report);
            });
            await using var monitor = new DeviceMonitor(new Inventory(d), [adapter], new(), clock, automaticReadReady: () => true);
            await monitor.RefreshAsync(true);
            clock.Advance(60);
            await monitor.RefreshAsync(true);
            await monitor.CheckReceiverLinksAsync(true);
            Assert.Empty(reads);
            await MoveMouse(monitor, clock);
            Assert.True(Assert.Single(reads) is { AutomaticRead: true, RespondingToInput: true });
            Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
            Assert.Equal(TimeSpan.FromMinutes(profile.Protocol == HidProtocol.HidPlus ? 5 : 3),
                monitor.NextReceiverCheckDelay());
            await monitor.RefreshAsync(true);
            Assert.Empty(monitor.ReceiverActivityTargets());
            clock.Advance(30);
            await monitor.CheckReceiverLinksAsync(false);
            await monitor.RefreshAsync(true);
            Assert.Single(reads);
            await MoveMouse(monitor, clock);
            Assert.Equal(2, reads.Count);
            Assert.Equal(d.ReceiverSlots == 1 ? Owner : null, reads[1].Key.Child);
        }
    }

    [Fact]
    public async Task OptOutBelongsToReceiverEvenAfterFirstMouseIsIdentified()
    {
        var d = Lightspeed();
        var clock = new Clock();
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(62)) with
            { BindingToken = Owner, ReportedKind = DeviceKind.Mouse }));
        Preferences saved;
        await using (var monitor = new DeviceMonitor(new Inventory(d), [adapter], new(), clock, automaticReadReady: () => true))
        {
            await monitor.RefreshAsync();
            await MoveMouse(monitor, clock);
            var card = Assert.Single(monitor.Snapshot());
            Assert.Equal(Owner, card.Device.Key.Child);
            Assert.Equal(62, card.Percent);
            Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(card)));
            saved = monitor.Settings;
            Assert.False(saved.ReadingChoices[d.Id].Enabled);
            Assert.DoesNotContain(card.Device.Id, saved.ReadingChoices.Keys);
            Assert.Equal(Owner, saved.Bindings[d.Id]);
        }
        await using var restarted = new DeviceMonitor(new Inventory(d), [adapter], saved, clock, automaticReadReady: () => true);
        await restarted.RefreshAsync(true);
        Assert.Empty(restarted.ReceiverActivityTargets());
        Assert.Equal(ReadingMode.Disabled, Assert.Single(restarted.Snapshot()).Active.ReadingMode);
    }

    [Theory]
    [InlineData(true, DeviceKind.Keyboard)]
    [InlineData(false, DeviceKind.Mouse)]
    [InlineData(true, DeviceKind.Mouse)]
    public async Task MissingWrongOrReplacedOwnerCannotInheritHistory(bool identified, DeviceKind kind)
    {
        var d = Lightspeed();
        var clock = new Clock();
        var saved = new Preferences();
        if (identified && kind == DeviceKind.Mouse) saved.Bindings[d.Id] = new string('E', 32);
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(81)) with
            { BindingToken = identified ? Owner : null, ReportedKind = kind }));
        await using var monitor = new DeviceMonitor(new Inventory(d), [adapter], saved, clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        await MoveMouse(monitor, clock);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Null(card.Percent);
        Assert.Equal(ReadingMode.Protected, card.Active.ReadingMode);
        Assert.Empty(monitor.Settings.Last);
        Assert.NotEqual(Owner, monitor.Settings.Bindings.GetValueOrDefault(d.Id));
        Assert.True(monitor.Settings.ReadingChoices[d.Id].Protected);
    }
}
