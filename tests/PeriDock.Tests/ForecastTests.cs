using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class HistoryTests
{
    [Fact]
    public void PowerOnlyNotificationsCannotReuseAChargeProjection()
    {
        var telemetry = new Telemetry(time: clock);
        for (int i = 0; i < 5; i++)
        {
            if (i > 0) clock.Advance(15);
            var cell = clock.Cell(60 + i * 5, charge: ChargeState.Charging, source: Origin.Gatt);
            telemetry.Apply(Observation.Report(cell), Now);
            book.Observe([Card(cell)], Now);
        }
        var current = Assert.Single(telemetry.View(Mouse, false, Now).Current);
        Assert.Equal(EstimateStatus.UntilFull, book.AnalyzeLive(Mouse.Id, current, Now).Status);
        clock.Advance();
        telemetry.Apply(new Observation(LinkState.Online, [])
            { Status = new(Cell.Main, Now, ChargeState.Charging, PowerSource.External) }, Now);
        var overlay = Assert.Single(telemetry.View(Mouse, false, Now).Current);
        Assert.Equal(PowerSource.External, overlay.Value.Power);
        Assert.Equal(current.Value.SampledAt, overlay.Value.SampledAt);
        Assert.Null(book.AnalyzeLive(Mouse.Id, overlay, Now).Range);
        Assert.Null(book.AnalyzeLive(Mouse.Id, current with { EvidenceAt = null }, Now).Range);
        Assert.Null(book.AnalyzeLive(Mouse.Id, current with { EvidenceAt = Now.AddMinutes(1) }, Now).Range);
        var rollback = new BatteryHistory(book.Snapshot(), Now.AddMinutes(-5));
        Assert.Null(rollback.AnalyzeLive(Mouse.Id, current, Now).Range);
    }
}

