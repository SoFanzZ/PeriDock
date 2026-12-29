using System.Text.Json;
using System.Windows;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Discovery;
using static PeriDock.Windows.Discovery.BluetoothInventory;

namespace PeriDock.Windows.Tests;

public sealed class BluetoothDiscoveryFallbackTests
{
    private const string Id = "Bluetooth#Bluetooth01:02:03:04:05:06-12:34:56:78:9A:BC";
    private const string Remote = "123456789ABC";
    private static readonly Guid Container = Guid.NewGuid();
    private static readonly Node Root = DescribeNode(@"BTHENUM\DEV_123456789ABC\7&0", Container)! with
        { Connected = true, RootName = "通勤耳机" };
    private static readonly Node Audio = DescribeNode(
        @"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2014\7&0&123456789ABC_C000", Container)!;
    private static Dictionary<string, object> Props => new() { [AepContainer] = Container };

    [Theory]
    [InlineData(Id, Remote)]
    [InlineData("BluetoothLE#BluetoothLE01:02:03:04:05:06-12:34:56:78:9a:bc", Remote)]
    [InlineData("Bluetooth#Bluetooth01:02:03:04:05:06-FF:FF:FF:FF:FF:FF", null)]
    [InlineData("12:34:56:78:9A:BC", null)]
    [InlineData(Id + "extra", null)]
    public void OnlyExtractTheRemoteAddressFromStructuredIds(string id, string? expected) =>
        Assert.Equal(expected, RemoteAddress(id, null, out _));

    [Fact]
    public void ContradictoryAddressesCannotBorrowAContainerOrAcceptABroadcast()
    {
        var props = Props;
        props[IsConnected] = true;
        props["System.Devices.Aep.DeviceAddress"] = "AA:BB:CC:DD:EE:FF";
        var connected = Resolve(Id, "AirPods Pro", false, props, new([Root, Audio, new(null, Container, 83)], Failure.None));
        Assert.Null(connected.RadioHint);
        Assert.Null(connected.SystemPercent);
        Assert.Null(connected.ContainerHint);
        Assert.False(IEarbudBatterySource.CanRead(connected));
        Assert.Equal(LinkState.Online, connected.Connection);
    }

    [Fact]
    public void RenamedHeadsetUsesRemoteServiceAndHasNoPersistedRadioId()
    {
        var endpoint = Resolve(Id, "通勤", false, Props, new([Root, Audio, new(null, Container, 73)], Failure.None));
        Assert.Equal("通勤", endpoint.Name);
        Assert.Equal(DeviceKind.Headset, endpoint.Kind);
        Assert.Equal<ushort?>(0x2014, endpoint.AppleModel);
        Assert.Equal(73, endpoint.SystemPercent);
        Assert.Equal(LinkState.Online, endpoint.Connection);
        Assert.Equal(RadioHint(Remote), endpoint.RadioHint);
        string json = JsonSerializer.Serialize(endpoint);
        Assert.DoesNotContain(Remote, json);
        Assert.DoesNotContain("RadioHint", json);
        Assert.DoesNotContain("AppleModel", json);
        Assert.False(endpoint.SameHardware(endpoint with { AppleModel = 0x200e }));
    }

    [Fact]
    public void RootAndModelNamesAreFallbacksAndEndpointOfflineWins()
    {
        var props = Props;
        props[IsConnected] = false;
        props[ModelName] = "Bluetooth Keyboard";
        var keyboard = Resolve("opaque", "办公", false, props, new([Root], Failure.None));
        Assert.Equal(LinkState.Offline, keyboard.Connection);
        Assert.Equal(DeviceKind.Keyboard, keyboard.Kind);
        Assert.Equal(RadioHint(Remote), keyboard.RadioHint);
        var headset = Resolve("opaque", "", false, Props, new([Root, Audio], Failure.None));
        Assert.Equal(Root.RootName, headset.Name);
        Assert.Equal(LinkState.Online, headset.Connection);
        Assert.Equal(DeviceKind.Headset, headset.Kind);
        Assert.Null(DescribeNode(@"USB\VID_004C&PID_2014\123456789ABC", Container));
    }

