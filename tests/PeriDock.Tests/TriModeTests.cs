using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic keyboards exercise grouping and routing independently of any vendor protocol.
public sealed class TriModeTests
{
    private static readonly Endpoint Bluetooth = new(new("ble", LinkKind.BluetoothLE),
        "Test keyboard", DeviceKind.Keyboard, LinkState.Online, Vendor.NuPhy);
    private static readonly Endpoint Radio = new(new("dongle", LinkKind.Receiver, 1),
        "Test dongle", DeviceKind.Keyboard, LinkState.Unknown, Vendor.NuPhy, Label: "Test receiver");
    private static readonly Endpoint Cable = new(new("wire", LinkKind.Cable),
        "Test keyboard", DeviceKind.Keyboard, LinkState.Unknown, Vendor.NuPhy, Label: "Test keyboard");
    private static readonly DeviceSettings Custom = new("工作键盘", Low: 35, ShowOnTaskbar: true,
        TaskbarColor: 0x4488AA, TaskbarRank: 2);
    private readonly Clock clock = new();

    private Observation Reading(Endpoint device) => Observation.Report(device.Link switch
    {
        LinkKind.BluetoothLE => clock.Cell(71, source: Origin.Gatt),
        LinkKind.Receiver => clock.Cell(65),
        LinkKind.Cable => clock.Cell(83, charge: ChargeState.Charging),
        _ => throw new InvalidOperationException()
    });

    private DeviceMonitor Start(Inventory inventory, Preferences preferences) =>
        new(inventory, [new TestBrand((device, _) => Task.FromResult(Reading(device)))], preferences, clock);