public sealed class ForecastTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(60);

    private static Cell Live(int percent, ChargeState state = ChargeState.Discharging) =>
        new(Cell.Main, percent, null, Origin.VendorHid, Now, Now, state);

    private static HistoryPoint[] Run(DateTimeOffset end, Phase phase, params int[] levels) =>
        levels.Select((level, i) => new HistoryPoint(end.AddMinutes((i - levels.Length + 1) * 15).ToUnixTimeSeconds(),
            (byte)level, phase, Origin.VendorHid, i == 0)).ToArray();

    private static HistoryPoint[] Previous() =>
        Run(Now.AddDays(-2), Phase.Discharging, 95, 95, 90, 90, 85, 85, 80, 80, 75);

    private static HistoryPoint[] Recent() =>
        Run(Now, Phase.Discharging, 70, 70, 65, 65, 60, 60, 55, 55, 50);

    private static HistoryPoint[] Slow(DateTimeOffset end, int intervals = 8) =>
        Run(end, Phase.Discharging, [95, .. Enumerable.Repeat(90, intervals), 85]);

    [Fact]
    public void SlowGaugeRequiresThreeSeparateIntactIntervalsAndStableCadence()
    {
        var previous = Slow(Now.AddDays(-2));
        var latest = Slow(Now);
        var early = Slow(Now.AddDays(-4));
        var interrupted = early.ToArray();
        interrupted[4] = interrupted[4] with { BreakBefore = true };
        var result = BatteryHistory.Analyze([.. early, .. previous, .. latest], Live(85), Now);
        Assert.Equal(3, result.Runs);
        Assert.True(result.BetweenDrops);
        Assert.Equal(2, result.Drops);
        Assert.Equal(TimeSpan.FromMinutes(135), result.ContinuousDischarge);
        Assert.Equal(new ForecastRange(TimeSpan.FromHours(32), TimeSpan.FromHours(36)), result.Range);
        Assert.Null(result.Remaining);
        Assert.Null(result.PointsPerHour);
        HistoryPoint[][] rejected =
        [
            [],
            interrupted,
            Slow(Now.AddDays(-4), 7),
            Slow(Now.AddDays(-4), 13),
            early.Select(x => x with { Source = Origin.Gatt }).ToArray()
        ];
        foreach (var other in rejected)
            Assert.Null(BatteryHistory.Analyze([.. other, .. previous, .. latest], Live(85), Now).Range);
    }

    [Fact]
    public void SlowGaugeHoldoutScoresOnlyAfterACompleteInterval()
    {
        List<HistoryPoint> past = [.. Slow(Now.AddDays(-4)), .. Slow(Now.AddDays(-2))];
        int[] drops = [1, 9, 18, 26, 34, 43, 51, 59];
        var cycle = Run(Now, Phase.Discharging, Enumerable.Range(0, 60)
            .Select(i => 40 - 5 * drops.Count(t => t <= i)).ToArray());
        List<double> errors = [];
        foreach (var sample in cycle[..^1])
        {
            past.Add(sample);
            var at = DateTimeOffset.FromUnixTimeSeconds(sample.Second);
            var live = Live(sample.Percent) with { ReadAt = at, SampledAt = at };
            var analysis = BatteryHistory.Analyze(past, live, at);
            if (analysis.Range is not { } estimate) continue;
            Assert.True(analysis.BetweenDrops);
            Assert.Equal(3, analysis.Runs);
            Assert.InRange(Now - at, estimate.Minimum, estimate.Maximum);
            double midpoint = (estimate.Minimum.TotalMinutes + estimate.Maximum.TotalMinutes) / 2;
            errors.Add(Math.Abs(midpoint - (Now - at).TotalMinutes));
        }
        Assert.Equal(42, errors.Count);
        Assert.Equal(23.93, errors.Average(), 2);
    }

    // Synthetic holdout, not hardware validation. Only a prefix is available
    // at each prediction. The unseen suffix supplies its actual time to 0/100.
    [Theory]
    [InlineData(Phase.Discharging, 34, 24, 15.36)]
    [InlineData(Phase.Charging, 10, 6, 6.78)]
    public void ReplayUntilTheEndpointWithoutLookahead(Phase phase, int opportunities, int shown, double errorMinutes)
    {
        bool charging = phase == Phase.Charging;
        int[] levels = charging
            ? [55, 60, 65, 70, 75, 80, 85, 90, 94, 97, 100]
            : [80, 80, 75, 75, 70, 70, 65, 65, 60, 60, 55, 55, 50, 50, 50, 45, 45, 40,
                40, 35, 35, 30, 30, 30, 25, 25, 20, 20, 15, 15, 10, 10, 5, 5, 0];
        var cycle = Run(Now, phase, levels);
        Assert.Equal(opportunities, cycle.Length - 1);
        List<HistoryPoint> past = charging ? [] : [.. Previous()];
        List<double> errors = [];
        foreach (var sample in cycle[..^1])
        {
            past.Add(sample);
            var at = DateTimeOffset.FromUnixTimeSeconds(sample.Second);
            var live = Live(sample.Percent, charging ? ChargeState.Charging : ChargeState.Discharging)
                with { ReadAt = at, SampledAt = at };
            var analysis = BatteryHistory.Analyze(past, live, at);
            Assert.Null(analysis.Remaining);
            if (analysis.Range is not { } estimate) continue;
            var actual = Now - at;
            Assert.InRange(actual, estimate.Minimum, estimate.Maximum);
            double midpoint = (estimate.Minimum.TotalMinutes + estimate.Maximum.TotalMinutes) / 2;
            errors.Add(Math.Abs(midpoint - actual.TotalMinutes));
        }
        Assert.Equal(shown, errors.Count);
        Assert.Equal(errorMinutes, errors.Average(), 2);
    }

    [Fact]
    public void RecentAccelerationOverridesTheLongTermAverage()
    {
        var accelerating = Run(Now, Phase.Discharging, 80, 80, 75, 75, 70, 70, 65, 65,
            60, 60, 55, 55, 50, 50, 45, 45, 40, 35, 30, 25);
        Assert.Null(BatteryHistory.Analyze([.. Previous(), .. accelerating], Live(25), Now).Range);
    }

    [Fact]
    public void FivePointProjectionExcludesAllTimeAndLevelChangesBetweenRuns()
    {
        HistoryPoint[] points = [.. Previous(), .. Recent()];
        var result = BatteryHistory.Analyze(points, Live(50), Now);
        Assert.Equal(EstimateStatus.DischargeRange, result.Status);
        Assert.Equal(2, result.Runs);
        Assert.Equal(4, result.Drops);
        Assert.Equal(TimeSpan.FromHours(2), result.ContinuousDischarge);
        Assert.Equal(new ForecastRange(TimeSpan.FromHours(4.5), TimeSpan.FromHours(5.5)), result.Range);
        Assert.Null(result.PointsPerHour);
        Assert.Null(BatteryHistory.Estimate(points, Live(50), Now));
    }

    [Fact]
    public void FivePointReadingsNeedTwoQualifiedIndependentComparableRuns()
    {
        var recent = Recent();
        var split = Previous();
        split[4] = split[4] with { BreakBefore = true };
        var reset = Recent();
        reset[^2] = reset[^2] with { BreakBefore = true };
        var old = Now.AddDays(-2);
        HistoryPoint[][] cases =
        [
            recent,
            [.. split, .. recent],
            [.. Previous(), .. reset],
            [.. Previous().Select(x => x with { Source = Origin.Gatt }), .. recent],
            [.. Previous().Select(x => x with { Second = x.Second - 7 * 86400 }), .. recent],
            [.. Run(old, Phase.Discharging, 95, 90, 85, 80, 75, 70, 65, 60, 55), .. recent],
            [.. Run(old, Phase.Discharging, 95, 95, 90, 80, 80, 80, 80, 80, 75), .. recent],
            [.. Run(old, Phase.Discharging, 95, 90, 95, 90, 85, 85, 80, 80, 75), .. recent],
            [.. Run(old, Phase.Discharging, 96, 96, 91, 91, 86, 86, 81, 81, 76), .. recent],
            [.. Previous(), .. Run(Now, Phase.Discharging, 70, 70, 65, 65, 60, 60, 60, 60, 50)]
        ];
        foreach (var points in cases)
        {
            var analysis = BatteryHistory.Analyze(points, Live(50), Now);
            Assert.Null(analysis.Range);
            Assert.Null(analysis.Remaining);
        }
    }

    [Fact]
    public void OnlyARecentStableChargingRunCanGiveATimeToFullRange()
    {
        var points = Run(Now, Phase.Charging, 60, 65, 70, 75, 80);
        var current = Live(80, ChargeState.Charging);
        var analysis = BatteryHistory.Analyze(points, current, Now);
        Assert.Equal(EstimateStatus.UntilFull, analysis.Status);
        Assert.Equal(new ForecastRange(TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(75)), analysis.Range);
        Assert.Null(analysis.Remaining);
        Assert.Null(analysis.PointsPerHour);
        Assert.Equal(TimeSpan.Zero, analysis.ContinuousDischarge);
        Assert.Null(BatteryHistory.Analyze(points, current, Now.AddMinutes(16)).Range);
        Assert.Null(BatteryHistory.Analyze(points, current, Now.AddSeconds(-1)).Range);
        foreach (var invalid in new[]
        {
            current with { Percent = 79 }, current with { Charge = ChargeState.Unknown },
            current with { Charge = ChargeState.Full }, current with { Power = PowerSource.Battery },
            current with { Source = Origin.Gatt }, current with { Source = Origin.Windows },
            current with { SampledAt = null }, current with { ReadAt = Now.AddSeconds(1) }
        })
            Assert.Null(BatteryHistory.Analyze(points, invalid, Now).Range);
        points[^3] = points[^3] with { BreakBefore = true };
        Assert.Null(BatteryHistory.Analyze(points, current, Now).Range);
    }

    [Theory]
    [InlineData(60, 65, 70, 70, 70)]
    [InlineData(60, 70, 65, 75, 80)]
    [InlineData(60, 61, 62, 78, 79)]
    [InlineData(60, 70, 75, 76, 77)]
    [InlineData(60, 62, 64, 66, 68)]
    [InlineData(0, 5, 10, 15, 15)]
    [InlineData(79, 84, 89, 94, 99)]
    [InlineData(80, 85, 90, 95, 100)]
    public void DoNotExtrapolateErraticFlatOrNearlyFullCharging(params int[] levels)
    {
        var points = Run(Now, Phase.Charging, levels);
        var result = BatteryHistory.Analyze(points, Live(levels[^1], ChargeState.Charging), Now);
        Assert.Null(result.Range);
        Assert.Null(result.Remaining);
    }
}