    [Fact]
    public void SharedContainerCannotLendAnotherRadiosNameModelOrLevel()
    {
        var second = Root with { Address = "ABCDEF123456", RootName = "其他耳机" };
        var snapshot = new LevelSnapshot([Root, second, Audio, new(null, Container, 70)], Failure.None);
        var unknown = Resolve("opaque", null, false, Props, snapshot);
        Assert.Null(unknown.RadioHint);
        Assert.Null(unknown.ContainerHint);
        Assert.Null(unknown.AppleModel);
        Assert.Null(unknown.SystemPercent);
        Assert.Equal(LinkState.Unknown, unknown.Connection);
        var known = Resolve(Id, "自定义", false, Props, snapshot);
        Assert.Equal<ushort?>(0x2014, known.AppleModel);
        Assert.Equal(LinkState.Online, known.Connection);
        Assert.Null(known.SystemPercent);
        Assert.Null(known.ContainerHint);
        var wrong = Resolve(Id, "自定义", false, Props,
            new([Root, Audio with { Address = second.Address }, new(second.Address, Container, 30)], Failure.None));
        Assert.Null(wrong.AppleModel);
        Assert.Equal(DeviceKind.Other, wrong.Kind);
        Assert.Null(wrong.SystemPercent);
    }

    [Fact]
    public void AudioServiceWorksForOtherBrandsAndConflictingProductsCannotChooseAModel()
    {
        var generic = Resolve(Id, "小白", false, Props, new([Root, Audio with { AppleProduct = null }], Failure.None));
        Assert.Equal(DeviceKind.Headset, generic.Kind);
        Assert.Null(generic.AppleModel);
        var conflict = Resolve(Id, "小白", false, Props, new([Root, Audio, Audio with { AppleProduct = 0x200e }], Failure.None));
        Assert.Null(conflict.AppleModel);
        Assert.Null(conflict.RadioHint);
        Assert.False(IEarbudBatterySource.CanRead(conflict));
        Assert.Equal(DeviceKind.Headset, conflict.Kind);
        var broken = Resolve(Id, "小白", false, Props, new([Root, Audio], Failure.SystemError));
        Assert.Null(broken.AppleModel);
        Assert.Equal(LinkState.Unknown, broken.Connection);
    }

    internal static DeviceCard Card(bool paused = false, ushort model = 0x2014)
    {
        var endpoint = Resolve(Id, "AirPods Pro", false, Props, new([Root, Audio with { AppleProduct = model }], Failure.None));
        return Assert.Single(DeviceLayout.Cards([new ChannelView(endpoint, LinkState.Online, Failure.Unsupported, [], [], paused)], new()));
    }

    internal static IReadOnlyList<EarbudSignal> Nearby()
    {
        var now = DateTimeOffset.UtcNow;
        var left = new Cell("left", 80, null, Origin.BluetoothAdvert, now, now, Position: BatteryPosition.Left) { TenPercentSteps = true };
        return [new("AirPods Pro 2", [left, left with { Part = "right", Position = BatteryPosition.Right,
            Percent = 60, Charge = ChargeState.Charging }], false)];
    }

