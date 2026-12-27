using System.Text.Json;
using PeriDock.Application;
using PeriDock.Application.Services.Extensions;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class WidgetSubscriptionTests
{
    private readonly Clock clock = new();
    private readonly WidgetIdentity client = new("fixture-publisher", "fixture-gauge", 1, 1, 1);

    private DeviceCard Card(int level = 56, long transport = 9, string id = "private-device", bool approx = false)
    {
        var endpoint = new Endpoint(new(id, LinkKind.BluetoothLE), "private bluetooth name",
            DeviceKind.Headset, LinkState.Online, ConfirmedIdentity: "private serial");
        var cell = clock.Cell(level, charge: ChargeState.Charging,
            source: approx ? Origin.BluetoothAdvert : Origin.Gatt) with { TenPercentSteps = approx };
        var reading = new RecordedCell(cell, clock.GetUtcNow());
        var channel = new ChannelView(endpoint, LinkState.Online, Failure.None, [reading], [reading], false)
            { PreviewSession = 8, TransportSession = transport };
        return new("private-group", "private alias", new("other alias"), channel, [channel], false);
    }

    private DeviceSnapshot Frame(params DeviceCard[] cards) => new(clock.GetUtcNow(), cards, ListOrder.Custom, 7);
    private WidgetGrant Grant(WidgetFields fields = WidgetFields.Level, int minutes = 15) =>
        new(client, fields, TimeSpan.FromMinutes(minutes), Card(), clock);
    private WidgetSubscription Open(WidgetFields fields = WidgetFields.Level, int minutes = 15) =>
        Assert.IsType<WidgetSubscription>(WidgetSubscription.Open(client, Grant(fields, minutes), Card()));

    [Fact]
    public void DefaultDenyAndScopeIncludeTheActualGrantAndTransport()
    {
        var grant = Grant();
        Assert.Null(WidgetSubscription.Open(client, null, Card()));
        Assert.Null(WidgetSubscription.Open(client, Grant(WidgetFields.None), Card()));
        Assert.Null(WidgetSubscription.Open(client, Grant(WidgetFields.Charge), Card()));
        Assert.Null(WidgetSubscription.Open(client, Grant((WidgetFields)5), Card()));
        Assert.Null(WidgetSubscription.Open(client, Grant(minutes: 31), Card()));
        Assert.Null(WidgetSubscription.Open(client, grant, Card(transport: 10)));
        Assert.Null(WidgetSubscription.Open(client, grant, Card(id: "same display name")));
        Assert.Null(WidgetSubscription.Open(client with { Api = 2 }, grant, Card()));
        Assert.Null(WidgetSubscription.Open(client with { Publisher = "other" }, grant, Card()));
        Assert.Null(WidgetSubscription.Open(client, grant, Card() with { Id = "other" }));
        Assert.Null(WidgetSubscription.Open(client, grant, Card() with { Options = new(Hidden: true) }));
        using var first = WidgetSubscription.Open(client, grant, Card());
        Assert.NotNull(first);
        Assert.Null(WidgetSubscription.Open(client, grant, Card()));
        var expired = Grant(minutes: 1);
        clock.Advance();
        Assert.Null(WidgetSubscription.Open(client, expired, Card()));
    }

    [Fact]
    public void AnIneligibleGrantCannotBecomeValidWhenThePanelChanges()
    {
        var shown = Card();
        var denied = new[]
        {
            shown with { Options = new(Paused: true) },
            shown with { Options = new(Hidden: true) },
            shown with { Active = shown.Active with { State = LinkState.Offline } },
            shown with { Active = shown.Active with { BusReleased = true } }
        };
        foreach (var item in denied)
        {
            var permission = new WidgetGrant(client, WidgetFields.Level, TimeSpan.FromMinutes(1), item, clock);
            Assert.Null(WidgetSubscription.Open(client, permission, shown));
        }
    }

    [Fact]
    public void UpgradeReceivesTheLastLevelOnlyWhileTheOriginalEvidenceIsLive()
    {
        using var stream = Open();
        stream.Publish(1, Frame(Card(40, approx: true)));
        Assert.True(stream.TryTake(out _));
        Assert.True(stream.TryUpdate(client with { Version = 2 }, WidgetFields.Level));
        Assert.False(stream.TryTake(out _));
        clock.AdvanceSeconds(1);
        Assert.True(stream.TryTake(out var level));
        Assert.Equal(40, level.Percent);
        Assert.True(stream.TryUpdate(client with { Version = 3 }, WidgetFields.Level));
        clock.Advance(5);
        Assert.True(stream.TryTake(out var cleared));
        Assert.Equal("Unavailable", cleared.State);
        Assert.Null(cleared.Percent);
    }

    [Fact]
    public void ConcurrentConsumersCannotShareOneGrant()
    {
        var card = Card();
        var grant = Grant();
        var subscriptions = new WidgetSubscription?[64];
        Parallel.For(0, subscriptions.Length, i => subscriptions[i] = WidgetSubscription.Open(client, grant, card));
        using var winner = Assert.Single(subscriptions.OfType<WidgetSubscription>());
        winner.Revoke();
        Assert.True(winner.TryTake(out var end));
        Assert.Equal("Revoked", end.State);
        Assert.Null(WidgetSubscription.Open(client, grant, card));
    }

    [Fact]
    public void OnlyApprovedFieldsAreSentWithIndependentTokensAndCorrectGranularity()
    {
        using var onlyLevel = Open();
        using var alsoCharge = Open(WidgetFields.Level | WidgetFields.Charge);
        var frame = Frame(Card(60, approx: true));
        onlyLevel.Publish(1, frame);
        alsoCharge.Publish(1, frame);
        Assert.True(onlyLevel.TryTake(out var first));
        Assert.True(alsoCharge.TryTake(out var second));
        Assert.NotEqual(first.Device, second.Device);
        Assert.Equal(60, first.Percent);
        Assert.True(first.Approximate);
        Assert.Null(first.Charge);
        Assert.Equal("Charging", second.Charge);
        var json = JsonSerializer.Serialize(second);
        Assert.DoesNotContain("private", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alias", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fixture", json, StringComparison.OrdinalIgnoreCase);
        Assert.InRange(json.Length, 1, 256);
    }

    [Fact]
    public void DuplicateLateAndBurstFramesUseOneLatestSlotAndNeverIncreasePolling()
    {
        using var stream = Open();
        var first = Frame(Card(10));
        var last = Frame(Card(37));
        stream.Publish(1, first);
        Assert.True(stream.TryTake(out var initial));
        for (int i = 2; i <= 1024; i++) stream.Publish(i, last);
        stream.Publish(1023, first);
        stream.Publish(1024, Frame());
        Assert.False(stream.TryTake(out _));
        clock.AdvanceSeconds(1);
        Assert.True(stream.TryTake(out var latest));
        Assert.Equal(37, latest.Percent);
        Assert.Equal(initial.Sequence + 1, latest.Sequence);
        Assert.False(stream.TryTake(out _));
        stream.Publish(1025, last);
        clock.AdvanceSeconds(1);
        Assert.False(stream.TryTake(out _));
    }

    [Theory]
    [InlineData("revoke", "Revoked")]
    [InlineData("missing", "Disconnected")]
    [InlineData("replace", "Disconnected")]
    [InlineData("duplicate", "Disconnected")]
    [InlineData("other-mode", "Disconnected")]
    [InlineData("pause", "Disconnected")]
    [InlineData("failure", "Failed")]
    [InlineData("expire", "Expired")]
    public void WithdrawalAlwaysBeatsQueuedLevelsAndCannotRevive(string action, string expected)
    {
        using var stream = Open(minutes: 2);
        stream.Publish(1, Frame(Card()));
        switch (action)
        {
            case "revoke": stream.Revoke(); break;
            case "missing": stream.Publish(2, Frame()); break;
            case "replace": stream.Publish(2, Frame(Card(transport: 10))); break;
            case "duplicate": stream.Publish(2, Frame(Card(), Card())); break;
            case "other-mode": stream.Publish(2, Frame(Card(id: "other"))); break;
            case "pause": stream.Publish(2, Frame(Card() with { Options = new(Paused: true) })); break;
            case "expire": clock.Advance(2); break;
            case "failure":
                for (int i = 0; i < 3; i++)
                {
                    Assert.True(stream.TryTake(out var attempt));
                    stream.DeliveryCompleted(attempt, false);
                    clock.AdvanceSeconds(1);
                }
                break;
        }
        stream.Publish(3, Frame(Card()));
        Assert.True(stream.TryTake(out var value));
        Assert.Equal(expected, value.State);
        Assert.Null(value.Percent);
        Assert.Null(value.Charge);
        Assert.Null(value.Approximate);
        Assert.False(stream.TryTake(out _));
        Assert.False(stream.TryUpdate(client with { Version = 2 }, WidgetFields.Level));
        stream.Revoke();
        Assert.False(stream.TryTake(out _));
    }

    [Fact]
    public void IncompatibleUpdateRollsBackWithoutDroppingTheOldLeaseOrRestoringItsLifetime()
    {
        using var stream = Open(minutes: 2);
        stream.Publish(1, Frame(Card()));
        var v2 = client with { Version = 2 };
        Assert.False(stream.TryUpdate(v2 with { Behavior = 2 }, WidgetFields.Level));
        Assert.False(stream.TryUpdate(v2 with { Id = "other" }, WidgetFields.Level));
        Assert.False(stream.TryUpdate(v2, WidgetFields.Level | WidgetFields.Charge));
        Assert.True(stream.TryTake(out var value));
        Assert.Equal(56, value.Percent);
        Assert.Null(value.Charge);
        clock.Advance();
        Assert.True(stream.TryUpdate(v2, WidgetFields.Level));
        Assert.False(stream.TryUpdate(client, WidgetFields.Level));
        clock.Advance();
        Assert.True(stream.TryTake(out var end));
        Assert.Equal("Expired", end.State);
    }

    [Fact]
    public void StaleQueuedValueAndWallClockCorrectionDoNotRefreshEvidence()
    {
        using var stream = Open();
        var frame = Frame(Card(80, approx: true));
        stream.Publish(1, frame);
        clock.Advance(5);
        clock.AdjustClock(-5);
        stream.Publish(2, frame);
        Assert.True(stream.TryTake(out var message));
        Assert.Equal("Unavailable", message.State);
        Assert.Null(message.Percent);
        clock.AdvanceSeconds(2);
        stream.Publish(3, Frame(Card(40, approx: true)));
        Assert.True(stream.TryTake(out var next));
        Assert.Equal(40, next.Percent);
        clock.AdjustClock(5);
        Assert.True(stream.TryTake(out var cleared));
        Assert.Equal("Unavailable", cleared.State);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WallClockRollbackCannotResurrectAnExpiredReading(bool delivered)
    {
        using var stream = Open();
        var original = Frame(Card(60, approx: true));
        stream.Publish(1, original);
        if (delivered) Assert.True(stream.TryTake(out _));
        clock.AdjustClock(5);
        if (!delivered) stream.Publish(2, original);
        Assert.True(stream.TryTake(out var expired));
        Assert.Equal("Unavailable", expired.State);
        clock.AdjustClock(-5);
        clock.AdvanceSeconds(2);
        stream.Publish(3, original);
        Assert.False(stream.TryTake(out _));
        stream.Publish(4, Frame(Card(50, approx: true)));
        Assert.True(stream.TryTake(out var fresh));
        Assert.Equal(50, fresh.Percent);
    }

    [Fact]
    public void SourceChangeAtTheSameTimeNeverExtendsTheShorterLifetime()
    {
        using var stream = Open();
        stream.Publish(1, Frame(Card(52)));
        var coarse = Frame(Card(50, approx: true));
        stream.Publish(2, coarse);
        clock.Advance(5);
        Assert.True(stream.TryTake(out var value));
        Assert.Equal("Unavailable", value.State);
        Assert.Null(value.Percent);
    }

    [Fact]
    public void OnlyOneCompletionForTheLatestDeliveryCanChangeTheMailbox()
    {
        using var first = Open();
        using var other = Open();
        var frame = Frame(Card());
        first.Publish(1, frame);
        other.Publish(1, frame);
        Assert.True(first.TryTake(out var original));
        Assert.True(other.TryTake(out var unrelated));
        first.DeliveryCompleted(unrelated, false);
        first.DeliveryCompleted(original, true);
        for (int i = 0; i < 5; i++) first.DeliveryCompleted(original, false);
        clock.AdvanceSeconds(1);
        Assert.False(first.TryTake(out _));
        first.Publish(2, Frame(Card(40)));
        Assert.True(first.TryTake(out var update));
        first.DeliveryCompleted(original, false);
        first.DeliveryCompleted(update, true);
        clock.AdvanceSeconds(1);
        Assert.False(first.TryTake(out _));
        first.Publish(3, Frame(Card(20)));
        Assert.True(first.TryTake(out var level));
        Assert.True(first.TryUpdate(client with { Version = 2 }, WidgetFields.Level));
        for (int i = 0; i < 5; i++) first.DeliveryCompleted(level, false);
        clock.AdvanceSeconds(1);
        Assert.True(first.TryTake(out var replay));
        Assert.Equal(20, replay.Percent);
        first.Revoke();
        first.DeliveryCompleted(replay, false);
        Assert.True(first.TryTake(out var end));
        Assert.Equal("Revoked", end.State);
    }

    [Fact]
    public void DelayedFailureDoesNotResurrectAWithdrawnOrNewerValue()
    {
        using var sub = Open();
        sub.Publish(1, Frame(Card()));
        Assert.True(sub.TryTake(out var old));
        sub.Publish(2, Frame(Card(14)));
        sub.DeliveryCompleted(old, false);
        clock.AdvanceSeconds(1);
        Assert.True(sub.TryTake(out var newer));
        Assert.Equal(14, newer.Percent);
        var card = Card();
        sub.Publish(3, Frame(card with { Active = card.Active with { Current = [] } }));
        sub.DeliveryCompleted(newer, false);
        Assert.True(sub.TryTake(out var withdrawn));
        Assert.Equal("Unavailable", withdrawn.State);
        Assert.Null(withdrawn.Percent);
    }

    [Fact]
    public void ConsumerFailureRetriesAtMostThreeTimesWithoutBlockingAnotherReader()
    {
        using var faulty = Open();
        using var independent = Open();
        var frame = Frame(Card());
        faulty.Publish(1, frame);
        independent.Publish(1, frame);
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            Assert.True(faulty.TryTake(out var update));
            Assert.Equal(attempt, update.Sequence);
            Assert.Equal(56, update.Percent);
            faulty.DeliveryCompleted(update, false);
            if (attempt < 3) Assert.False(faulty.TryTake(out _));
            clock.AdvanceSeconds(1);
        }
        Assert.True(faulty.TryTake(out var stopped));
        Assert.Equal("Failed", stopped.State);
        Assert.Null(stopped.Percent);
        Assert.True(independent.TryTake(out var live));
        Assert.Equal(56, live.Percent);
        independent.DeliveryCompleted(live, true);
    }

    [Fact]
    public async Task ConsumerTrafficAndWithdrawalCannotDispatchHardwareOrExposeOldFrames()
    {
        var inventory = new Inventory(Card().Device);
        int reads = 0;
        var source = new TestBrand((_, _) =>
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(Observation.Report(clock.Cell(82)));
        });
        await using var monitor = new DeviceMonitor(inventory, [source], new(), clock);
        await monitor.RefreshAsync();
        var frame = monitor.Capture();
        var owner = Assert.Single(frame.Cards);
        var grant = new WidgetGrant(client, WidgetFields.Level, TimeSpan.FromMinutes(1), owner, clock);
        using var stream = Assert.IsType<WidgetSubscription>(WidgetSubscription.Open(client, grant, owner));
        Parallel.For(1, 1001, sequence => stream.Publish(sequence, frame));
        stream.Revoke();
        Assert.True(stream.TryTake(out var value));
        Assert.Equal("Revoked", value.State);
        Assert.Null(value.Percent);
        Assert.False(stream.TryTake(out _));
        Assert.Equal(1, reads);
        Assert.Equal(1, inventory.ScanCount);
    }

    [Fact]
    public void UnloadingDropsPendingFramesAndLeavesNoResumableGrant()
    {
        using var stream = Open();
        stream.Publish(1, Frame(Card()));
        stream.Dispose();
        stream.Dispose();
        stream.Publish(2, Frame(Card()));
        Assert.False(stream.TryTake(out _));
        Assert.False(stream.TryUpdate(client with { Version = 2 }, WidgetFields.Level));
    }
}
