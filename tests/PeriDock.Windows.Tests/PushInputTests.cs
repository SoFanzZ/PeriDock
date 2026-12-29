using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

// Read-only memory streams, never real HID handles.
public sealed class PushInputTests
{
    private static Endpoint Flight()
    {
        HidInterface channel = new("audio", 0x03f0, 0x0ac1, 1, 3, 0xff90, 0xff00, 64, 64, 0);
        HidInterface sibling = new("sibling", 0x03f0, 0x0ac1, 1, 3, 0xff13, 1, 62, 62, 0);
        var raw = new Endpoint(new("fixture", LinkKind.Usb), "HyperX Cloud Flight 2 Wireless",
            DeviceKind.Other, LinkState.Unknown, Interfaces: [channel, sibling]);
        return HidCatalog.Classify(raw) with { ListenOnly = true, Method = BatteryMethod.PassiveReport };
    }

    [Fact]
    public async Task HeartbeatsAndSolicitedRepliesCannotCreateOrRefreshMeasurements()
    {
        var target = HidCatalog.Match(Flight())!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.True(WindowsHid.Fits(target.Collection, request));
        Assert.Equal(HidExchange.Listen, request.Exchange);
        Assert.Equal(64, request.ReplyLength);
        Assert.Empty(request.Payload);
        // Simulate a run of unrelated traffic between two real change reports.
        var data = new byte[80 * 64];
        for (int i = 0; i < 80; i++)
        {
            byte[] frame = i switch
            {
                1 => [0x51, 2, 84],
                2 => [0xfb, 0x13, 0, 40, 0x5f],
                4 => [0xfb, 0x09, 1],
                74 => [0xfb, 0x13, 0, 255, 1],
                75 => [0xfb, 0x0a, 0],
                76 => [0xfb, 0x0a, 1],
                77 => [0x51, 2, 2],
                78 => [0xfb, 0x13, 0, 39, 0],
                _ => [0x45, 2]
            };
            frame.CopyTo(data, i * 64);
        }
        using var input = new MemoryStream(data, writable: false);
        using var claim = new MemoryStream();
        var received = new List<Observation>();
        await using var pump = new PassiveInput(input, claim, target, received.Add, () => true, new FakeTimeProvider());
        Assert.Equal(Failure.Disconnected, await pump.Completion.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(input.CanRead || claim.CanRead);
        Assert.Collection(received,
            first => Assert.Equal(40, Assert.Single(first.Cells).Percent),
            transition => Assert.Equal(Failure.Pending, transition.Error),
            final => Assert.Equal(39, Assert.Single(final.Cells).Percent));
        Assert.All(received.SelectMany(x => x.Cells), c =>
        {
            Assert.Equal(Origin.PassiveHid, c.Source);
            Assert.Equal(ChargeState.Unknown, c.Charge);
        });
    }

    [Fact]
    public async Task ExplicitQueryIsRejectedBeforeOpeningOrResolvingAnyPath()
    {
        // The discovery dependency cannot be reached before the permission guard.
        var io = new WindowsHid(null!);
        var push = Flight();
        foreach (var endpoint in new[] { push, push with { AutoReadCandidate = false } })
        {
            var error = await Assert.ThrowsAsync<DeviceException>(() =>
                io.QueryAsync(endpoint, StatusQuery.Battery, default));
            Assert.Equal(Failure.Unsupported, error.Reason);
            Assert.Equal(ReadStage.Selection, error.Stage);
        }
    }
}
