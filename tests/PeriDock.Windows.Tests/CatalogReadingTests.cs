using System.Buffers.Binary;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Full software path using synthetic descriptors and packets only. No Windows device
// handles, real user preferences or evidence of compatibility with physical hardware.
public sealed partial class CatalogContractTests
{
    private sealed class SingleEndpoint(Endpoint endpoint) : IDiscovery
    {
        public event Action? Changed { add { } remove { } }
        public event Action<DeviceRemoval>? Removed { add { } remove { } }
        public Task<ScanResult> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new ScanResult([endpoint]));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Replay : IStatusTransport, IPassiveHidTransport, IStatusSubscription, IRazerTransport, IHidPlusTransport
    {
        // Exercise the real automatic grant up to the typed transport, then
        // model a busy vendor tool. Full protocol transcripts have separate tests.
        internal List<Endpoint> Opened { get; } = [];
        public IRazerMailbox OpenRazer(Endpoint d) { Opened.Add(d); throw new DeviceException(Failure.Busy); }
        public IHidPlusSession OpenHidPlus(Endpoint d) { Opened.Add(d); throw new DeviceException(Failure.Busy); }
        private readonly TaskCompletionSource<Failure> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Failure> Completion => done.Task;
        internal List<StatusQuery> Queries { get; } = [];
        internal List<Endpoint> Requests { get; } = [];
        internal int Listeners { get; private set; }
        internal Action<Observation>? Push { get; private set; }

        public IStatusSubscription Listen(Endpoint endpoint, Action<Observation> update, TimeProvider time, CancellationToken token)
        {
            Listeners++;
            Push = update;
            return this;
        }

        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            Queries.Add(query);
            Requests.Add(endpoint);
            if (HidCatalog.Match(endpoint) is { } family &&
                (family.FamilyMatch || family.InputQuery || family.Protocol == HidProtocol.DriverCore))
            {
                Assert.True(endpoint.AutomaticRead && family.AutoReadCandidate);
                Assert.Equal(StatusQuery.Battery, query);
                Assert.Equal(family.Link is LinkKind.Receiver or LinkKind.NearLink, family.RespondingToInput);
                var status = HidCatalog.Request(family, query);
                Assert.True(WindowsHid.Fits(family.Collection, status));
                Assert.Null(status.FollowUp);
                byte[] packet = PeriDock.Tests.SharedBatteryFrames.Reply(family, status, 73);
                Assert.True(status.IsReply(packet));
                return Task.FromResult<ReadOnlyMemory<byte>>(packet);
            }
            if (HidCatalog.Match(endpoint) is { Link: LinkKind.Cable, Protocol: HidProtocol.NinjaPower or
                HidProtocol.Aurora or HidProtocol.Haste2 or HidProtocol.Pulsefire or HidProtocol.VgnKc2 or
                HidProtocol.Evision or HidProtocol.ByV4 or HidProtocol.CounterBoard or HidProtocol.VgnBoard or
                HidProtocol.NuPhy or HidProtocol.Keychron8K or HidProtocol.Aerox or HidProtocol.RazerAudio } cable)
            {
                Assert.True(endpoint.AutomaticRead && cable.AutoReadCandidate);
                Assert.Equal(StatusQuery.Battery, query);
                var request = HidCatalog.Request(cable, query);
                Assert.True(WindowsHid.Fits(cable.Collection, request));
                Assert.Null(request.FollowUp);
                if (cable.Reports is { } pair && pair.Output == pair.Input)
                    Assert.Equal(pair.Output, WindowsHid.RequiredReport(cable, request));
                byte[] reply;
                if (cable.Protocol == HidProtocol.Aerox)
                {
                    Assert.Equal(new byte[] { 0, 0x92 }, request.Payload[..2]);
                    reply = new byte[65];
                    reply[1] = 0x92;
                    reply[2] = 16; // 75%, in units of 5%
                }
                else if (cable.Protocol == HidProtocol.RazerAudio)
                {
                    reply = new byte[64];
                    new byte[] { 2, 2, 0x60, 0, 0, 0, 5, 0, 0x80, 0, 0x21, 1, 1, 73 }.CopyTo(reply, 0);
                    for (int i = 1; i < 62; i++) reply[62] ^= reply[i];
                }
                else if (cable.Protocol is HidProtocol.ByV4 or HidProtocol.CounterBoard or HidProtocol.VgnBoard or
                    HidProtocol.NuPhy or HidProtocol.Keychron8K) reply = WiredBoardFrames.Reply(cable, request);
                else reply = WiredMouseFrames.Reply(cable, request);
                Assert.True(request.IsReply(reply));
                return Task.FromResult<ReadOnlyMemory<byte>>(reply);
            }
            if (HidCatalog.Match(endpoint) is { Protocol: HidProtocol.Retro87 or HidProtocol.MchoseInfo } direct)
            {
                Assert.Equal(LinkKind.Cable, direct.Link);
                Assert.Equal(StatusQuery.Battery, query);
                byte[] reply = new byte[64];
                if (direct.Protocol == HidProtocol.Retro87)
                    new byte[] { 2, 4, 3, 10, 6, 0, 0, 0, 0, 0, 73 }.CopyTo(reply, 0);
                else
                {
                    new byte[] { 0x4d, 1, 1, 16, 0, 9, 0, 0, 0x37, 0x38, 0x26, 0x40 }.CopyTo(reply, 0);
                    reply[18] = reply[19] = 1;
                    reply[20] = 73;
                    for (int i = 2; i < 24; i++) reply[24] ^= reply[i];
                }
                Assert.True(HidCatalog.Request(direct, query).IsReply(reply));
                return Task.FromResult<ReadOnlyMemory<byte>>(reply);
            }
            if (HidCatalog.Match(endpoint) is { Protocol: HidProtocol.NinjaStatus } ninja)
            {
                if (ninja.Link == LinkKind.Cable)
                    Assert.True(ninja.Collection.Pid is 0xae11 or 0xac11 or 0xac12 or 0xac13);
                else Assert.Equal(0xae1c, ninja.Collection.Pid);
                Assert.Equal(StatusQuery.Battery, query);
                var request = HidCatalog.Request(ninja, query);
                Assert.True(WindowsHid.Fits(ninja.Collection, request));
                byte[] reply = new byte[32];
                reply[0] = 5;
                reply[1] = 0x15;
                reply[9] = 73;
                if (ninja.Link == LinkKind.Receiver) reply[12] = 1;
                Assert.True(request.IsReply(reply));
                return Task.FromResult<ReadOnlyMemory<byte>>(reply);
            }
            if (HidCatalog.Match(endpoint) is { Protocol: HidProtocol.RogDirect } target)
            {
                if (target.Link == LinkKind.Receiver) Assert.Equal(DeviceKind.Mouse, target.Kind);
                Assert.Equal(StatusQuery.Battery, query);
                var request = HidCatalog.Request(target, query);
                Assert.True(WindowsHid.Fits(target.Collection, request));
                byte[] reply = new byte[target.Collection.InputLength];
                reply[1] = 0x12;
                reply[2] = target.Kind == DeviceKind.Keyboard ? (byte)1 : (byte)7;
                reply[5] = (target.Capabilities & Capability.Tier) != 0 ? (byte)3 : (byte)73;
                reply[6] = target.Collection.Pid is 0x193c or 0x1b04 ? (byte)3 : (byte)73;
                reply[11] = 73;
                Assert.True(request.IsReply(reply));
                return Task.FromResult<ReadOnlyMemory<byte>>(reply);
            }
            byte[] frame = new byte[17];
            frame[0] = 8;
            frame[1] = query == StatusQuery.ReceiverLink ? (byte)3 : (byte)4;
            frame[5] = 2;
            frame[6] = query == StatusQuery.ReceiverLink ? (byte)1 : (byte)73;
            frame[16] = unchecked((byte)(0x55 - frame.Sum(b => b)));
            return Task.FromResult<ReadOnlyMemory<byte>>(frame);
        }

