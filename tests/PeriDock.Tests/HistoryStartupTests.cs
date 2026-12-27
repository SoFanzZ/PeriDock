using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class HistoryTests
{
    [Theory]
    [InlineData(60, false)]
    [InlineData(1440, false)]
    [InlineData(60, true)]
    [InlineData(1440, true)]
    public void PartialStartupExpiryIsReversibleEvenAfterAnIdleWriteOrANewSample(int fastMinutes, bool append)
    {
        var folder = Directory.CreateTempSubdirectory("peridock-history-grace-");
        try
        {
            var store = new JsonHistory(folder.FullName);
            for (int n = 0; n < 7; n++)
            {
                Assert.True(book.Observe([Card(Sample(97 - n))], Now));
                clock.Advance(1440);
            }
            clock.AdjustClock(-25);
            store.Save(book.Snapshot());
            clock.AdjustClock(fastMinutes);
            book = store.Load(Now, clock: clock);
            Assert.Equal(6, History().Count);
            Assert.False(book.Observe([], Now));
            clock.AdvanceSeconds(119);
            if (append) Assert.True(book.Observe([Card(Sample(68))], Now));
            store.Save(book.Snapshot());
            clock.AdjustClock(-fastMinutes);
            book = store.Load(Now, clock: clock);
            Assert.Equal(7, History().Count);
            Assert.Equal(97, History()[0].Percent);
            Assert.Equal(91, History()[^1].Percent);
            Assert.Equal(append ? 8 : 7, Assert.Single(book.Snapshot().Series).Value.Length);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ACorrectedClockCanRecordAgainBeforeAProtectedFutureTail()
    {
        Assert.True(book.Observe([Card(Sample(95))], Now));
        clock.Advance(30);
        Assert.True(book.Observe([Card(Sample(84))], Now));
        clock.AdjustClock(-20);
        book = new(book.Snapshot(), Now, clock: clock);
        Assert.True(book.Observe([Card(Sample(93))], Now));
        clock.AdvanceSeconds(1);
        Assert.False(book.Observe([Card(Sample(92))], Now));
        clock.Advance(10);
        Assert.True(book.Observe([Card(Sample(90))], Now));
        Assert.Equal(new byte[] { 95, 93, 90 }, History().Select(p => p.Percent));
        book = new(book.Snapshot(), Now, clock: clock);
        clock.Advance(10);
        Assert.False(book.Observe([], Now));
        var all = History();
        Assert.Equal(new byte[] { 95, 93, 90, 84 }, all.Select(p => p.Percent));
        Assert.True(all[1].BreakBefore);
        Assert.True(all[3].BreakBefore);
    }

    [Fact]
    public void PartialGraceProtectsWhilePausedUntilStableAndStillAllowsExplicitShorteningAndClear()
    {
        Assert.True(book.Observe([Card(Sample(95))], Now));
        clock.Advance(6 * 1440);
        Assert.True(book.Observe([Card(Sample(90))], Now));
        clock.Advance(1441);
        book = new(book.Snapshot(), Now, clock: clock);
        book.SetPaused(true, Now);
        Assert.Single(History());
        var shorter = book.CopyForEdit();
        Assert.True(shorter.Observe([], Now, 1));
        Assert.Empty(shorter.Snapshot().Series);
        var cleared = book.CopyForEdit();
        Assert.Equal(1, cleared.ClearDevice(Card(Sample(80)), new(), Now));
        Assert.Empty(cleared.Snapshot().Series);
        clock.AdvanceSeconds(119);
        Assert.False(book.Observe([], Now));
        Assert.Equal(2, Assert.Single(book.Snapshot().Series).Value.Length);
        clock.AdvanceSeconds(1);
        Assert.True(book.Observe([], Now));
        Assert.Single(Assert.Single(book.Snapshot().Series).Value);
        Assert.False(book.Observe([], Now));
    }

    [Fact]
    public void StartupGraceNeverOverflowsTheArchiveWhenTheOldestBucketWouldNormallyExpire()
    {
        const int count = 30 * 24 * 6 + 1;
        var input = new BatteryHistory(null, Now);
        input.Observe([Card(Sample(88))], Now);
        string key = Assert.Single(input.Snapshot().Series).Key;
        var series = Enumerable.Range(0, count).Select(i => new HistoryPoint(
            Now.ToUnixTimeSeconds() - (count - i) * 600L, 88, Phase.Discharging, Origin.VendorHid, false)).ToArray();
        book = new(new(new() { [key] = series }), Now, BatteryHistory.MaxDays, clock);
        book.Observe([Card(Sample(86))], Now, BatteryHistory.MaxDays);
        var saved = book.Snapshot();
        _ = new BatteryHistory(saved, Now, BatteryHistory.MaxDays);
        Assert.Equal(count, saved.Series[key].Length);
        Assert.Equal(series[0], saved.Series[key][0]);
        clock.Advance(2);
        Assert.True(book.Observe([Card(Sample(85))], Now, BatteryHistory.MaxDays));
        Assert.Equal(85, book.Snapshot().Series[key][^1].Percent);
        _ = new BatteryHistory(book.Snapshot(), Now, BatteryHistory.MaxDays);
    }
}
