using System.Globalization;
using System.Text.Json;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class HistoryTests
{
    private readonly Clock clock = new();
    private static readonly Endpoint Mouse = new(new("TEST_UNIQUE_ID", LinkKind.Receiver, 1),
        "private mouse label", DeviceKind.Mouse, LinkState.Online);
    private DateTimeOffset Now => clock.GetUtcNow();
    private BatteryHistory book;
    public HistoryTests() => book = new BatteryHistory(null, Now);

    [Fact]
    public void RestoredLegacyPointsCannotBridgeLongGapsPowerStatesOrSources()
    {
        var initial = new HistoryPoint(Now.AddHours(-6).ToUnixTimeSeconds(), 50, Phase.Discharging, Origin.VendorHid, false);
        var boundary = initial with { Second = initial.Second + 35 * 60 };
        var afterGap = initial with { Second = boundary.Second + 35 * 60 + 1 };
        var charging = afterGap with { Second = afterGap.Second + 1200, Phase = Phase.Charging };
        var gatt = charging with { Second = charging.Second + 1200, Source = Origin.Gatt };
        HistoryPoint[] raw = [initial, boundary, afterGap, charging, gatt];
        var restored = new BatteryHistory(new(new() { [new string('0', 32)] = raw }), Now);
        Assert.Equal([false, false, true, true, true], Assert.Single(restored.Snapshot().Series).Value.Select(p => p.BreakBefore));
        Assert.All(raw, x => Assert.False(x.BreakBefore));
        Assert.False(BatteryHistory.Connected(initial, boundary with { BreakBefore = true }));
    }

    private DeviceCard Card(params Cell[] values)
    {
        var t = new Telemetry();
        t.Apply(Observation.Report(values), Now);
        return Assert.Single(DeviceLayout.Cards([t.View(Mouse, false, Now)], new()));
    }

    private Cell Sample(int value, ChargeState state = ChargeState.Discharging, string part = Cell.Main) =>
        clock.Cell(value, part: part, charge: state);

    private IReadOnlyList<HistoryPoint> History(string part = Cell.Main) =>
        book.For(Mouse.Id, part, Now.AddDays(-7));

    [Fact]
    public void RemovedChannelWithAnInFlightSampleCannotResumeAChartOrTriggerAnAlert()
    {
        var live = Card(Sample(12));
        var view = live.Active with { Discovered = false };
        var removed = live with { Active = view, Channels = [view] };
        var sink = new Notifications();
        Assert.False(book.Observe([removed], Now));
        Assert.Empty(History());
        Assert.False(Alerts.Review(removed, new(), sink, Now));
        Assert.Empty(sink.Sent);
        Assert.True(book.Observe([live], Now));
        Assert.Single(History());
        Assert.True(Alerts.Review(live, new(), sink, Now));
        Assert.Single(sink.Sent);
    }

    [Fact]
    public void StagingAClearDoesNotMutateTheLiveChartAndPreservesClearGuards()
    {
        var card = Card(Sample(55, part: "left"), Sample(60, part: "right"));
        Assert.True(book.Observe([card], Now));
        var proposed = book.CopyForEdit();
        Assert.Equal(2, proposed.ClearDevice(card, new(), Now));
        Assert.Empty(proposed.Snapshot().Series);
        Assert.Equal(2, book.RecordedParts(Mouse.Id).Count);
        Assert.Equal(55, Assert.Single(History("left")).Percent);
        Assert.Equal(60, Assert.Single(History("right")).Percent);
        Assert.False(proposed.CopyForEdit().Observe([card], Now));
        Assert.True(book.CanAnalyze(Mouse.Id, Now));
        Assert.False(proposed.CanAnalyze(Mouse.Id, Now));
        clock.Advance();
        Assert.True(proposed.Observe([Card(Sample(51))], Now));
        Assert.Empty(History());
        Assert.Equal(2, book.Snapshot().Owners!.Length);
    }

    [Fact]
    public void ARejectedRetentionEditCannotDiscardOlderPointsOrUnpauseHistory()
    {
        Assert.True(book.Observe([Card(Sample(80))], Now));
        clock.Advance(1500);
        Assert.True(book.Observe([Card(Sample(60))], Now));
        book.SetPaused(true, Now);
        var next = book.CopyForEdit();
        Assert.True(next.Paused);
        Assert.True(next.Observe([], Now, 1));
        Assert.Equal(60, Assert.Single(next.For(Mouse.Id, Cell.Main, Now.AddDays(-2))).Percent);
        Assert.Equal(2, History().Count);
        next.SetPaused(false, Now);
        Assert.True(book.Paused);
        Assert.False(next.CopyForEdit().CanAnalyze(Mouse.Id, Now));
    }

    [Fact]
    public void OnlyExactSavedPartsCanReopenAnArchiveAndTheLookupIsNeverSerialized()
    {
        var cell = Sample(54, part: "bas-test-321") with { Position = BatteryPosition.Left };
        var card = Card(cell);
        Assert.True(book.Observe([card], Now));
        var expected = new RecordedPart(cell.Part, BatteryPosition.Left);
        Assert.Equal(expected, Assert.Single(book.RecordedParts(Mouse.Id)));
        var json = JsonSerializer.Serialize(book.Snapshot());
        Assert.DoesNotContain(Mouse.Id, json);
        Assert.DoesNotContain(cell.Part, json);
        var loaded = new BatteryHistory(book.Snapshot(), Now);
        var options = new Preferences();
        options.Last["another"] = card.Active.Last;
        options.Last[Mouse.Id] = Card(Sample(52)).Active.Last;
        loaded.RestoreParts(options);
        Assert.Empty(loaded.RecordedParts(Mouse.Id));
        Assert.Empty(loaded.RecordedParts("another"));
        options.Last[Mouse.Id] = card.Active.Last;
        loaded.RestoreParts(options);
        Assert.Equal(expected, Assert.Single(loaded.RecordedParts(Mouse.Id)));
        Assert.Equal(json, JsonSerializer.Serialize(loaded.Snapshot()));
        var legacy = new BatteryHistory(book.Snapshot() with { Owners = null }, Now);
        legacy.RestoreParts(options);
        Assert.Equal(1, legacy.ClearDevice(card with { Channels = [card.Active with { Last = [] }] }, new(), Now));
        Assert.Empty(legacy.RecordedParts(Mouse.Id));
        Assert.Equal(1, loaded.ClearDevice(card, options, Now));
        Assert.Empty(loaded.RecordedParts(Mouse.Id));
        Assert.True(book.Observe([], Now.AddDays(8)));
        Assert.Empty(book.RecordedParts(Mouse.Id));
    }

    [Fact]
    public void HistoryRejectsFutureMissingOrReleasedEvidenceAndCapsQueriesAtDisplayedTime()
    {
        var card = Card(Sample(63));
        var sample = Assert.Single(card.Active.Current);
        var future = Now.AddMinutes(2);
        foreach (var invalid in new[] { sample with { EvidenceAt = null }, sample with { EvidenceAt = future },
                     sample with { Value = sample.Value with { ReadAt = future } } })
        {
            var route = card.Active with { Current = [invalid] };
            Assert.False(book.Observe([card with { Active = route, Channels = [route] }], Now));
        }
        var released = card.Active with { BusReleased = true };
        Assert.False(book.Observe([card with { Active = released, Channels = [released] }], Now));
        Assert.Empty(book.RecordedParts(Mouse.Id));
        Assert.True(book.Observe([card], Now));
        Assert.Empty(book.For(Mouse.Id, Cell.Main, Now.AddDays(-1), Now.AddSeconds(-1)));
        Assert.Single(book.For(Mouse.Id, Cell.Main, Now.AddDays(-1), Now));
    }

    [Fact]
    public void ThirtyDayHistoryFitsOneSmallArrayWithTheOriginalSerializedValues()
    {
        Assert.InRange(System.Runtime.CompilerServices.Unsafe.SizeOf<HistoryPoint>() * 4321, 1, 80_000);
        Assert.Equal([0, 1, 2, 3, 4], Enum.GetValues<Phase>().Take(5).Select(v => (int)v));
        Assert.Equal([0, 1, 2, 3, 4], Enum.GetValues<Origin>().Take(5).Select(v => (int)v));
    }

    [Fact]
    public void RangeLookupKeepsBothEndpointsSkipsGapsAndDetachesFromLaterEdits()
    {
        for (int i = 0; i < 130; i++)
        {
            clock.Advance(i % 5 == 0 ? 60 : 10);
            book.Observe([Card(Sample(i % 101))], Now);
        }
        var complete = History();
        var samples = complete.Where((_, i) => i % 9 == 0).Select(p => p.Second)
            .Append(complete[^1].Second).SelectMany(t => new[] { t - 1, t, t + 1 }).ToArray();
        foreach (long from in samples)
        foreach (long until in samples)
        {
            var actual = book.For(Mouse.Id, Cell.Main, DateTimeOffset.FromUnixTimeSeconds(from),
                DateTimeOffset.FromUnixTimeSeconds(until));
            Assert.Equal(complete.Where(p => p.Second >= from && p.Second <= until), actual);
        }
        int count = complete.Count;
        Assert.True(count > 100);
        Assert.Equal(1, book.ClearDevice(Card(Sample(60)), new(), Now));
        Assert.Empty(History());
        Assert.Equal(count, complete.Count);
    }

    [Fact]
    public void CacheAndVoltageDoNotBecomeMeasuredPercentages()
    {
        var cached = clock.Cell(15, source: Origin.Windows);
        var level = clock.Cell(null) with { Volts = 3.91m };
        Assert.False(book.Observe([Card(cached)], Now));
        Assert.False(book.Observe([Card(cached with { SampledAt = Now })], Now));
        Assert.False(book.Observe([Card(level)], Now));
        Assert.Empty(History());
    }

    [Fact]
    public void DoesNotInventContinuityAfterDisconnectOrMerge()
    {
        var card = Card(Sample(71));
        Assert.True(book.Observe([card], Now));
        Assert.False(book.Observe([card], Now));
        Assert.False(book.Observe([], Now));
        clock.Advance(10);
        book.Observe([Card(Sample(70))], Now);
        Assert.True(History()[^1].BreakBefore);
        clock.Advance(40);
        book.Observe([Card(Sample(60))], Now);
        Assert.True(History()[^1].BreakBefore);
        Assert.Empty(book.For("another-channel", Cell.Main, Now.AddDays(-7)));
        Assert.Null(BatteryHistory.Estimate(History(), Sample(60), Now));
    }

    [Fact]
    public void RequiresDurationDeclineAndEnoughDischargeSteps()
    {
        for (int i = 0; i < 9; i++)
        {
            var sample = Sample(80 - i);
            book.Observe([Card(sample)], Now);
            if (i < 8)
            {
                Assert.Null(BatteryHistory.Estimate(History(), sample, Now));
                clock.Advance(15);
            }
        }
        Assert.Equal(TimeSpan.FromHours(18), BatteryHistory.Estimate(History(), Sample(72), Now));
        Assert.Null(BatteryHistory.Estimate(History(), Sample(72, ChargeState.Unknown), Now));
        Assert.Null(BatteryHistory.Estimate(History(), Sample(72) with { Power = PowerSource.External }, Now));
        Assert.Null(BatteryHistory.Estimate(History(), null, Now));
        clock.Advance(10);
        book.Observe([Card(Sample(77, ChargeState.Charging))], Now);
        clock.Advance(10);
        book.Observe([Card(Sample(73))], Now);
        Assert.Null(BatteryHistory.Estimate(History(), Sample(73), Now));
    }

    [Fact]
    public void AStepOrRiseDoesNotYieldAPrediction()
    {
        foreach (int value in new[] { 80, 80, 80, 80, 80, 80, 80, 70, 70, 71, 68 })
        {
            var cell = Sample(value);
            book.Observe([Card(cell)], Now);
            Assert.Null(BatteryHistory.Estimate(History(), cell, Now));
            clock.Advance(15);
        }
    }

    [Fact]
    public void DownsamplingPreservesSeparatePartsWithBoundedRetention()
    {
        for (int i = 0; i < 8 * 24 * 60; i++)
        {
            book.Observe([Card(Sample(i % 100, part: "left"), Sample(94, part: "right"))], Now);
            clock.Advance();
        }
        Assert.InRange(History("left").Count, 1007, 1009);
        Assert.All(History("right"), point => Assert.Equal(94, point.Percent));
        Assert.Empty(History());
        clock.Advance(7 * 24 * 60 + 1);
        Assert.True(book.Observe([], Now));
        Assert.Empty(book.Snapshot().Series);
    }

    [Fact]
    public async Task ShorteningRetentionPrunesOldSamplesAndDisableRemovesArchive()
    {
        var path = Directory.CreateTempSubdirectory("PeriDock-retention-").FullName;
        try
        {
            var store = new JsonHistory(path);
            book.Observe([Card(Sample(78))], Now);
            clock.Advance(1500);
            book.Observe([Card(Sample(30))], Now, 1);
            Assert.Equal(30, Assert.Single(History()).Percent);
            store.Save(book.Snapshot());
            await using (var worker = new LatestWriter<HistorySnapshot?>(store.Save)) worker.Publish(null);
            Assert.False(File.Exists(store.FilePath));
            Assert.Throws<ArgumentOutOfRangeException>(() => book.Observe([], Now, 90));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Fact]
    public void SeriesCapDoesNotOverwriteLiveBatteries()
    {
        var parts = Enumerable.Range(0, 30).Select(i => Sample(i, part: $"part{i}")).ToArray();
        Assert.True(book.Observe([Card(parts)], Now));
        Assert.Equal(BatteryHistory.MaxSeries, book.Snapshot().Series.Count);
        Assert.Single(History("part0"));
        Assert.Empty(History("part29"));
    }

    [Fact]
    public async Task ArchiveIsPseudonymousAtomicAndRemovable()
    {
        string path = Directory.CreateTempSubdirectory("PeriDock-history-test-").FullName;
        try
        {
            var store = new JsonHistory(path);
            book = store.Load(Now, clock: clock);
            book.Observe([Card(Sample(65, part: "sensitive"))], Now);
            await using (var writer = new LatestWriter<HistorySnapshot?>(store.Save))
            {
                writer.Publish(book.Snapshot());
                clock.Advance(11);
                book.Observe([Card(Sample(62, part: "sensitive"))], Now);
                writer.Publish(book.Snapshot());
            }
            var json = File.ReadAllText(store.FilePath);
            Assert.DoesNotContain(Mouse.Name, json);
            Assert.DoesNotContain(Mouse.BusId, json);
            Assert.DoesNotContain("sensitive", json);
            book = store.Load(Now, clock: clock);
            Assert.Equal(2, History("sensitive").Count);
            clock.Advance(11);
            book.Observe([Card(Sample(59, part: "sensitive"))], Now);
            Assert.True(History("sensitive")[^1].BreakBefore);
            File.WriteAllText(store.FilePath, """{"Series":{"bad":[]}}""");
            Assert.Throws<InvalidDataException>(() => store.Load(Now));
            store.Save(null);
            Assert.Empty(Directory.GetFiles(path));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Fact]
    public void RollbackHidesFutureSamplesWithoutErasingThemAtStartupOrDuringIdleWrites()
    {
        var dir = Directory.CreateTempSubdirectory("PeriDock-time-");
        try
        {
            var store = new JsonHistory(dir.FullName);
            for (int i = 0; i < 6; i++)
            {
                if (i > 0) clock.Advance(10);
                Assert.True(book.Observe([Card(Sample(90 - i))], Now));
            }
            store.Save(book.Snapshot());
            clock.AdjustClock(-30);
            Assert.False(book.Observe([], Now));
            Assert.Equal(3, History().Count);
            book = store.Load(Now, clock: clock);
            Assert.Equal(3, History().Count);
            Assert.False(book.Observe([Card(Sample(42))], Now));
            clock.AdjustClock(-30);
            Assert.False(book.Observe([], Now));
            Assert.Empty(History());
            store.Save(book.Snapshot());
            var cleared = book.CopyForEdit();
            Assert.Equal(1, cleared.ClearDevice(Card(Sample(70)), new(), Now));
            Assert.Empty(cleared.Snapshot().Series);
            clock.AdjustClock(60);
            Assert.False(book.Observe([], Now));
            Assert.Equal(6, History().Count);
            book = store.Load(Now, clock: clock);
            Assert.Equal(6, History().Count);
            clock.Advance(10);
            Assert.True(book.Observe([Card(Sample(84))], Now));
            Assert.Equal(7, History().Count);
        }
        finally { dir.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATemporaryForwardClockJumpCannotEraseTheArchiveAndNormalExpiryStillApplies(bool restart)
    {
        book = new(null, Now, clock: clock);
        Assert.True(book.Observe([Card(Sample(84))], Now));
        clock.AdjustClock(30 * 24 * 60);
        if (restart) book = new(book.Snapshot(), Now, clock: clock);
        Assert.False(book.Observe([Card(Sample(15))], Now));
        Assert.Empty(History());
        Assert.Single(book.Snapshot().Series);
        clock.Advance();
        clock.AdjustClock(-30 * 24 * 60);
        Assert.False(book.Observe([], Now));
        Assert.Equal(84, Assert.Single(History()).Percent);
        clock.Advance(8 * 24 * 60);
        Assert.True(book.Observe([], Now));
        Assert.Empty(book.Snapshot().Series);
    }

    [Fact]
    public void AnExpiredArchiveAtStartupIsPrunedOnceClockGraceEndsEvenWhenPaused()
    {
        Assert.True(book.Observe([Card(Sample(77))], Now));
        clock.Advance(8 * 24 * 60);
        book = new(book.Snapshot(), Now, clock: clock);
        book.SetPaused(true, Now);
        Assert.False(book.Observe([], Now));
        clock.Advance(2);
        Assert.True(book.Observe([], Now));
        Assert.Empty(book.Snapshot().Series);
    }

    [Fact]
    public void RejectsInvalidPercentAndOutOfOrderArchive()
    {
        var a = new HistoryPoint(Now.ToUnixTimeSeconds(), 3, Phase.Unknown, Origin.Gatt, false);
        void Invalid(params HistoryPoint[] list) => Assert.Throws<InvalidDataException>(() =>
            new BatteryHistory(new(new() { [new string('A', 32)] = list }), Now));
        Invalid(a with { Percent = 101 });
        Invalid(a, a);
        Invalid(a, a with { Second = a.Second - 1200 });
        Invalid(a with { Source = Origin.Windows });
        Invalid(a with { Second = DateTimeOffset.MaxValue.ToUnixTimeSeconds() + 1 });
    }

    [Fact]
    public async Task OldSettingsRemainOptInAndThirtyDaysRoundTripsThroughMonitorAndStore()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-history-settings-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            File.WriteAllText(store.FilePath, """{"schema":2,"devices":{"A":{"alias":"键盘"}}}""");
            var old = store.Load();
            Assert.Equal(LoadStatus.Loaded, old.Status);
            Assert.False(old.Value.HistoryEnabled);
            Assert.Equal(7, old.Value.HistoryDays);
            await using var monitor = new DeviceMonitor(new Inventory(), [], old.Value, clock);
            monitor.SaveRequested += store.Save;
            foreach (int days in new[] { 1, 7, 30 })
            {
                monitor.SetHistory(true, days);
                Assert.Equal(days, monitor.Capture().HistoryDays);
                var saved = store.Load();
                Assert.Equal(LoadStatus.Loaded, saved.Status);
                Assert.True(saved.Value.HistoryEnabled);
                Assert.Equal(days, saved.Value.HistoryDays);
                Assert.Equal("键盘", saved.Value.For("A").Alias);
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => monitor.SetHistory(false, 31));
            Assert.Throws<InvalidDataException>(() => store.Save(monitor.Settings with { HistoryDays = 14 }));
            Assert.Equal(30, store.Load().Value.HistoryDays);
            monitor.SetHistory(false, 30);
            Assert.False(store.Load().Value.HistoryEnabled);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ThirtyDaysKeepsRealBucketsAndShorteningCannotResurrectDeletedSamples()
    {
        var start = Now;
        Assert.True(book.Observe([Card(Sample(90))], Now, 30));
        clock.Advance(23 * 24 * 60);
        Assert.True(book.Observe([Card(Sample(75))], Now, 30));
        clock.Advance(7 * 24 * 60);
        Assert.True(book.Observe([Card(Sample(50))], Now, 30));
        var all = book.For(Mouse.Id, Cell.Main, start);
        Assert.Equal(3, all.Count);
        Assert.True(all[1].BreakBefore);
        Assert.True(all[2].BreakBefore);
        Assert.Null(BatteryHistory.Estimate(all, Sample(50), Now));
        clock.Advance();
        Assert.True(book.Observe([Card(Sample(49))], Now, 30));
        var recent = book.For(Mouse.Id, Cell.Main, start);
        Assert.Equal(2, recent.Count);
        Assert.Equal(49, recent[^1].Percent);
        Assert.True(recent[^1].BreakBefore);
        Assert.True(book.Observe([], Now, 7));
        Assert.False(book.Observe([], Now, 30));
        Assert.Equal(49, Assert.Single(book.For(Mouse.Id, Cell.Main, start)).Percent);
        Assert.Throws<ArgumentOutOfRangeException>(() => book.Observe([], Now, 29));
    }

    [Fact]
    public void FullThirtyDayV1ArchiveFitsAndStartupPruningIsSavedEvenWhileOffline()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-history-capacity-");
        try
        {
            var store = new JsonHistory(directory.FullName);
            var now = DateTimeOffset.MaxValue;
            var first = now.AddDays(-30).ToUnixTimeSeconds();
            var points = Enumerable.Range(0, 4321).Select(i =>
                new HistoryPoint(first + 600L * i, 100, Phase.Full, Origin.StandardHid, false)).ToArray();
            Assert.Equal(78, JsonSerializer.SerializeToUtf8Bytes(points[0]).Length);
            var series = Enumerable.Range(0, 24).ToDictionary(i => i.ToString("X32", CultureInfo.InvariantCulture), _ => points);
            store.Save(new(series));
            Assert.Equal(8_193_516L, new FileInfo(store.FilePath).Length);
            var full = store.Load(now, 30).Snapshot().Series;
            Assert.Equal(24, full.Count);
            Assert.All(full.Values, samples => Assert.Equal(4321, samples.Length));
            var week = store.Load(now, clock: clock);
            var day = store.Load(now, 1, clock);
            Assert.False(week.Observe([], now));
            Assert.False(day.Observe([], now, 1));
            clock.Advance(2);
            Assert.True(week.Observe([], now));
            Assert.All(week.Snapshot().Series.Values, samples => Assert.Equal(1009, samples.Length));
            Assert.True(day.Observe([], now, 1));
            Assert.False(day.Observe([], now, 1));
            store.Save(day.Snapshot());
            var restored = store.Load(now, 30).Snapshot().Series;
            Assert.Equal(24, restored.Count);
            Assert.All(restored.Values, samples => Assert.Equal(145, samples.Length));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void InvalidArchiveSizesCannotReplaceAValidSnapshotOrBypassTheReadLimit()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-history-invalid-");
        try
        {
            var store = new JsonHistory(directory.FullName);
            book.Observe([Card(Sample(90))], Now);
            store.Save(book.Snapshot());
            var key = new string('A', 32);
            var tooMany = new HistorySnapshot(new() { [key] = new HistoryPoint[4322] });
            Assert.Throws<InvalidDataException>(() => store.Save(tooMany));
            Assert.Single(store.Load(Now).Snapshot().Series);
            var oversized = new HistorySnapshot(Enumerable.Range(0, 25)
                .ToDictionary(i => i.ToString("X32", CultureInfo.InvariantCulture), _ => Array.Empty<HistoryPoint>()));
            File.WriteAllText(store.FilePath, JsonSerializer.Serialize(oversized));
            Assert.Throws<InvalidDataException>(() => store.Load(Now, 30));
            File.WriteAllText(store.FilePath, JsonSerializer.Serialize(tooMany));
            Assert.Throws<InvalidDataException>(() => store.Load(Now, 30));
            using (var file = File.OpenWrite(store.FilePath)) file.SetLength(8 * 1024 * 1024 + 1);
            Assert.Throws<InvalidDataException>(() => store.Load(Now, 30));
            Assert.Throws<ArgumentOutOfRangeException>(() => new BatteryHistory(null, Now, 0));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void PausePrunesRetainedRecordsButCannotReplayEarlierSamplesOnResume()
    {
        book.Observe([Card(Sample(74))], Now);
        book.SetPaused(true, Now);
        clock.Advance(10);
        var during = Card(Sample(72));
        Assert.False(book.Observe([during], Now));
        clock.Advance();
        book.SetPaused(false, Now);
        Assert.False(book.Observe([during], Now));
        Assert.False(book.CanAnalyze(Mouse.Id, during.Active.Current.Single().Value.SampledAt));
        clock.Advance();
        Assert.True(book.Observe([Card(Sample(71))], Now));
        Assert.Equal([74, 71], History().Select(p => (int)p.Percent));
        Assert.True(History()[^1].BreakBefore);
        book.SetPaused(true, Now);
        clock.Advance(1441);
        Assert.True(book.Observe([Card(Sample(68))], Now, 1));
        Assert.Empty(book.Snapshot().Series);
        Assert.Empty(book.Snapshot().Owners!);
    }

    [Fact]
    public void ClearFollowsMergedOwnersEvenWhenPartDisappearedAndLeavesTheOtherDevice()
    {
        DeviceCard WithId(DeviceCard source, string id)
        {
            var channel = source.Active with { Device = Mouse with { Key = new(id, LinkKind.BluetoothLE) } };
            return source with { Id = channel.Device.Id, Active = channel, Channels = [channel] };
        }
        var current = Card(Sample(80, part: "left"));
        var bt = WithId(Card(Sample(90, part: "bas-009F")), "earphones");
        var other = WithId(Card(Sample(40)), "not-mine");
        book.Observe([current, bt, other], Now);
        book = new(book.Snapshot(), Now);
        var prefs = new Preferences { Groups = { [bt.Device.Id] = current.Id } };
        Assert.Equal(2, book.ClearDevice(current, prefs, Now));
        Assert.False(book.Observe([current, bt, other], Now));
        Assert.Equal(40, Assert.Single(Assert.Single(book.Snapshot().Series).Value).Percent);
        clock.Advance();
        Assert.True(book.Observe([Card(Sample(78, part: "left"))], Now));
        Assert.Equal(78, Assert.Single(History("left")).Percent);
    }

    [Fact]
    public void OldUnindexedHistoryCanBeErasedFromKnownChannels()
    {
        var card = Card(Sample(74), Sample(60, part: "bas-0043"));
        book.Observe([card], Now);
        book = new(new(book.Snapshot().Series), Now);
        Assert.Equal(2, book.ClearDevice(card, new(), Now));
        Assert.Empty(book.Snapshot().Series);
    }

    [Fact]
    public void AnalysisRequiresAnUnbrokenRecentWindowAndUsesOnlyObservedCharge()
    {
        var charged = Now;
        book.Observe([Card(Sample(75, ChargeState.Charging))], Now);
        for (int i = 0; i <= 8; i++)
        {
            clock.Advance(15);
            var sample = Sample(80 - i);
            book.Observe([Card(sample)], Now);
            var analysis = BatteryHistory.Analyze(History(), sample, Now);
            Assert.Equal(charged, analysis.LastCharging);
            Assert.Equal(TimeSpan.FromMinutes(i * 15), analysis.ContinuousDischarge);
            if (i < 8) Assert.Null(analysis.PointsPerHour);
            if (i == 8)
            {
                Assert.Equal(4, analysis.PointsPerHour);
                Assert.Equal(TimeSpan.FromHours(18), analysis.Remaining);
            }
        }
        book.Observe([], Now);
        clock.Advance(12);
        book.Observe([Card(Sample(68))], Now);
        Assert.Equal(EstimateStatus.FewSamples, BatteryHistory.Analyze(History(), Sample(68), Now).Status);
        Assert.Null(BatteryHistory.Analyze(History(), Sample(68), Now).PointsPerHour);
    }

    [Fact]
    public async Task CsvUsesWhitelistedColumnsAndCancellationPreservesAnExistingFile()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-export-test-");
        try
        {
            var card = Card(Sample(53, part: "=untrusted")) with { Title = "+bad,\nname" };
            book.Observe([card], Now);
            var csv = LocalExport.HistoryCsv(History("=untrusted"), Mouse.Link, BatteryPosition.Unspecified);
            Assert.DoesNotContain("untrusted", csv);
            Assert.DoesNotContain("bad", csv);
            Assert.DoesNotContain(Mouse.BusId, csv);
            Assert.Contains("2026-10-01T01:00:00Z,53,Discharging,VendorHid,Receiver,Unspecified,0", csv);
            var path = Path.Combine(directory.FullName, "电量.csv");
            await LocalExport.SaveAsync(path, csv);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                LocalExport.SaveAsync(path, "replacement", new CancellationToken(true)));
            Assert.Equal(csv, File.ReadAllText(path));
            await Assert.ThrowsAsync<DirectoryNotFoundException>(() =>
                LocalExport.SaveAsync(Path.Combine(directory.FullName, "missing", "out.csv"), csv));
            Assert.Single(directory.GetFiles());
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void OlderDeclinesDoNotExtendTheEstimationWindow()
    {
        var end = Now.ToUnixTimeSeconds();
        var points = Enumerable.Range(0, 61).Select(i => new HistoryPoint(
            end - (60 - i) * 1800L, (byte)Math.Max(70, 80 - i), Phase.Discharging, Origin.VendorHid, false)).ToArray();
        Assert.Null(BatteryHistory.Estimate(points, Sample(70), Now));
    }
}