        public ValueTask DisposeAsync()
        {
            done.TrySetResult(Failure.None);
            return ValueTask.CompletedTask;
        }
    }

    private static byte[] PassiveFrame(HidTarget target)
    {
        byte[] data = new byte[target.Collection.InputLength];
        switch (target.Protocol)
        {
            case HidProtocol.RapooVt:
                data[0] = 7;
                data[1] = target.Link == LinkKind.Receiver ? (byte)0 : (byte)2;
                data[7] = 1;
                data[8] = 73;
                BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(13), target.StatusProduct!.Value);
                data[18] = 0x80;
                break;
            case HidProtocol.RapooLegacy: return [0xbb, 0xb0, 0, 0, 0, 1, 73];
            case HidProtocol.Incott: data[0] = 9; data[1] = 73; break;
            case HidProtocol.InphicKp: return [3, 0x76, 0x41, 1, 73];
            case HidProtocol.MchoseTurbo: new byte[] { 0x55, 0x65, 73, 2 }.CopyTo(data, 0); break;
            case HidProtocol.AjazzNearLink: new byte[] { 6, 0xfa, 3, 0, 0, 3, 73, 0 }.CopyTo(data, 0); break;
            case HidProtocol.AulaG9: new byte[] { 0xab, 0x47, 0x4d, 0x86, 4, 1, 73 }.CopyTo(data, 0); break;
            default: throw new InvalidOperationException(target.Protocol.ToString());
        }
        return data;
    }

    private static Endpoint Discovered(HidProfile p)
    {
        var status = StatusMetadata(p, Port(p, "status", p.Channel));
        var ports = new List<HidInterface> { status };
        if (p.Companion is { } other) ports.Add(Port(p, "sibling", other));
        if (p.SecondRole is { } role) ports.Add(Port(p, "alternate", role));
        bool m6 = p is { Vid: 0x3434, Pid: 0xd028 };
        ports.AddRange(CableEvidence(p));
        if (p.Protocol == HidProtocol.RazerFeature)
        {
            if (p.Channel.Page == 12) ports.Add(Port(p, "pointer", new(1, 2, 9, 0, 0, 0)));
        }
        else if (p.Protocol == HidProtocol.HidPlus && p.AutoReadCandidate)
        {
            ports[1] = StatusMetadata(p, ports[1]);
            if (p.Link == LinkKind.Receiver)
                ports.Add(Port(p, "pointer", new(1, 2, p.Pid == 0xc54f ? 14 : 8, 0, 0, 0)));
            if (p.Pid == 0xc54f)
            {
                ports.Add(Port(p, "kb", new(1, 6, 17, 2, 0, 1)));
                ports.Add(Port(p, "cc", new(12, 1, 5, 0, 0, 1)));
            }
        }
        else if (m6 || AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Activity)
            ports.Add(Port(p, p.Kind == DeviceKind.Keyboard ? "keyboard" : "pointer", InputFunction(p.Kind)));
        return HidInventory.Assemble(ports.Select(port => new HidInventory.Collection(
            new string('A', 32), m6 ? "Keychron M6 8K" : p.Products[0], "unused", port, new string('B', 32), null, null)).ToArray());
    }

    [Fact]
    public async Task OnlyIndependentNumberedSiblingsCanBeHandledWithoutAUserDecision()
    {
        var profiles = HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RapooLegacy && p.Channel.SiblingBytes != null ||
            p is { Vid: 0x373b, Pid: 0x10c7 }).ToArray();
        Assert.Equal(11, profiles.Length);
        foreach (var profile in profiles)
        {
            var d = Discovered(profile);
            bool passive = d.ListenOnly;
            byte id = passive ? (byte)0xbb : (byte)8;
            int length = profile.Channel.SiblingBytes!.Value;
            var status = d.Interfaces![0] with { DedicatedReport = id };
            var other = status with { HandleKey = "settings", InputLength = length, OutputLength = length, DedicatedReport = 4 };
            Endpoint Combine(HidInterface battery, params HidInterface[] others)
            {
                HidInterface[] ports = [.. others, battery, .. d.Interfaces.Skip(1)];
                return HidInventory.Assemble(ports.Select(p => new HidInventory.Collection(
                    d.BusId, d.Name, "unused", p, d.ContainerHint, null, null)).ToArray());
            }

            var distinct = Combine(status, other);
            Assert.True(distinct.AutoReadCandidate);
            Assert.True(HidCatalog.NeedsReportMetadata(status.Vid, status.Pid));
            Assert.Equal(status, HidCatalog.Match(distinct)!.Collection);
            Assert.False(Combine(status with { DedicatedReport = null }, other).AutoReadCandidate);
            Assert.False(Combine(status with { DedicatedReport = 5 }, other).AutoReadCandidate);
            Assert.False(Combine(status, other, other with { HandleKey = "third" }).AutoReadCandidate);
            foreach (var bad in new[]
            {
                other with { DedicatedReport = id }, other with { DedicatedReport = null },
                other with { DedicatedReport = 0 }, other with { Interface = 3 },
                other with { FeatureLength = 1 }, other with { OutputLength = 0 },
                other with { HandleKey = status.HandleKey }, other with { Revision = 0x9999 }
            }) Assert.False(Combine(status, bad).AutoReadCandidate);

            var replay = new Replay();
            await using var monitor = new DeviceMonitor(new SingleEndpoint(distinct),
                [new HidBatteryAdapter(replay, TimeProvider.System)], new(), TimeProvider.System, automaticReadReady: () => true);
            await monitor.RefreshAsync();
            if (passive)
            {
                Assert.Empty(replay.Queries);
                Assert.Equal(1, replay.Listeners);
                var target = HidCatalog.Match(distinct)!;
                replay.Push!(PassiveStatus.Decode(target, PassiveFrame(target), DateTimeOffset.UtcNow));
            }
            else Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        }
    }

    [Fact]
    public async Task ActiveRadiosRequireTheStatusProductAndNoCompetingMouseOrUpdater()
    {
        var radios = HidCatalog.Profiles.Where(p => p.Link is LinkKind.Receiver or LinkKind.NearLink &&
            p.AutoReadCandidate && !HidCatalog.IsListenOnly(p.Protocol) &&
            AutomaticHidPolicy.Trigger(p) != AutomaticReadTrigger.Push).ToArray();
        Assert.Equal(581, radios.Length);
        foreach (var p in radios)
        {
            if (p.Protocol is HidProtocol.RazerFeature or HidProtocol.HidPlus)
            {
                var d = Discovered(p);
                Assert.True(d.AutoReadCandidate, p.Model);
                var nodes = d.Interfaces!.Select(port => new HidInventory.Collection(d.BusId,
                    d.Name, "unused", port, d.ContainerHint, null, null)).ToArray();
                var foreign = Node(p, "foreign", new(1, 6, 9, 2, 0, 4));
                Assert.False(HidInventory.Assemble([.. nodes, foreign with { Product = "DFU Bootloader" }]).AutoReadCandidate);
                Assert.False(HidInventory.Assemble([.. nodes, foreign with { Product = "Other wireless receiver" }]).AutoReadCandidate);
                Assert.False(HidInventory.Assemble(nodes.Select(n => n.Info.HandleKey == "status"
                    ? n with { UsesBusName = true } : n).ToArray()).AutoReadCandidate);
                continue;
            }
            var status = Node(p, "status", p.Channel);
            status = status with { Info = StatusMetadata(p, status.Info) };
            HidInventory.Collection[] companion = p.Companion is { } sibling ? [Node(p, "companion", sibling)] : [];
            // TYPE33 suffixes are separate SKUs. They share a transport, not an identity.
            var primary = Node(p, "input", InputFunction(p.Kind)) with
                { Product = p.Model == "LunaFury TYPE33" ? status.Product : p.Products[^1] };
            var secondary = p.Kind == DeviceKind.Keyboard
                ? Node(p, "secondary", InputFunction(DeviceKind.Mouse)) with { Product = "HID Mouse Device" }
                : Node(p, "keys", InputFunction(DeviceKind.Keyboard)) with { Product = "HID Keyboard Device" };
            Assert.True(HidInventory.Assemble([secondary, primary, status, .. companion]).AutoReadCandidate, p.Model);
            var bus = HidInventory.Assemble([status with { UsesBusName = true }, primary, .. companion]);
            bool identified = (p.Vid, p.Pid) is (0x373e, 0x0084) or (0x1915, 0xae1c or 0xae8a or 0xae8c);
            Assert.Equal(identified && primary.Product == status.Product, bus.AutoReadCandidate);
            foreach (var endpoint in new[]
            {
                HidInventory.Assemble([primary, status with { Product = "" }, .. companion]),
                HidInventory.Assemble([status with { UsesBusName = true }, primary with { UsesBusName = true }, .. companion]),
                HidInventory.Assemble([status, primary with { Product = "Different peripheral" }, .. companion]),
                HidInventory.Assemble([primary, secondary with { Product = "DFU Bootloader" }, status, .. companion]),
                HidInventory.Assemble([status, secondary with { Product = "Other wireless receiver" }, primary, .. companion])
            })
            {
                Assert.False(endpoint.AutoReadCandidate, p.Model);
                Assert.Null(HidCatalog.Match(endpoint));
                var replay = new Replay();
                await using var monitor = new DeviceMonitor(new SingleEndpoint(endpoint),
                    [new HidBatteryAdapter(replay, TimeProvider.System)], new(), TimeProvider.System,
                    automaticReadReady: () => true);
                await monitor.RefreshAsync(true);
                Assert.Empty(replay.Queries);
                Assert.Equal(0, replay.Listeners);
                Assert.All(monitor.Snapshot(), card => Assert.Null(card.Percent));
            }
        }
    }

    [Fact]
    public async Task AutomaticCandidatesRespectTheGlobalSwitchAndEarlierStopsAfterReenumeration()
    {
        int count = 0;
        foreach (var profile in HidCatalog.Profiles.Where(p => p.AutoReadCandidate))
        {
            count++;
            var device = Discovered(profile);
            var replay = new Replay();
            var preferences = new Preferences { AutomaticReading = false };
            await using (var monitor = new DeviceMonitor(new SingleEndpoint(device),
                [new HidBatteryAdapter(replay, TimeProvider.System)], preferences, TimeProvider.System, automaticReadReady: () => true))
            {
                await monitor.RefreshAsync(true);
                Assert.Empty(replay.Queries);
                Assert.Empty(replay.Opened);
                Assert.Equal(0, replay.Listeners);
                monitor.SetAutomaticReading(true);
                await monitor.RefreshAsync();
                var card = Assert.Single(monitor.Snapshot());
                Assert.Equal(ReadingMode.Automatic, card.Active.ReadingMode);
                Assert.Equal(device.AutomaticTrigger == AutomaticReadTrigger.Activity ? 0 : 1,
                    replay.Listeners + replay.Queries.Count + replay.Opened.Count);
                Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(card)));
                preferences = monitor.Settings;
            }

            var reordered = device with { Interfaces = device.Interfaces!.Reverse()
                .Select(p => p with { HandleKey = "new-" + p.HandleKey }).ToArray() };
            Assert.True(HidCatalog.Match(reordered)!.AutoReadCandidate);
            var after = new Replay();
            await using var restarted = new DeviceMonitor(new SingleEndpoint(reordered),
                [new HidBatteryAdapter(after, TimeProvider.System)], preferences, TimeProvider.System, automaticReadReady: () => true);
            await restarted.RefreshAsync(true);
            var restored = Assert.Single(restarted.Snapshot());
            Assert.Equal(ReadingMode.Disabled, restored.Active.ReadingMode);
            Assert.Null(restored.Percent);
            Assert.Empty(after.Queries);
            Assert.Empty(after.Opened);
            Assert.Equal(0, after.Listeners);
        }
        Assert.Equal(1192, count);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public async Task RadioPromotionRequiresAnExactPreviousChoice(bool enabled, bool blocked, bool changed)
    {
        int count = 0;
        foreach (var profile in HidCatalog.Profiles.Where(p =>
            p.Link == LinkKind.Receiver && p.AutoReadCandidate && !HidCatalog.IsListenOnly(p.Protocol) &&
            AutomaticHidPolicy.Trigger(p) != AutomaticReadTrigger.Activity))
        {
            var d = Discovered(profile);
            if (d.PollSensitive) continue;
            var prior = d with { AutoReadCandidate = false, AutomaticTrigger = AutomaticReadTrigger.Poll };
            Preferences saved;
            await using (var monitor = new DeviceMonitor(new SingleEndpoint(prior),
                [new HidBatteryAdapter(new Replay(), TimeProvider.System)], new(), TimeProvider.System,
                automaticReadReady: () => true))
            {
                await monitor.RefreshAsync();
                var intent = PreviewIntent.From(Assert.Single(monitor.Snapshot())) with { Remember = true };
                Assert.NotNull(monitor.ApplyPreview(intent));
                saved = monitor.Settings;
            }
            var choice = saved.ReadingChoices[d.Id];
            saved.ReadingChoices[d.Id] = choice with { Enabled = enabled && !blocked, Protected = blocked };
            var replay = new Replay();
            if (changed) d = d with { ContainerHint = new string('D', 32) };
            await using var upgraded = new DeviceMonitor(new SingleEndpoint(d),
                [new HidBatteryAdapter(replay, TimeProvider.System)], saved, TimeProvider.System,
                automaticReadReady: () => true);
            await upgraded.RefreshAsync();
            var row = Assert.Single(upgraded.Snapshot());
            Assert.Equal(changed || blocked ? ReadingMode.Protected : enabled ? ReadingMode.Remembered : ReadingMode.Disabled,
                row.Active.ReadingMode);
            bool allowed = enabled && !changed && !blocked;
            bool push = d.AutomaticTrigger == AutomaticReadTrigger.Push;
            Assert.Equal(allowed && !push ? 1 : 0, replay.Queries.Count);
            Assert.Equal(allowed && push ? 1 : 0, replay.Listeners);
            count++;
        }
        Assert.Equal(26, count);
    }

    [Fact]
    public void IndependentStandardGaugeRequiresOwnMatchingProductInTheWindowsSnapshot()
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == 0x373b && p.Pid == 0x1015);
        var catalog = Discovered(profile);
        HidInventory.Collection Node(HidInterface port) =>
            new(catalog.BusId, catalog.Name, "fixture", port, catalog.ContainerHint, null, null);
        var ports = catalog.Interfaces!;
        var gauge = Node(ports[0] with { HandleKey = "battery", Interface = 2, Page = 1, Usage = 2,
            InputLength = 0, OutputLength = 0, FeatureLength = 3, DedicatedReport = null,
            BatteryFeature = new(3, 0, 8, 0, 100, false) });
        foreach (var candidate in new[] { gauge, gauge with { UsesBusName = true },
            gauge with { Product = "Control" }, gauge with { Product = "" } })
        {
            var d = HidInventory.Assemble([Node(ports[0]), Node(ports[1]), candidate]);
            Assert.True(d.AutoReadCandidate);
            Assert.NotNull(HidCatalog.Match(d));
            Assert.Equal(candidate == gauge, StandardBatteryAdapter.Select(d with
                { CablePlan = CableReadPlan.CatalogFirst, StandardBatteryPreview = true }) != null);
        }
    }

    [Theory]
    [InlineData(0x3554, 0xf5f6)]
    [InlineData(0x3554, 0xf50f)]
    [InlineData(0x373b, 0x10c7)]
    public async Task PromotedCableNeedsFreshConsentAfterAnEarlierManualGrant(int vid, int pid)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);
        var device = Discovered(profile);
        var prior = device with { AutoReadCandidate = false, Interfaces = device.Interfaces!
            .Select(p => p with { DedicatedReport = null }).ToArray() };
        Assert.False(HidCatalog.Match(prior)!.AutoReadCandidate);
        var transcript = new Replay();
        Preferences saved;
        await using (var monitor = new DeviceMonitor(new SingleEndpoint(prior),
            [new HidBatteryAdapter(transcript, TimeProvider.System)], new(), TimeProvider.System, automaticReadReady: () => true))
        {
            await monitor.RefreshAsync();
            Assert.Empty(transcript.Queries);
            var intent = PreviewIntent.From(Assert.Single(monitor.Snapshot())) with { Remember = true };
            Assert.NotNull(monitor.ApplyPreview(intent));
            await monitor.RefreshAsync();
            Assert.Equal([StatusQuery.Battery], transcript.Queries);
            saved = monitor.Settings;
        }
        var after = new Replay();
        await using var upgraded = new DeviceMonitor(new SingleEndpoint(device),
            [new HidBatteryAdapter(after, TimeProvider.System)], saved, TimeProvider.System, automaticReadReady: () => true);
        await upgraded.RefreshAsync(true);
        var protectedCard = Assert.Single(upgraded.Snapshot());
        Assert.Equal(ReadingMode.Protected, protectedCard.Active.ReadingMode);
        Assert.Null(protectedCard.Percent);
        Assert.Empty(after.Queries);
        Assert.NotNull(upgraded.ApplyPreview(PreviewIntent.From(protectedCard) with { Remember = true }));
        await upgraded.RefreshAsync();
        Assert.Equal([StatusQuery.Battery], after.Queries);
        Assert.Equal(73, Assert.Single(upgraded.Snapshot()).Percent);
    }

    private sealed class CatalogClock : TimeProvider
    {
        private readonly DateTimeOffset start = DateTimeOffset.UtcNow;
        private long ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => ticks;
        public override DateTimeOffset GetUtcNow() => start.AddTicks(ticks);
        public void Advance(TimeSpan delta) => ticks += delta.Ticks;
    }

    [Fact]
    public async Task FreshDesktopConfigurationUsesOnlyTheApprovedPathForEveryCatalogRule()
    {
        foreach (var profile in HidCatalog.Profiles)
        {
            var d = Discovered(profile);
            Assert.Equal(profile.Protocol.ToString(), d.BatteryProtocol);
            Assert.True(profile.AutoReadCandidate == d.AutoReadCandidate, $"{profile.Model} {profile.Link}");
            var replay = new Replay();
            var clock = new CatalogClock();
            await using var monitor = new DeviceMonitor(new SingleEndpoint(d),
                [new HidBatteryAdapter(replay, clock)], new(), clock, automaticReadReady: () => true);
            await monitor.RefreshAsync();
            if (profile.Preview && !profile.AutoReadCandidate)
            {
                Assert.Empty(replay.Opened);
                Assert.Empty(replay.Queries);
                Assert.Equal(0, replay.Listeners);
                Assert.All(monitor.Snapshot(), card => Assert.Null(card.Percent));
                continue;
            }
            if (d.AutomaticTrigger != AutomaticReadTrigger.Poll)
            {
                Assert.Empty(replay.Opened);
                Assert.Empty(replay.Queries);
                var candidate = Assert.Single(monitor.Snapshot());
                Assert.Equal(ReadingMode.Automatic, candidate.Active.ReadingMode);
                bool pushOnly = d.AutomaticTrigger == AutomaticReadTrigger.Push;
                Assert.Equal(pushOnly, candidate.Device.ListenOnly);
                Assert.Equal(pushOnly ? 1 : 0, replay.Listeners);
                Assert.Equal(pushOnly ? 0 : 1, monitor.ReceiverActivityTargets().Count);
                Assert.Null(candidate.Percent);
                if (profile.FamilyMatch || profile.InputQuery)
                {
                    var input = Assert.Single(monitor.ReceiverActivityTargets());
                    Assert.Equal(profile.Kind, input.Kind);
                    Assert.False(monitor.RequestReceiverWake(input with { InterfaceKey = "foreign" }));
                    Assert.True(monitor.RequestReceiverWake(input));
                    clock.Advance(TimeSpan.FromSeconds(1));
                    await monitor.CheckReceiverLinksAsync(false);
                    Assert.Equal([StatusQuery.Battery], replay.Queries);
                    candidate = Assert.Single(monitor.Snapshot());
                    Assert.True(candidate.Percent == (profile.Protocol == HidProtocol.VaxeePower ? 75 : 73),
                        $"{profile.Model} {d.Link} {candidate.Active.Error}");
                    var quiet = TimeSpan.FromMinutes(profile.Kind == DeviceKind.Keyboard ? 15 : 3);
                    Assert.Equal(quiet, monitor.NextReceiverCheckDelay());
                    Assert.Empty(monitor.ReceiverActivityTargets());
                    clock.Advance(quiet);
                    await monitor.CheckReceiverLinksAsync(true);
                    Assert.Single(replay.Queries);
                    Assert.Equal(input, Assert.Single(monitor.ReceiverActivityTargets()));
                }
                Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(candidate)));
                await monitor.RefreshAsync(true);
                Assert.Equal(profile.FamilyMatch || profile.InputQuery ? 1 : 0, replay.Queries.Count);
                Assert.Empty(monitor.ReceiverActivityTargets());
                Assert.Equal(ReadingMode.Disabled, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
                continue;
            }
            if (profile.Protocol is HidProtocol.RazerFeature or HidProtocol.HidPlus)
            {
                Assert.Empty(replay.Queries);
                var attempted = Assert.Single(replay.Opened);
                Assert.True(attempted.AutomaticRead);
                Assert.Equal(LinkKind.Cable, attempted.Link);
                var busy = Assert.Single(monitor.Snapshot());
                Assert.Equal(Failure.Busy, busy.Active.Error);
                await monitor.RefreshAsync(true);
                Assert.Single(replay.Opened);
                continue;
            }
            if (d.ListenOnly)
            {
                Assert.Empty(replay.Queries);
                Assert.True(replay.Listeners == 1, profile.Model);
                var target = HidCatalog.Match(d)!;
                var request = HidCatalog.Request(target, StatusQuery.Battery);
                var data = PassiveFrame(target);
                Assert.True(WindowsHid.Fits(target.Collection, request));
                Assert.True(request.IsReply(data));
                replay.Push!(PassiveStatus.Decode(target, data, clock.GetUtcNow()));
            }
            else
            {
                Assert.Equal(0, replay.Listeners);
                Assert.All(replay.Requests, request => Assert.Equal(profile.AutoReadCandidate, request.AutomaticRead));
                if (d.Link == LinkKind.Cable || profile.AutoReadCandidate) Assert.Equal([StatusQuery.Battery], replay.Queries);
                else Assert.Equal([StatusQuery.ReceiverLink, StatusQuery.Battery], replay.Queries);
            }
            int expectedQueries = d.ListenOnly ? 0 : 1;
            if (profile.Protocol == HidProtocol.Haste2)
            {
                Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
                Assert.Equal(TimeSpan.FromSeconds(15), monitor.NextConfirmationDelay());
                clock.Advance(TimeSpan.FromSeconds(14));
                await monitor.ConfirmPendingAsync();
                Assert.Single(replay.Queries);
                clock.Advance(TimeSpan.FromSeconds(1));
                await monitor.ConfirmPendingAsync();
                Assert.Equal([StatusQuery.Battery, StatusQuery.Battery], replay.Queries);
                expectedQueries = 2;
            }
            var card = Assert.Single(monitor.Snapshot());
            if ((profile.Capabilities & Capability.Tier) != 0)
            {
                Assert.Null(card.Percent);
                Assert.Equal(BatteryTier.High, Assert.Single(card.Active.Current).Value.Tier);
            }
            else Assert.True(card.Percent == (profile.Protocol is HidProtocol.Aerox or HidProtocol.VaxeePower ? 75 : 73),
                $"{profile.Model} {d.Link}: {card.Active.Error} {card.Active.ReadingMode}");
            if (d.Link == LinkKind.Cable && d.AutoReadCandidate && !d.ListenOnly &&
                profile.Protocol is not (HidProtocol.CompX or HidProtocol.Retro87 or HidProtocol.MchoseInfo or
                    HidProtocol.NinjaStatus or HidProtocol.RogDirect))
            {
                await monitor.RefreshAsync(true);
                Assert.Equal(expectedQueries, replay.Queries.Count);
            }
            if (!profile.Preview) continue;
            Assert.Equal(ReadingMode.Automatic, card.Active.ReadingMode);
            Assert.NotNull(monitor.ApplyPreview(PreviewIntent.From(card)));
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            await monitor.RefreshAsync(true);
            Assert.Equal(d.ListenOnly ? 1 : 0, replay.Listeners);
            Assert.Equal(expectedQueries, replay.Queries.Count);
            Assert.Equal(ReadingMode.Disabled, Assert.Single(monitor.Snapshot()).Active.ReadingMode);
        }
    }
}