    private static Preferences Bound()
    {
        var preferences = new Preferences { Pinned = Bluetooth.Id };
        preferences.Devices[Bluetooth.Id] = Custom;
        foreach (var device in new[] { Bluetooth, Radio, Cable })
            preferences.Groups[device.Id] = Bluetooth.Id;
        return preferences;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviouslyBoundUsbBecomesWiredOnTheSameBusWithoutAddingAMode(bool blueIsOwner)
    {
        var prior = Cable with { Key = new(Cable.BusId, LinkKind.Usb), Label = null };
        var wire = Cable with { Connection = LinkState.Online,
            Interfaces = [new("keyboard", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        string oldOwner = blueIsOwner ? Bluetooth.Id : prior.Id;
        string owner = blueIsOwner ? Bluetooth.Id : wire.Id;
        var prefs = new Preferences { Pinned = oldOwner };
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = oldOwner;
        prefs.Devices[oldOwner] = Custom;
        prefs.KnownConnections[prior.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, null);
        prefs.Alerts[oldOwner + "/main"] = AlertSeverity.Low;
        prefs.PanelPositions[oldOwner] = new(Connected: 2);
        var inventory = new Inventory(prior);
        await using var monitor = new DeviceMonitor(inventory, [], prefs, clock);
        await monitor.RefreshAsync();
        inventory.Items = [wire];
        await monitor.RefreshAsync();
        var result = monitor.Settings;
        Assert.Equal(2, result.Groups.Count);
        Assert.Equal(owner, result.Groups[wire.Id]);
        Assert.Equal(owner, result.Groups[Bluetooth.Id]);
        Assert.Equal(owner, result.Pinned);
        Assert.Equal(Custom, result.For(owner));
        Assert.Equal(2, result.PanelPositions[owner].Connected);
        Assert.Equal(AlertSeverity.Low, result.Alerts[owner + "/main"]);
        Assert.False(result.KnownConnections.ContainsKey(prior.Id));
        Assert.Equal(wire.Label, result.KnownConnections[wire.Id].CableModel);
        Assert.Equal(2, Assert.Single(monitor.Snapshot()).BoundConnections.Count);
        await using var restarted = new DeviceMonitor(new Inventory(wire), [], result, clock);
        await restarted.RefreshAsync();
        var card = Assert.Single(restarted.Snapshot());
        Assert.True(card.Online);
        Assert.Null(card.Percent);
        Assert.Equal(Custom, card.Options);
        Assert.Equal(2, card.BoundConnections.Count);
        Assert.Empty(restarted.RememberedConnections());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResolvingUsbDuringTheUndoIntervalTracksTheSameDeviceOnBothSides(bool usbOwnsSettings)
    {
        var usb = Cable with { Key = new(Cable.BusId, LinkKind.Usb), Label = null };
        var wire = Cable with { Connection = LinkState.Online,
            Interfaces = [new("keyboard", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        var prefs = new Preferences { Pinned = usb.Id };
        prefs.Devices[usb.Id] = Custom;
        prefs.Devices[Bluetooth.Id] = new("蓝牙键盘", Low: 22);
        var inventory = new Inventory(usb, Bluetooth);
        await using var monitor = new DeviceMonitor(inventory, [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(usbOwnsSettings ? usb.Id : Bluetooth.Id, usbOwnsSettings ? Bluetooth.Id : usb.Id));
        clock.AdvanceSeconds(7);
        inventory.Items = [wire, Bluetooth];
        await monitor.RefreshAsync();
        var bound = Assert.Single(monitor.Snapshot());
        Assert.Equal(usbOwnsSettings ? wire.Id : Bluetooth.Id, bound.Id);
        Assert.True(bound.Pinned);
        Assert.True(monitor.TryUndoBinding(out _));
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.Equal(wire.Id, cards.Single(c => c.Pinned).Id);
        Assert.Equal(Custom, monitor.Settings.For(wire.Id));
        Assert.Equal(22, monitor.Settings.For(Bluetooth.Id).Low);
        Assert.DoesNotContain(usb.Id, monitor.Settings.Devices.Keys);
        Assert.Empty(monitor.Settings.Groups);
        Assert.Empty(monitor.RememberedConnections());
    }

    [Fact]
    public async Task UsbReclassificationNeverOverwritesAnIndependentProfileOrBindsByName()
    {
        var prior = new ChannelKey(Cable.BusId, LinkKind.Usb);
        var wire = Cable with { Connection = LinkState.Online,
            Interfaces = [new("keyboard", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        var other = wire with { Key = new("different-port", LinkKind.Cable) };
        var prefs = new Preferences();
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = Bluetooth.Id;
        prefs.Devices[Bluetooth.Id] = Custom;
        prefs.Devices[Cable.Id] = new("另一套配置");
        await using var monitor = new DeviceMonitor(new Inventory(wire, other), [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.Equal(prefs.Groups, monitor.Settings.Groups);
        Assert.Equal(prefs.Devices, monitor.Settings.Devices);
    }

    [Theory]
    [InlineData("identified", true)]
    [InlineData("bluetooth-first", true)]
    [InlineData("other-kind", false)]
    [InlineData("other-brand", false)]
    [InlineData("missing", false)]
    [InlineData("failed-scan", false)]
    [InlineData("other-bus", false)]
    [InlineData("needs-protocol", false)]
    [InlineData("unknown-vendor", false)]
    [InlineData("separate", false)]
    public async Task LegacyUsbGroupWithoutMetadataNeedsAnIdentifiedPeerAndCannotEnableReads(string scenario, bool migrate)
    {
        var bt = scenario switch
        {
            "other-kind" => Bluetooth with { Kind = DeviceKind.Mouse },
            "other-brand" => Bluetooth with { Vendor = Vendor.Atk },
            "unknown-vendor" => Bluetooth with { Vendor = Vendor.Other },
            _ => Bluetooth
        };
        string bus = new('A', 32);
        var old = new ChannelKey(bus, LinkKind.Usb).Id;
        var current = Radio with { Key = new(scenario == "other-bus" ? new('B', 32) : bus, LinkKind.Receiver, 1),
            UsbMatch = scenario == "needs-protocol" ? UsbMatch.Preview : UsbMatch.IdentificationOnly,
            PreviewProtocol = scenario == "needs-protocol", Interfaces = [new("usb", 1, 2, 1, 3, 1, 0, 65, 65, 0)] };
        var settings = new Preferences { Pinned = bt.Id };
        settings.Groups[old] = settings.Groups[bt.Id] = bt.Id;
        settings.Devices[bt.Id] = Custom;
        if (scenario == "separate") settings.PreviouslySeparate.Add(old);
        var inventory = new Inventory(scenario switch
        {
            "missing" => [current],
            "bluetooth-first" => [bt, current],
            _ => [current, bt]
        });
        if (scenario == "failed-scan") inventory.BluetoothError = Failure.SystemError;
        await using var monitor = new DeviceMonitor(inventory, [], settings, clock);
        await monitor.RefreshAsync();
        var actual = monitor.Settings;
        Assert.Equal(migrate, actual.Groups.ContainsKey(current.Id));
        Assert.NotEqual(migrate, actual.Groups.ContainsKey(old));
        Assert.Equal(Custom, actual.For(bt.Id));
        Assert.Empty(actual.ReadingChoices);
        if (migrate) Assert.Equal(2, Assert.Single(monitor.Snapshot()).BoundConnections.Count);
        Assert.All(monitor.Snapshot(), card => Assert.Null(card.Percent));
    }

    [Theory]
    [InlineData(DeviceKind.Mouse, Vendor.NuPhy)]
    [InlineData(DeviceKind.Keyboard, Vendor.Atk)]
    [InlineData(DeviceKind.Receiver, Vendor.NuPhy)]
    public async Task ANewWiredClassificationMustRespectTheOldUsbFunction(DeviceKind kind, Vendor vendor)
    {
        var old = new ChannelKey(Cable.BusId, LinkKind.Usb).Id;
        var settings = new Preferences();
        settings.Groups[Bluetooth.Id] = settings.Groups[old] = Bluetooth.Id;
        settings.KnownConnections[old] = new(kind, vendor, null);
        var cable = Cable with { Interfaces = [new("keyboard", 1, 2, 1, 0, 1, 6, 9, 2, 0)] };
        await using var monitor = new DeviceMonitor(new Inventory(cable), [], settings, clock);
        await monitor.RefreshAsync();
        Assert.Equal(Bluetooth.Id, monitor.Settings.Groups[old]);
        Assert.False(monitor.Settings.Groups.ContainsKey(cable.Id));
    }

    [Theory]
    [InlineData("new-port")]
    [InlineData("new-revision")]
    [InlineData("new-config")]
    [InlineData("old-level")]
    public async Task IncompleteUsbCannotPromoteAConflictIntoAnOldBinding(string conflict)
    {
        var prior = new ChannelKey(Radio.BusId, LinkKind.Usb);
        var partial = Radio with { Kind = DeviceKind.Receiver, Name = "partial", Label = null,
            UsbMatch = UsbMatch.LayoutMismatch, Interfaces = [new("only", 1, 2, 1, 0, 1, 6, 9, 0, 0)] };
        var known = Radio with { UsbMatch = UsbMatch.IdentificationOnly,
            ContainerHint = conflict == "new-port" ? "changed" : null,
            Interfaces = [new("radio", 1, 2, conflict == "new-revision" ? (ushort)2 : (ushort)1, 1, 0xff00, 1, 64, 64, 0)] };
        var prefs = new Preferences { Pinned = prior.Id };
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = prior.Id;
        prefs.KnownConnections[prior.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, null);
        prefs.Devices[prior.Id] = Custom;
        if (conflict == "new-config") prefs.Devices[Radio.Id] = new("独立配置");
        if (conflict == "old-level") prefs.Last[prior.Id] = [new(clock.Cell(11), clock.GetUtcNow())];
        var inventory = new Inventory(partial, Bluetooth);
        await using var monitor = new DeviceMonitor(inventory, [], prefs, clock);
        await monitor.RefreshAsync();
        inventory.Items = [known, Bluetooth];
        await monitor.RefreshAsync();
        Assert.Equal(prior.Id, monitor.Settings.Groups[Bluetooth.Id]);
        Assert.False(monitor.Settings.Groups.ContainsKey(Radio.Id));
        Assert.Equal(prior.Id, monitor.Settings.Pinned);
        Assert.Equal(Custom, monitor.Settings.For(prior.Id));
        Assert.All(monitor.Snapshot(), card => Assert.Null(card.Percent));
    }

    [Theory]
    [InlineData(UsbMatch.IdentificationOnly)]
    [InlineData(UsbMatch.Preview)]
    public async Task APartialFirstEnumerationDoesNotStrandAPreviouslyBoundUsbReceiver(UsbMatch recognition)
    {
        var prior = new ChannelKey(Radio.BusId, LinkKind.Usb);
        var partial = Radio with { Kind = DeviceKind.Receiver, Name = "partial", Label = null,
            UsbMatch = UsbMatch.LayoutMismatch, Interfaces = [new("only", 1, 2, 1, 0, 1, 6, 9, 0, 0)] };
        var known = Radio with { UsbMatch = recognition, PreviewProtocol = recognition == UsbMatch.Preview,
            Interfaces = [new("radio", 1, 2, 1, 1, 0xff00, 1, 64, 64, 0)] };
        var prefs = new Preferences { Pinned = prior.Id };
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = prior.Id;
        prefs.KnownConnections[prior.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, null);
        prefs.Devices[prior.Id] = Custom;
        var inventory = new Inventory(partial, Bluetooth);
        await using var monitor = new DeviceMonitor(inventory, [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.False(monitor.Settings.Groups.ContainsKey(Radio.Id));
        Assert.Equal(prior.Id, monitor.Settings.Pinned);
        inventory.Items = [known, Bluetooth];
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.True(card.Pinned);
        Assert.Equal(Custom, card.Options);
        Assert.Equal(2, card.BoundConnections.Count);
        Assert.Equal(Radio.Id, monitor.Settings.Groups[Bluetooth.Id]);
        Assert.False(monitor.Settings.Groups.ContainsKey(prior.Id));
        Assert.Empty(monitor.Settings.ReadingChoices);
    }

    [Theory]
    [InlineData(UsbMatch.IdentificationOnly)]
    [InlineData(UsbMatch.Preview)]
    public async Task PreviouslyBoundUsbRetainsSharedSettingsOnRecognitionAsSingleReceiver(UsbMatch recognition)
    {
        var prior = new ChannelKey(Radio.BusId, LinkKind.Usb);
        var known = Radio with { UsbMatch = recognition, PreviewProtocol = recognition == UsbMatch.Preview,
            Interfaces = [new("radio", 1, 2, 1, 1, 0xff00, 1, 64, 64, 0)] };
        var prefs = new Preferences { Pinned = prior.Id };
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = prior.Id;
        prefs.KnownConnections[prior.Id] = new(DeviceKind.Keyboard, Vendor.NuPhy, null);
        prefs.Devices[prior.Id] = Custom;
        await using var monitor = new DeviceMonitor(new Inventory(known, Bluetooth), [], prefs, clock);
        await monitor.RefreshAsync();
        var result = monitor.Settings;
        Assert.Equal(Radio.Id, result.Groups[Bluetooth.Id]);
        Assert.Equal(Radio.Id, result.Groups[Radio.Id]);
        Assert.Equal(Radio.Id, result.Pinned);
        Assert.Equal(Custom, result.For(Radio.Id));
        Assert.False(result.KnownConnections.ContainsKey(prior.Id));
        Assert.Equal(2, Assert.Single(monitor.Snapshot()).BoundConnections.Count);
    }

    [Theory]
    [InlineData(6, DeviceKind.Keyboard, false)]
    [InlineData(0, DeviceKind.Mouse, false)]
    [InlineData(0, DeviceKind.Keyboard, true)]
    public async Task ReclassificationNeverStealsBindingsAcrossSlotsRolesOrExistingChoices(int slots, DeviceKind kind, bool separate)
    {
        var prior = new ChannelKey(Radio.BusId, LinkKind.Usb);
        var known = Radio with { UsbMatch = UsbMatch.Preview, PreviewProtocol = true,
            ReceiverSlots = slots, Interfaces = [new("radio", 1, 2, 1, 1, 0xff00, 1, 64, 64, 0)] };
        var prefs = new Preferences { Pinned = prior.Id };
        prefs.Groups[Bluetooth.Id] = prefs.Groups[prior.Id] = prior.Id;
        prefs.KnownConnections[prior.Id] = new(kind, Vendor.NuPhy, null);
        prefs.Devices[prior.Id] = Custom;
        if (separate) prefs.PreviouslySeparate.Add(Radio.Id);
        await using var monitor = new DeviceMonitor(new Inventory(known), [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.Equal(prior.Id, monitor.Settings.Groups[Bluetooth.Id]);
        Assert.False(monitor.Settings.Groups.ContainsKey(Radio.Id));
        Assert.Equal(Custom, monitor.Settings.For(prior.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AddModesAcrossRestartsWithoutEverConnectingTwoAtOnce(bool radioFirst)
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-three-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            Endpoint[] order = radioFirst ? [Bluetooth, Radio, Cable] : [Bluetooth, Cable, Radio];
            for (int i = 0; i < order.Length; i++)
            {
                await using var monitor = Start(new Inventory(order[i]), store.Load().Value);
                monitor.SaveRequested += store.Save;
                await monitor.RefreshAsync();
                Assert.Equal(order[i].Id, Assert.Single(monitor.Snapshot()).Id);
                if (i == 0)
                {
                    monitor.Configure(Bluetooth.Id, Custom);
                    monitor.Pin(Bluetooth.Id);
                }
                else
                {
                    var saved = Assert.Single(monitor.RememberedConnections());
                    Assert.Equal(Bluetooth.Id, saved.Id);
                    Assert.Equal(Custom, saved.Options);
                    Assert.Null(saved.Percent);
                    Assert.True(monitor.TryMerge(saved.Id, order[i].Id, saved.Options));
                    await monitor.RefreshAsync();
                }
                Assert.Empty(monitor.RememberedConnections());
                var card = Assert.Single(monitor.Snapshot());
                Assert.Equal(i, card.UndiscoveredChannels);
                Assert.Equal(Bluetooth.Id, card.Id);
                Assert.True(card.Pinned);
                Assert.Equal(Custom, card.Options);
                Assert.Equal(order[i].Link, Assert.Single(TaskbarDevices.Select([card], false)).Link);
            }

            foreach (var device in order)
            {
                await using var monitor = Start(new Inventory(device), store.Load().Value);
                await monitor.RefreshAsync();
                var card = Assert.Single(monitor.Snapshot());
                Assert.Equal(3, card.BoundConnections.Count);
                Assert.Equal(2, card.UndiscoveredChannels);
                Assert.Equal(device.Id, Assert.Single(card.BoundConnections, c => c.Discovered).Id);
                Assert.Equal(device.Id, Assert.Single(card.BoundConnections, c => c.Active).Id);
                Assert.All(card.BoundConnections, c => Assert.True(c.CanDetach));
                var tile = Assert.Single(TaskbarDevices.Select([card], false));
                Assert.Equal(Bluetooth.Id, tile.Id);
                Assert.Equal(Custom.TaskbarColor, tile.TaskbarColor);
                Assert.Equal(device.Link, tile.Link);
                Assert.Equal(device == Cable, tile.Charging);
                Assert.Equal(Assert.Single(Reading(device).Cells).Percent, tile.Percent);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UndoRestoresWholeOfflineGroupAndNeverReplaysTelemetry(bool manual)
    {
        var p = Bound();
        string owner = manual ? "manual-" + Guid.NewGuid().ToString("N") : Bluetooth.Id;
        p = p with { Pinned = owner };
        p.Devices.Remove(Bluetooth.Id);
        p.Devices[owner] = Custom;
        p.Groups.Remove(Cable.Id);
        p.Groups[Bluetooth.Id] = p.Groups[Radio.Id] = owner;
        p.Last[Bluetooth.Id] = [new(clock.Cell(57, source: Origin.Gatt), clock.GetUtcNow())];
        p.Last[Radio.Id] = [new(clock.Cell(12), clock.GetUtcNow())];
        p.PanelPositions[owner] = new(2, 7, 4);
        p.Alerts[owner + "/main"] = AlertSeverity.Low;
        await using var m = Start(new Inventory(Cable), p);
        await m.RefreshAsync();
        Assert.True(m.TryMerge(Cable.Id, owner, new("临时设置", Low: 42)));
        await m.RefreshAsync();
        Assert.Equal(83, Assert.Single(m.Snapshot()).Percent);
        var last = m.Settings.Last[Cable.Id];
        m.SetTheme(ColorTheme.Iris);
        clock.AdjustClock(120);
        clock.AdvanceSeconds(29);
        Assert.True(m.TryUndoBinding(out var review));
        Assert.Null(review);
        Assert.False(m.TryUndoBinding(out _));
        var restored = m.Settings;
        Assert.Equal(p.Groups, restored.Groups);
        Assert.Equal(p.Devices, restored.Devices);
        Assert.Equal(p.PanelPositions, restored.PanelPositions);
        Assert.Equal(owner, restored.Pinned);
        Assert.Equal(AlertSeverity.Low, restored.Alerts[owner + "/main"]);
        Assert.Equal(ColorTheme.Iris, restored.Theme);
        Assert.Equal(last, restored.Last[Cable.Id]);
        Assert.Null(Assert.Single(m.Snapshot()).Percent);
        var saved = Assert.Single(m.RememberedConnections());
        Assert.Equal(Custom, saved.Options);
        Assert.Null(saved.Percent);
        Assert.Equal(2, saved.BoundConnections.Count);
    }

    [Fact]
    public async Task UndoAsksAgainAfterEachEditAndPreservesUnrelatedChanges()
    {
        var other = Radio with { Key = new("second", LinkKind.Receiver) };
        await using var m = Start(new Inventory(Radio, Cable, other), new());
        await m.RefreshAsync();
        m.Configure(Radio.Id, Custom);
        Assert.True(m.TryMerge(Radio.Id, Cable.Id));
        var changed = Custom with { Low = 33 };
        m.Configure(Radio.Id, changed);
        m.Configure(other.Id, new("独立"));
        m.Pin(other.Id);
        Assert.False(m.TryUndoBinding(out var first));
        Assert.NotNull(first);
        Assert.Equal(Custom, first.Original);
        Assert.Equal(changed, first.Current);
        m.Configure(Radio.Id, changed with { TaskbarColor = 0 });
        Assert.False(m.TryUndoBinding(out var second, first));
        Assert.NotNull(second);
        Assert.Equal(0, second.Current.TaskbarColor);
        Assert.True(m.TryUndoBinding(out _, second));
        Assert.Equal(Custom, m.Settings.For(Radio.Id));
        Assert.Equal("独立", m.Settings.For(other.Id).Alias);
        Assert.Equal(other.Id, m.Settings.Pinned);
        Assert.Empty(m.Settings.Groups);
    }

    [Theory]
    [InlineData("expiry")]
    [InlineData("split")]
    [InlineData("cancel")]
    [InlineData("newer")]
    public async Task OldUndoDoesNotOverrideSubsequentTopology(string action)
    {
        await using var m = Start(new Inventory(Radio, Cable, Bluetooth), new());
        await m.RefreshAsync();
        Assert.True(m.TryMerge(Cable.Id, Radio.Id));
        switch (action)
        {
            case "expiry": clock.AdjustClock(-60); clock.AdvanceSeconds(30); break;
            case "split": m.Split(Cable.Id); break;
            case "cancel": m.ForgetBindingUndo(); break;
            case "newer":
                Assert.True(m.TryMerge(Cable.Id, Bluetooth.Id));
                Assert.True(m.TryUndoBinding(out _));
                Assert.Equal(2, m.Settings.Groups.Count);
                break;
        }
        var before = m.Settings;
        Assert.False(m.TryUndoBinding(out var review));
        Assert.Null(review);
        Assert.Equal(before.Groups, m.Settings.Groups);
    }

    [Fact]
    public async Task ChoosingANewPrimaryMovesTheWholeOfflineGroupAndPreservesItsPin()
    {
        var prefs = Bound();
        prefs.Groups.Remove(Cable.Id);
        prefs.Last[Bluetooth.Id] = [new(clock.Cell(60, source: Origin.Gatt), clock.GetUtcNow())];
        prefs.Last[Radio.Id] = [new(clock.Cell(61), clock.GetUtcNow())];
        var replacement = new DeviceSettings("新设置", ShowOnTaskbar: true, Low: 40);
        await using var monitor = Start(new Inventory(Cable), prefs);
        await monitor.RefreshAsync();
        var saved = Assert.Single(monitor.RememberedConnections());
        Assert.True(saved.CanSplit);
        Assert.True(monitor.TryMerge(Cable.Id, saved.Id, replacement));
        await using var restart = Start(new Inventory(Bluetooth, Radio, Cable), monitor.Settings);
        await restart.RefreshAsync();
        var merged = Assert.Single(restart.Snapshot());
        Assert.Equal(Cable.Id, merged.Id);
        Assert.True(merged.Pinned);
        Assert.Equal(replacement, merged.Options);
        Assert.Equal(3, merged.BoundConnections.Count);
        var tile = Assert.Single(TaskbarDevices.Select([merged], false));
        Assert.Equal(LinkKind.Cable, tile.Link);
        Assert.True(tile.Charging);
    }

    [Theory]
    [InlineData(LinkKind.BluetoothLE, true)]
    [InlineData(LinkKind.BluetoothLE, false)]
    [InlineData(LinkKind.Receiver, true)]
    [InlineData(LinkKind.Receiver, false)]
    [InlineData(LinkKind.Cable, true)]
    [InlineData(LinkKind.Cable, false)]
    public async Task DetachOnlyTheRequestedModeIncludingAnAbsentOrPrimaryMode(LinkKind mode, bool present)
    {
        var all = new[] { Bluetooth, Radio, Cable };
        var removed = all.Single(d => d.Link == mode);
        var available = present ? removed : all.First(d => d != removed);
        await using var monitor = Start(new Inventory(available), Bound());
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(present, Assert.Single(card.BoundConnections, c => c.Id == removed.Id).Discovered);
        Assert.False(monitor.TryDetach(card.Id, "unrelated"));
        Assert.False(monitor.TryDetach("unrelated", removed.Id));
        Assert.True(monitor.TryDetach(card.Id, removed.Id));
        Assert.False(monitor.TryDetach(card.Id, removed.Id));

        await using var restart = Start(new Inventory(all), monitor.Settings);
        await restart.RefreshAsync();
        var cards = restart.Snapshot();
        Assert.Equal(2, cards.Count);
        var kept = Assert.Single(cards, c => c.CanSplit);
        Assert.Equal(2, kept.BoundConnections.Count);
        Assert.DoesNotContain(kept.BoundConnections, c => c.Id == removed.Id);
        Assert.Equal(Custom, kept.Options);
        Assert.True(kept.Pinned);
        Assert.Equal(kept.Id, Assert.Single(TaskbarDevices.Select(cards, false)).Id);
        var separate = Assert.Single(cards, c => !c.CanSplit);
        Assert.Equal(removed.Id, separate.Device.Id);
        Assert.False(separate.Pinned);
        Assert.False(separate.Options.ShowOnTaskbar);
    }

    [Fact]
    public async Task RemovingPrimaryProtectsBothRemainingConfigurationsUntilFullSplit()
    {
        var prefs = Bound();
        prefs.Devices[Cable.Id] = new("有线配置", Low: 15);
        prefs.Devices[Radio.Id] = new("无线配置", Low: 25);
        prefs.PanelPositions[Bluetooth.Id] = new(Connected: 3);
        prefs.Alerts[Bluetooth.Id + "/main"] = AlertSeverity.Low;
        // Keep the latch live for the ownership test. A real 83% recovery
        // now rearms immediately, even if the UI has not refreshed yet.
        await using var monitor = new DeviceMonitor(new Inventory(Cable),
            [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(18))))], prefs, clock);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryDetach(Bluetooth.Id, Bluetooth.Id));
        var retained = Assert.Single(monitor.Snapshot());
        Assert.Equal(Custom, retained.Options);
        Assert.True(retained.Pinned);
        Assert.Equal(3, monitor.Settings.PanelPositions[retained.Id].Connected);
        Assert.Equal(AlertSeverity.Low, monitor.Settings.Alerts[retained.Id + "/main"]);
        await using var restart = Start(new Inventory(Cable, Radio), monitor.Settings);
        await restart.RefreshAsync();
        restart.Split(retained.Id);
        var restored = restart.Settings;
        Assert.Equal(prefs.For(Cable.Id), restored.For(Cable.Id));
        Assert.Equal(prefs.For(Radio.Id), restored.For(Radio.Id));
        Assert.DoesNotContain(retained.Id, restored.Devices.Keys);
        Assert.DoesNotContain(retained.Id, restored.PanelPositions.Keys);
        Assert.Empty(restored.Alerts);
        Assert.Single(restart.Snapshot(), c => c.Pinned);
    }

    [Fact]
    public async Task SplitAllEvenWithTwoAbsentAndKeepAnotherKeyboardOfTheSameModelIndependent()
    {
        var other = Cable with { Key = new("another", LinkKind.Cable) };
        await using var monitor = Start(new Inventory(Cable, other), Bound());
        await monitor.RefreshAsync();
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.False(Assert.Single(cards, c => c.Id == other.Id).CanSplit);
        Assert.False(monitor.TryDetach(Bluetooth.Id, other.Id));
        monitor.Split(Bluetooth.Id);
        await using var restart = Start(new Inventory(Bluetooth, Radio, Cable, other), monitor.Settings);
        await restart.RefreshAsync();
        var independent = restart.Snapshot();
        Assert.Equal(4, independent.Count);
        Assert.All(independent, c => Assert.False(c.CanSplit));
        Assert.Equal(Bluetooth.Id, Assert.Single(TaskbarDevices.Select(independent, false)).Id);
    }

    [Theory]
    [InlineData(Failure.Disconnected)]
    [InlineData(Failure.Unsupported)]
    [InlineData(Failure.Timeout)]
    public async Task IdleReceiverCannotReplaceBluetoothOrBorrowItsLastReading(Failure error)
    {
        var inventory = new Inventory(Radio, Bluetooth);
        var adapter = new TestBrand((device, _) => Task.FromResult(device == Radio
            ? Observation.Fault(error, error == Failure.Disconnected ? LinkState.Offline : LinkState.Unknown)
            : Reading(device)));
        var prefs = Bound();
        prefs.Last[Cable.Id] = [new(clock.Cell(93, charge: ChargeState.Charging), clock.GetUtcNow())];
        await using var monitor = new DeviceMonitor(inventory, [adapter], prefs, clock);
        await monitor.RefreshAsync();
        var tile = Assert.Single(TaskbarDevices.Select(monitor.Snapshot(), false));
        Assert.Equal(LinkKind.BluetoothLE, tile.Link);
        Assert.Equal(71, tile.Percent);
        Assert.False(tile.Charging);
        inventory.Items = [Radio];
        await monitor.RefreshAsync(true);
        var idle = Assert.Single(monitor.Snapshot());
        Assert.Null(idle.Percent);
        Assert.Null(idle.ConfirmedBattery);
        Assert.Equal(PanelGroup.Disconnected, idle.PanelGroup);
        Assert.Empty(TaskbarDevices.Select([idle], false));
        Assert.Empty(monitor.RememberedConnections());
    }
}
