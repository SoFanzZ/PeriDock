using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class TaskbarPresenceTests
{
    private static DeviceCard Mouse(string id, LinkKind link = LinkKind.Receiver)
    {
        var clock = new Clock();
        var device = new Endpoint(new(id, link), id, DeviceKind.Mouse, LinkState.Online);
        var cell = new RecordedCell(clock.Cell(5), clock.GetUtcNow());
        var c = new ChannelView(device, LinkState.Online, Failure.None, [cell], [cell], false);
        return new(device.Id, id, new(ShowOnTaskbar: true), c, [c], false);
    }

    private static DeviceCard Offline(DeviceCard card) => card with
    {
        Active = card.Active with { State = LinkState.Offline, Error = Failure.Disconnected }
    };

    [Fact]
    public void OnlyPreviouslyLiveReceiversKeepAPlaceWithoutValuesOrDeadlinesSliding()
    {
        var p = new TaskbarPresence();
        var mouse = Mouse("a");
        var other = Mouse("b", LinkKind.NearLink);
        var down = Offline(mouse);
        Assert.Empty(p.Select([down], false, true, 0));
        Assert.True(p.Select([mouse, other], false, true, 1)[0].Warning);
        var idle = Assert.Single(p.Select([down, other], false, true, 10), d => d.WaitingForLink);
        Assert.Null(idle.Percent);
        Assert.Null(idle.HistoryPart);
        Assert.Null(idle.HistoryChannel);
        Assert.Null(idle.Parts);
        Assert.False(idle.Warning || idle.Charging || idle.Full);
        Assert.Empty(TaskbarDevices.ForGlance([down], false));
        Assert.Empty(TaskbarDevices.Select([down], false));
        var two = p.Select([down, Offline(other)], false, true, 60010);
        Assert.Equal(120010, p.NextExpiry);
        Assert.Same(two, p.Expire(two, 120009));
        var last = Assert.Single(p.Expire(two, 120010));
        Assert.Equal(other.Id, last.Id);
        Assert.Equal(180010, p.NextExpiry);
        Assert.Empty(p.Expire([last], 180010));
        Assert.Empty(p.Select([down, Offline(other)], false, true, 200010));
        Assert.Null(p.NextExpiry);
        Assert.Equal(5, Assert.Single(p.Select([mouse], false, true, 200011)).Percent);
    }

    [Fact]
    public void ExpiredActivityReadingKeepsOnlyTheSelectedSlotForTwoMinutes()
    {
        var mouse = Mouse("rx");
        var current = mouse.Active with
        {
            Device = mouse.Device with { AutomaticTrigger = AutomaticReadTrigger.Activity, PreviewProtocol = true },
            ReadingMode = ReadingMode.Automatic, PreviewEnabled = true
        };
        var stale = current with { Current = [] };
        var online = mouse with { Active = current, Channels = [current] };
        var waiting = mouse with { Active = stale, Channels = [stale] };
        Assert.True(stale.WaitingForActivity);
        Assert.False(waiting.Online);
        Assert.Equal(PanelGroup.Disconnected, waiting.PanelGroup);
        Assert.Empty(TaskbarDevices.Select([waiting], false));
        Assert.Empty(TaskbarDevices.ForGlance([waiting], false));
        var p = new TaskbarPresence();
        Assert.Empty(p.Select([waiting], false, true, 0));
        Assert.Equal(5, Assert.Single(p.Select([online], false, true, 1)).Percent);
        var idle = Assert.Single(p.Select([waiting], false, true, 2));
        Assert.True(idle.WaitingForLink);
        Assert.Null(idle.Percent);
        Assert.Null(idle.HistoryPart);
        Assert.Null(idle.HistoryChannel);
        Assert.False(idle.Warning || idle.Charging || idle.Full);
        var unavailable = waiting with { Active = stale with { ActivityProblem = ActivityIssue.ListenerUnavailable } };
        Assert.Equal(ActivityIssue.ListenerUnavailable, Assert.Single(p.Select([unavailable], false, true, 120001)).ActivityProblem);
        Assert.Equal(120002, p.NextExpiry);
        Assert.Empty(p.Select([waiting], false, true, 120002));
        Assert.Empty(p.Select([waiting], false, true, 120003));
        Assert.Equal(5, Assert.Single(p.Select([online], false, true, 120004)).Percent);
        Assert.Empty(p.Select([waiting], false, false, 120005));
        Assert.Empty(p.Select([waiting], false, true, 120006));
        p.Select([online], false, true, 120007);
        Assert.Empty(p.Select([waiting with { Active = stale with { PreviewEnabled = false } }], false, true, 120008));
    }

    [Fact]
    public void NoResponseWhileConfirmingZeroNeverShowsTheOldLevelOrZero()
    {
        var mouse = Mouse("rx");
        var p = new TaskbarPresence();
        p.Select([mouse], false, true, 0);
        var wait = mouse with { Active = mouse.Active with { State = LinkState.NoResponse, Error = Failure.Pending } };
        var tile = Assert.Single(p.Select([wait], false, true, 1));
        Assert.True(tile.WaitingForLink);
        Assert.Null(tile.Percent);
        Assert.False(tile.Warning);
        Assert.Equal(5, Assert.Single(p.Select([mouse], false, true, 5)).Percent);
        Assert.Null(p.NextExpiry);
    }

    [Fact]
    public void BoundOfflineReceiverWinsOverRemovedCableButReconnectingCableClearsThePlaceholder()
    {
        var radio = Mouse("rx");
        var cable = Offline(Mouse("usb", LinkKind.Cable)).Active with { Discovered = false };
        var settings = new Preferences
        {
            Groups = { [radio.Id] = radio.Id, [cable.Device.Id] = radio.Id },
            Devices = { [radio.Id] = radio.Options }
        };
        var p = new TaskbarPresence();
        var connected = DeviceLayout.Cards([radio.Active, cable], settings);
        Assert.Equal(5, Assert.Single(p.Select(connected, false, true, 0)).Percent);
        var offline = Offline(radio).Active;
        var asleep = DeviceLayout.Cards([offline, cable], settings);
        Assert.Equal(LinkKind.Receiver, Assert.Single(asleep).Device.Link);
        Assert.True(Assert.Single(p.Select(asleep, false, true, 10)).WaitingForLink);
        var current = cable with { Discovered = true, State = LinkState.Online, Error = Failure.Unsupported };
        Assert.Empty(p.Select(DeviceLayout.Cards([offline, current], settings), false, true, 20));
    }

    [Fact]
    public void DropOnRemovalSessionChangePauseAndPermissionLoss()
    {
        var p = new TaskbarPresence();
        var mouse = Mouse("a");
        var down = Offline(mouse);
        var c = down.Active;
        foreach (var invalid in new[] {
            down with { Active = c with { Discovered = false } },
            down with { Active = c with { BusReleased = true } },
            down with { Active = c with { Paused = true } },
            down with { Active = c with { Error = Failure.PreviewDisabled } },
            down with { Active = c with { Error = Failure.Busy } },
            down with { Active = Offline(Mouse("b")).Active },
            down with { Options = new(ShowOnTaskbar: true, Hidden: true) },
            down with { Options = new() } })
        {
            p.Select([mouse], false, true, 0);
            Assert.Empty(p.Select([invalid], false, true, 100));
            Assert.Empty(p.Select([down], false, true, 101));
        }
        foreach (var link in new[] { LinkKind.Cable, LinkKind.Usb, LinkKind.Bluetooth, LinkKind.BluetoothLE })
        {
            var other = Mouse("a", link);
            p.Select([other], false, true, 0);
            Assert.Empty(p.Select([Offline(other)], false, true, 10));
        }
        p.Select([mouse], false, true, 0);
        Assert.Empty(p.Select([down], true, true, 1));
        Assert.Empty(p.Select([down], false, true, 2));
        p.Select([mouse], false, true, 3);
        Assert.Empty(p.Select([down], false, false, 4));
    }

    [Fact]
    public void NewTaskbarSettingsSurviveRestartAndRetainOldDefaults()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var store = new JsonSettings(folder.FullName);
            var settings = new TaskbarPreferences { HideDisconnectedImmediately = true, KeepNumbers = true, MirrorDisplays = true };
            store.Save(new Preferences { Taskbar = settings });
            Assert.Equal(settings, store.Load().Value.Taskbar);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task ReconnectBurstLimitsTheAdapterAndQueuedCancellationNeverStarts()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(20));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        async Task<int> Read(CancellationToken token)
        {
            int n = Interlocked.Increment(ref started);
            if (n == 8) ready.TrySetResult();
            await release.Task.WaitAsync(token);
            return n;
        }
        var batch = Enumerable.Range(0, 16).Select(i => runner.RunAsync($"usb{i}", Read, default)).ToArray();
        try
        {
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var stop = new CancellationTokenSource();
            var cancelled = runner.RunAsync("cancel", Read, stop.Token);
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            Assert.Equal(8, Volatile.Read(ref started));
        }
        finally { release.TrySetResult(); }
        await Task.WhenAll(batch);
        Assert.Equal(16, started);
        Assert.Equal(0, runner.ActiveBuses);
    }
}
