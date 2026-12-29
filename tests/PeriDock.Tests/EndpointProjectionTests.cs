using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EndpointProjectionTests
{
    [Fact]
    public void AnEndpointCopyTracksChannelChangesWithoutReusingAFormerOwnersId()
    {
        var original = new Endpoint(new("one", LinkKind.Receiver, 1), "Mouse", DeviceKind.Mouse, LinkState.Unknown);
        var named = original with { Label = "名称" };
        var second = named with { Key = named.Key with { Slot = 2 } };
        var child = second with { Key = second.Key with { Child = new string('A', 32) } };
        var next = child with { Key = child.Key with { Child = new string('B', 32) } };
        var wired = next with { Key = new("two", LinkKind.Cable) };
        var restored = wired with { Key = original.Key, Label = original.Label };
        Assert.Same(original.Id, named.Id);
        Assert.Equal(original, restored);
        Assert.Equal(original.GetHashCode(), restored.GetHashCode());
        Endpoint[] paths = [original, second, child, next, wired];
        Assert.Equal(paths.Length, paths.Select(p => p.Id).Distinct().Count());
        foreach (var path in paths)
        {
            Assert.Equal(path.Key.Id, path.Id);
            Assert.True(ChannelKey.TryParse(path.Id, out var key));
            Assert.Equal(key, path.Key);
        }
    }

    [Theory]
    [InlineData(LinkKind.Receiver, LinkKind.Bluetooth)]
    [InlineData(LinkKind.NearLink, LinkKind.BluetoothLE)]
    [InlineData(LinkKind.Receiver, LinkKind.Cable)]
    public void ExpiredRadioDoesNotMaskAnotherModeWithIndependentConnectionEvidence(LinkKind radio, LinkKind direct)
    {
        var time = DateTimeOffset.UnixEpoch.AddDays(1);
        var endpoint = new Endpoint(new("a", radio), "Mouse", DeviceKind.Mouse, LinkState.Online,
            ConfirmedIdentity: "same-group");
        var old = new RecordedCell(new(Cell.Main, 10, null, Origin.VendorHid, time, time), time);
        var expired = new ChannelView(endpoint, LinkState.Online, Failure.None, [old], [], false);
        var online = new ChannelView(endpoint with { Key = new("z", direct) },
            LinkState.Online, Failure.Unsupported, [], [], false);
        foreach (var channels in new[] { new[] { expired, online }, new[] { online, expired } })
        {
            var card = Assert.Single(DeviceLayout.Cards(channels, new()));
            Assert.Same(online, card.Active);
            Assert.True(card.Online);
            Assert.Null(card.Percent);
        }
        var single = Assert.Single(DeviceLayout.Cards([expired], new()));
        Assert.False(single.Online);
        Assert.Null(single.Percent);
    }

    [Fact]
    public void EveryModeKeepsTheOriginalTieBreaksAcrossMixedBatteryAndConnectionStates()
    {
        var random = new Random(9931);
        var now = DateTimeOffset.UnixEpoch.AddDays(100);
        var prefs = new Preferences();
        for (int round = 0; round < 768; round++)
        {
            int count = 1 + round % 12;
            var routes = new ChannelView[count];
            for (int i = 0; i < count; i++)
            {
                var link = (LinkKind)random.Next(5);
                var state = (LinkState)random.Next(4);
                var device = new Endpoint(new($"usb{i}", link), "Mouse", DeviceKind.Mouse, state,
                    ConfirmedIdentity: "same-group");
                var at = now.AddMinutes(-random.Next(6));
                bool measured = random.Next(2) == 1;
                var reading = new RecordedCell(new(Cell.Main, random.Next(101), null,
                    measured ? Origin.VendorHid : Origin.Windows, at, measured ? at : null, ChargeState.Unknown), at);
                routes[i] = new(device, state, random.Next(6) == 1 ? Failure.Pending : Failure.None,
                    random.Next(3) == 1 ? [] : [reading], random.Next(3) == 1 ? [] : [reading],
                    random.Next(4) == 0)
                {
                    Discovered = random.Next(4) != 0, BusReleased = random.Next(6) == 0
                };
            }
            random.Shuffle(routes);
            // Preserve the original tie-breakers. An expired receiver alone
            // cannot confirm the child is online, even when USB is present.
            var expected = routes.OrderByDescending(x => x.DisplayReading != null)
                .ThenByDescending(x => x.Discovered && !x.Paused && x.State == LinkState.Online &&
                    !(x.Device.Link is LinkKind.Receiver or LinkKind.NearLink &&
                        x.Last.Count > 0 && x.Current.Count == 0 && x.Error == Failure.None &&
                        !x.BusReleased && !x.WaitingAfterCharge))
                .ThenByDescending(x => x.State != LinkState.Offline)
                // A remembered unplugged cable must not mask a present receiver's offline state.
                .ThenByDescending(x => x.Discovered && !x.Paused)
                .ThenByDescending(x => !x.Paused && x.Device.IsWired)
                .ThenByDescending(x => x.Current.Any(c => c.Value.SampledAt.HasValue))
                .ThenByDescending(x => x.LastSuccess)
                .ThenBy(x => x.Device.Id, StringComparer.Ordinal).ToArray();
            var card = Assert.Single(DeviceLayout.Cards(routes, prefs));
            Assert.Same(expected[0], card.Active);
            Assert.Equal(expected.Length, card.Channels.Count);
            for (int i = 0; i < count; i++) Assert.Same(expected[i], card.Channels[i]);
        }
    }
}