    [Fact]
    public void EarbudEstimateDoesNotPopulateTheRealGaugeOrSurviveAnotherConnectedPair()
    {
        var original = Card();
        var estimate = Nearby()[0] with { AppleProduct = 0x2014 };
        var now = estimate.Cells[0].ReadAt;
        var channel = original.Active with { Error = Failure.Unavailable, NearbyEarbuds = estimate };
        var device = Assert.Single(DeviceLayout.Cards([channel], new()));
        var vm = new PanelViewModel();
        vm.Display([device], now, false);
        var row = Assert.Single(vm.Rows);
        Assert.True(row.HasNearbyEstimate);
        Assert.Contains("附近估读", row.NearbyEstimate);
        Assert.Contains("未核实", row.NearbyEstimate);
        Assert.Contains("AirPods Pro 2", row.NearbyEstimate);
        Assert.Contains("左约80%", row.NearbyEstimate);
        Assert.Contains("右约60%", row.NearbyEstimate);
        Assert.Contains("归属未核实", row.NearbyDisclaimer);
        Assert.Null(row.Percent);
        Assert.False(row.HasReading);
        Assert.False(row.HasParts);
        Assert.Null(vm.Lowest);
        vm.Open(device.Id);
        Assert.True(vm.Selected!.HasNearbyEstimate);
        var second = channel with { Device = channel.Device with
            { Key = new("other", LinkKind.Bluetooth), RadioHint = new string('C', 32) } };
        vm.Display(DeviceLayout.Cards([channel, second], new()), now, false);
        Assert.False(row.HasNearbyEstimate);
        Assert.All(vm.Rows, item => Assert.False(item.HasNearbyEstimate));
        vm.Display([device], now.AddMinutes(3), false);
        Assert.False(row.HasNearbyEstimate);
        vm.Display([device], now, false);
        Assert.False(row.HasNearbyEstimate);
        var fresh = estimate with { Cells = estimate.Cells.Select(c =>
            c with { SampledAt = now.AddMinutes(4), ReadAt = now.AddMinutes(4) }).ToArray() };
        vm.Display(DeviceLayout.Cards([channel with { NearbyEarbuds = fresh }], new()), now.AddMinutes(4), false);
        Assert.True(row.HasNearbyEstimate);
        vm.SetPaused(true);
        Assert.False(row.HasNearbyEstimate);
    }

    [Fact]
    public void PrecisionFollowsTheReadingEvenIfWindowsProvidesNoModelAndTheUserRenamesIt()
    {
        var original = Card();
        var now = DateTimeOffset.UtcNow;
        var sample = Nearby()[0].Cells[0];
        var observed = new RecordedCell(sample, sample.ReadAt);
        var channel = original.Active with
        {
            Device = original.Device with { AppleModel = null, Name = "通勤" },
            Error = Failure.None, Last = [observed], Current = [observed]
        };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([channel], new())), now.AddSeconds(1));
        Assert.Contains("10%", row.Detail);
        Assert.Contains("10%", row.Explanation);
        Assert.False((sample with { Percent = 72 }).IsValid);
        var point = new HistoryPoint(sample.ReadAt.ToUnixTimeSeconds(), 80, Phase.Discharging, sample.Source, false);
        Assert.Equal(EstimateStatus.NoReading, BatteryHistory.Analyze([point], sample, now.AddSeconds(1)).Status);
    }

    [Fact]
    public async Task TypedInspectionUsesTheSelectedConnectionAndDiscardsLateBroadcastsBeforeRepaint()
    {
        var card = Card();
        var vm = new PanelViewModel();
        vm.Display([card], DateTimeOffset.UtcNow, false);
        vm.Open(card.Id);
        var requests = new List<InspectionIntent>();
        vm.InspectionRequested += requests.Add;
        vm.Requested += (_, _) => Assert.Fail("An inspection must not fall through to text commands.");
        vm.InspectNearby.Execute(null);
        vm.ReadFirmware.Execute(vm.Selected);
        Assert.Empty(requests);
        vm.InspectNearby.Execute(vm.Selected);
        var intent = Assert.Single(requests);
        Assert.Equal(InspectionKind.NearbyEarbuds, intent.Kind);
        Assert.True(intent.Matches(card));
        Assert.False(intent.Matches(Card(model: 0x200e)));
        Assert.False(intent.Matches(Card(true)));
        bool shown = false;
        vm.PropertyChanged += (_, _) => shown |= vm.EarbudResult.Contains("80%", StringComparison.Ordinal);
        await vm.InspectEarbudsAsync(card, (_, _) => Task.FromResult(Nearby()), () => false)
            .WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(shown);
        Assert.False(vm.ShowingEarbuds);
        var selected = vm.Selected;
        vm.Navigate();
        vm.InspectNearby.Execute(selected);
        Assert.Single(requests);
    }

    [Fact]
    public async Task NearbyPreviewCannotPopulateTheCardAndCancelsOnNavigation()
    {
        var card = Card();
        Assert.Equal(PanelGroup.Connected, card.PanelGroup);
        var vm = new PanelViewModel();
        vm.Display([card], DateTimeOffset.UtcNow, false);
        vm.Open(card.Id);
        Assert.True(vm.Selected!.CanInspectEarbuds);
        Assert.Contains("已核实", vm.Selected.TaskbarHint);
        var run = vm.InspectEarbudsAsync(card, (_, _) => Task.FromResult(Nearby()));
        Assert.Contains("归属未核实", vm.EarbudResult);
        Assert.Contains("约80%", vm.EarbudResult);
        Assert.Contains("约60% 充电中", vm.EarbudResult);
        Assert.False(vm.Selected.HasReading);
        Assert.Null(vm.Selected.Card.Percent);
        Assert.Empty(vm.Selected.Card.Active.Last);
        vm.Navigate();
        await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(vm.ShowingEarbuds);
        Assert.DoesNotContain("80%", PanelViewModel.DescribeEarbuds([new("x",
            [Nearby()[0].Cells[0] with { Percent = 120 }], false)]));
    }

    [Fact]
    public async Task LateCompletionIsDiscardedOnDeviceChangeAndPauseBlocksNewRequests()
    {
        var card = Card();
        var vm = new PanelViewModel();
        vm.Display([card], DateTimeOffset.UtcNow, false);
        vm.Open(card.Id);
        var pending = new TaskCompletionSource<IReadOnlyList<EarbudSignal>>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken scan = default;
        var run = vm.InspectEarbudsAsync(card, (_, token) => { scan = token; return pending.Task; });
        Assert.True(vm.ShowingEarbuds);
        vm.Display([Card(model: 0x200e)], DateTimeOffset.UtcNow, false);
        Assert.True(scan.IsCancellationRequested);
        pending.SetResult(Nearby());
        await run.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(vm.ShowingEarbuds);
        var paused = Card(true);
        vm.Display([paused], DateTimeOffset.UtcNow, false);
        bool called = false;
        await vm.InspectEarbudsAsync(paused, (_, _) => { called = true; return Task.FromResult(Nearby()); });
        Assert.False(called);
    }
}

public sealed partial class DesktopTests
{
    private static void RenderEarbudPreview(PanelViewModel vm, FrameworkElement root, Action<string, double, int> layout)
    {
        var card = BluetoothDiscoveryFallbackTests.Card();
        var example = BluetoothDiscoveryFallbackTests.Nearby()[0];
        var batteryCase = example.Cells[0] with { Part = "case", Percent = 100, Position = BatteryPosition.Case };
        var auto = example with { AppleProduct = 0x2014, Cells = [.. example.Cells, batteryCase] };
        var channel = card.Active with { Error = Failure.Unavailable, NearbyEarbuds = auto };
        card = card with { Active = channel, Channels = [channel] };
        vm.Navigate();
        vm.Display([card], DateTimeOffset.UtcNow, false);
        layout("earbud-estimate", 1.5, 345);
        Assert.Contains(Descendants<System.Windows.Controls.TextBlock>(root),
            text => text.Text.Contains("盒约100%") && text.ActualHeight > 0);
        vm.Open(card.Id);
        layout("earbud-diagnosis", 1, 430);
        Assert.True(vm.Selected!.HasNearbyEstimate);
        var details = Assert.Single(Descendants<DeviceDetails>(root));
        _ = vm.InspectEarbudsAsync(card, (_, _) => Task.FromResult(BluetoothDiscoveryFallbackTests.Nearby()));
        Assert.False(vm.Selected.HasNearbyEstimate);
        root.UpdateLayout();
        details.DetailsScroll.ScrollToVerticalOffset(details.InspectEarbuds.TranslatePoint(default, details.DetailSections).Y - 62);
        layout("earbud-preview", 1.5, 358);
        Assert.True(details.InspectEarbuds.ActualWidth > 0);
        Assert.True(details.EarbudReadings.ActualHeight > 0);
        Assert.Contains("归属未核实", details.EarbudReadings.Text);
        vm.Navigate();
    }
}
