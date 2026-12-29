using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class NinjaFeatureTests
{
    private static NativeDevices.ValueCaps Field(byte report, ushort count) =>
        new() { Report = report, Bits = 8, Count = count };

    [Theory]
    [InlineData(0xae11, "Ninjutso Sora V2", 704)]
    [InlineData(0xae1c, "Ninjutso Sora V2 1K Receiver", 704)]
    [InlineData(0xae8c, "Ninjutso Sora V2 8K", 74)]
    [InlineData(0xae8a, "Sora V2 8K Dongle", 74)]
    public void CompositeMouseUsesItsOwnStatusNameAndNeverTheKeyboardOrInput(int pid, string name, int maximum)
    {
        var status = new HidInterface("status", 0x1915, (ushort)pid, 1, 1, 0xffa0, 1, 0, 0, maximum);
        var mouse = status with { HandleKey = "input", Interface = 0, Page = 1, Usage = 2, InputLength = 7, FeatureLength = 0 };
        var keyboard = mouse with { HandleKey = "keys", Interface = 1, Usage = 6, InputLength = 16 };
        var media = keyboard with { HandleKey = "media", Page = 12, Usage = 1, InputLength = 3 };
        HidInventory.Collection Node(HidInterface port, string product) =>
            new("fixture", product, "unused", port, null, null, null);
        var endpoint = HidInventory.Assemble([Node(keyboard, "HID Keyboard Device"), Node(mouse, name),
            Node(media, "Consumer Control"), Node(status, name)]);
        Assert.Equal(DeviceKind.Mouse, endpoint.Kind);
        Assert.Equal(pid == 0xae11 ? LinkKind.Cable : LinkKind.Receiver, endpoint.Link);
        Assert.Equal(status, HidCatalog.Match(endpoint)?.Collection);
        Assert.True(endpoint.AutoReadCandidate);
        if (maximum == 74)
            Assert.Equal(AutomaticReadTrigger.Activity, endpoint.AutomaticTrigger);
        Assert.True(endpoint.PreviewProtocol);
        var wrong = HidInventory.Assemble([Node(mouse, name), Node(status, "Bootloader")]);
        Assert.Null(HidCatalog.Match(wrong));
        Assert.False(wrong.AutoReadCandidate);
    }

    [Theory]
    [InlineData(0xae11, 704)]
    [InlineData(0xae1c, 704)]
    [InlineData(0xae8a, 74)]
    [InlineData(0xae8c, 74)]
    public void AShortFeatureRequiresBothExactReportLengths(int product, int maximum)
    {
        var port = new HidInterface("vendor", 0x1915, (ushort)product, 1, 1, 0xffa0, 1, 0, 0, maximum);
        var endpoint = new Endpoint(new("fixture", LinkKind.Usb), maximum == 704 ? "Ninjutso Sora V2" :
            "Ninjutso Sora V2 8K Receiver", DeviceKind.Other, LinkState.Unknown, Interfaces: [port]);
        var request = HidCatalog.Request(HidCatalog.Match(endpoint)!, StatusQuery.Battery);
        var layout = request.FeatureLayout!.Value;
        Assert.True(WindowsHid.Fits(port, request));
        Assert.False(WindowsHid.Fits(port, request with { FeatureLayout = null }));
        Assert.False(WindowsHid.Fits(port, request with { Payload = new byte[32] }));
        Assert.False(WindowsHid.Fits(port, request with { ReplyLength = maximum }));
        Assert.False(WindowsHid.Fits(port with { FeatureLength = 32 }, request));
        Assert.False(WindowsHid.Fits(port with { FeatureLength = maximum + 1 }, request));
        var settings = Field(4, (ushort)(maximum - 1));
        var battery = Field(5, 31);
        Assert.True(NativeDevices.MatchesFeatureLayout([battery, settings], maximum, layout));
        Assert.True(NativeDevices.MatchesFeatureLayout([settings, Field(5, 2), Field(5, 29)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([settings, Field(5, 32)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([settings, Field(5, 30)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, Field(4, 32)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, settings, Field(6, 15)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, settings, Field(5, 0)], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery with { IsAlias = 1 }, settings], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery with { IsRange = 1 }, settings], maximum, layout));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, settings], maximum, layout with { OtherId = 5 }));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, settings], maximum, layout with { Id = 0 }));
        Assert.False(NativeDevices.MatchesFeatureLayout([battery, settings], maximum + 1, layout));
    }

    [Theory]
    [InlineData(0xae11)]
    [InlineData(0xae1c)]
    [InlineData(0xac11)]
    [InlineData(0xac12)]
    [InlineData(0xac13)]
    public void OriginalInterfacesCanRenumberAValidatedVendorMailboxWithoutChangingThePhysicalInterface(int product)
    {
        var port = new HidInterface("vendor", 0x1915, (ushort)product, 1, 1, 0xffa0, 1, 0, 0, 704);
        string prefix = $@"\\?\HID#VID_1915&PID_{product:X4}";
        Assert.True(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col04#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_02&Col04#fixture", port));
        Assert.True(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#fixture", port));
        Assert.True(WindowsHid.MatchesFeaturePath(prefix + "&mi_01&col0a#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#fixture", port with { InputLength = 1 }));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#fixture", port with { OutputLength = 1 }));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#fixture", port with { FeatureLength = 74 }));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#fixture", port with { Interface = 0 }));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col00#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col0Z#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col03#", port));
        Assert.Equal(product is 0xac11 or 0xac12 or 0xac13,
            WindowsHid.MatchesFeaturePath(prefix + "&MI_01#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "&MI_01&Col040#fixture", port));
        Assert.False(WindowsHid.MatchesFeaturePath(prefix + "#fixture&MI_01&Col04#", port));
    }

    [Theory]
    [InlineData(0xae1c, 0x0200, LinkKind.Receiver)]
    [InlineData(0xae11, 0x0100, LinkKind.Cable)]
    public void SoraDataMinimaAreRestrictedToTheTwoObservedRevisionsAndTheirCompleteTopology(int pid,
        int revision, LinkKind link)
    {
        // Metadata only, from the two descriptor summaries in MyFinder #2904.
        // The subsequent status transaction is synthetic, not a hardware test.
        var port = new HidInterface("status", 0x1915, (ushort)pid, (ushort)revision, 1, 0xffa0, 1, 0, 0, 704);
        var pointer = port with { HandleKey = "pointer", Interface = 0, Page = 1, Usage = 2, InputLength = 7, FeatureLength = 0 };
        var auxiliary = pointer with { HandleKey = "aux", Interface = 1, InputLength = 8 };
        var keys = auxiliary with { HandleKey = "keys", Usage = 6, InputLength = 16 };
        var media = auxiliary with { HandleKey = "media", Page = 12, Usage = 1, InputLength = 3 };
        HidInventory.Collection Node(HidInterface p) => new("fixture", "Ninjutso Sora V2", "unused", p,
            DeviceNames.ContainerHint(Guid.Parse("40B58D5A-FDBB-4AED-BA15-C980C8D0F8BD")), null, null);
        var endpoint = HidInventory.Assemble([Node(port), Node(pointer), Node(auxiliary), Node(keys), Node(media)]);
        Assert.Equal(link, endpoint.Link);
        Assert.True(endpoint.AutoReadCandidate);
        var request = HidCatalog.Request(HidCatalog.Match(endpoint)!, StatusQuery.Battery);
        string prefix = $@"\\?\hid#vid_1915&pid_{pid:x4}&mi_01&col";
        string path = prefix + "04#fixture";
        bool Allowed(Endpoint e) => WindowsHid.MatchesSoraMinimumFingerprint(e, port, path, request);
        Assert.True(Allowed(endpoint));
        Assert.True(Allowed(endpoint with { Interfaces = [media, keys, auxiliary, pointer, port] }));
        Assert.Equal(link == LinkKind.Receiver, Allowed(endpoint with { Name = "Ninjutso Sora V2 Receiver" }));
        Assert.Equal(link == LinkKind.Cable, Allowed(endpoint with { Name = "Sora V2 Wired" }));
        Assert.False(Allowed(endpoint with { Name = "Sora V2 8K Receiver" }));
        Assert.False(Allowed(endpoint with { Name = "Sora V2 DFU" }));
        Assert.False(Allowed(endpoint with { ContainerHint = null }));
        Assert.False(Allowed(endpoint with { Key = endpoint.Key with { Slot = 2 } }));
        Assert.False(Allowed(endpoint with { UsbMatch = UsbMatch.Ambiguous }));
        Assert.False(Allowed(endpoint with { PreviewProtocol = false }));
        Assert.False(Allowed(endpoint with { Interfaces = [port, pointer, auxiliary, keys] }));
        Assert.False(Allowed(endpoint with { Interfaces = [port, pointer, auxiliary, keys, keys] }));
        Assert.False(Allowed(endpoint with { Interfaces = [port, pointer, auxiliary, keys, media with { InputLength = 4 }] }));
        var alternate = port with { Revision = 0x0300 };
        Assert.False(WindowsHid.MatchesSoraMinimumFingerprint(endpoint with
        {
            Interfaces = endpoint.Interfaces!.Select(x => x with { Revision = 0x0300 }).ToArray()
        }, alternate, path, request));
        Assert.False(WindowsHid.MatchesSoraMinimumFingerprint(endpoint, port, prefix + "03#fixture", request));
        Assert.False(WindowsHid.MatchesSoraMinimumFingerprint(endpoint, port, path, request with { ReplyLength = 704 }));
        request.Payload[1] = 0x0d;
        Assert.False(Allowed(endpoint));
        request.Payload[1] = 0x15;
        request.Payload[^1] = 1;
        Assert.False(Allowed(endpoint));
    }

    [Fact]
    public void BothMinimumBitCountsAreRequiredAndNeverReplaceFullReportVerificationOnOtherProducts()
    {
        var layout = new FeatureReportLayout(5, 32, 4, 704);
        var first = Field(4, 2);
        var second = Field(5, 2);
        Assert.False(NativeDevices.MatchesFeatureLayout([first, second], 704, layout));
        Assert.True(NativeDevices.MatchesSoraDataMinima([first, second], 704, layout));
        Assert.True(NativeDevices.MatchesSoraDataMinima([Field(5, 1), first, Field(5, 1)], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, second], 74, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, second], 704, layout with { Length = 3 }));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, second, Field(6, 1)], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, second with { IsAlias = 1 }], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, second with { IsRange = 1 }], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, Field(5, 1)], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([first, Field(5, 31)], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([Field(4, 703), second], 704, layout));
        Assert.False(NativeDevices.MatchesSoraDataMinima([Field(4, 703), Field(5, 30)], 704, layout));
    }

    [Theory]
    [InlineData(0xae1c, 704)]
    [InlineData(0xae8c, 74)]
    public async Task OneStatusRequestAllowsOnlyBoundedReadsAndStopsWhenConsentOrDeviceChanges(int pid, int length)
    {
        var port = new HidInterface("status", 0x1915, (ushort)pid, 1, 1, 0xffa0, 1, 0, 0, length);
        var status = HidCatalog.Request(new(HidProtocol.NinjaStatus, port, "Ninjutso Sora V2", Vendor.Other,
            DeviceKind.Mouse, LinkKind.Receiver), StatusQuery.Battery);
        int sets = 0, gets = 0;
        bool provideAnswer = false;
        void Mailbox(byte[] packet, bool send)
        {
            Assert.Equal(length, packet.Length);
            Assert.False(packet.AsSpan(32).ContainsAnyExcept((byte)0));
            Assert.Equal(5, packet[0]);
            if (send)
            {
                Assert.Equal(0x15, packet[1]);
                sets++;
                return;
            }
            status.Payload.CopyTo(packet, 0);
            packet[^1] = 0xff; // Padding is not part of report 05.
            if (++gets == 3 && provideAnswer)
            {
                packet[9] = 41;
                packet[12] = 1;
            }
        }

        var timeout = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferFeatureAsync(port, status, Mailbox, () => { }, default));
        Assert.Equal(Failure.Timeout, timeout.Reason);
        Assert.Equal(ReadStage.Echo, timeout.Stage);
        Assert.Equal((1, 3), (sets, gets));

        sets = gets = 0;
        provideAnswer = true;
        var reading = await WindowsHid.TransferFeatureAsync(port, status, Mailbox, () => { }, default);
        Assert.Equal(32, reading.Length);
        Assert.Equal(41, reading.Span[9]);
        Assert.Equal((1, 3), (sets, gets));

        sets = gets = 0;
        var revoked = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferFeatureAsync(port, status, Mailbox, () =>
            {
                if (sets > 0) throw new DeviceException(Failure.PreviewDisabled);
            }, default));
        Assert.Equal(Failure.PreviewDisabled, revoked.Reason);
        Assert.Equal((1, 0), (sets, gets));

        sets = gets = 0;
        var mismatch = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferFeatureAsync(port with { FeatureLength = length + 1 }, status, Mailbox, () => { }, default));
        Assert.Equal(ReadStage.ReportLayout, mismatch.Stage);
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WindowsHid.TransferFeatureAsync(port, status, Mailbox, () => { }, stop.Token));
        Assert.Equal((0, 0), (sets, gets));
    }

    [Fact]
    public async Task AStaleOrUnrelatedReceivedFrameIsNotAStatusEcho()
    {
        var port = new HidInterface("status", 0x1915, 0xae1c, 0x0200, 1, 0xffa0, 1, 0, 0, 704);
        var request = HidCatalog.Request(new(HidProtocol.NinjaStatus, port, "Ninjutso Sora V2", Vendor.Other,
            DeviceKind.Mouse, LinkKind.Receiver), StatusQuery.Battery);
        int sets = 0;
        var error = await Assert.ThrowsAsync<DeviceException>(() => WindowsHid.TransferFeatureAsync(port, request,
            (data, set) =>
            {
                if (set) sets++;
                else data[1] = 0x0d;
            }, () => { }, default));
        Assert.Equal(1, sets);
        Assert.Equal(Failure.Timeout, error.Reason);
        Assert.Equal(ReadStage.Receive, error.Stage);
    }

    [Fact]
    public async Task OfflineMailboxMaySettleWithoutAnotherStatusCommand()
    {
        var port = new HidInterface("status", 0x1915, 0xae1c, 1, 1, 0xffa0, 1, 0, 0, 704);
        var status = HidCatalog.Request(new(HidProtocol.NinjaStatus, port, "Ninjutso Sora V2", Vendor.Other,
            DeviceKind.Mouse, LinkKind.Receiver), StatusQuery.Battery);
        int sets = 0, gets = 0;
        bool waking = true;
        void Transfer(byte[] data, bool set)
        {
            if (set) { sets++; return; }
            gets++;
            status.Payload.CopyTo(data, 0);
            data[9] = 71;
            if (waking && gets > 1) data[12] = 1;
        }
        var answer = await WindowsHid.TransferFeatureAsync(port, status, Transfer, () => { }, default);
        Assert.Equal(1, answer.Span[12]);
        Assert.Equal((1, 2), (sets, gets));
        sets = gets = 0;
        waking = false;
        answer = await WindowsHid.TransferFeatureAsync(port, status, Transfer, () => { }, default);
        Assert.Equal(0, answer.Span[12]);
        Assert.Equal((1, 3), (sets, gets));
    }

    [Fact]
    public void ModernStatusPortCanCoexistOnlyWithTheKnownDistinctLargerSibling()
    {
        var status = new HidInterface("status", 0x093a, 0xeb02, 1, 2, 0xff01, 1, 0, 0, 16);
        var sibling = status with { HandleKey = "larger", FeatureLength = 64 };
        var device = new Endpoint(new("fixture", LinkKind.Usb), "Ninjutso Sora V3 Receiver", DeviceKind.Other,
            LinkState.Unknown, Interfaces: [sibling, status]);
        var target = HidCatalog.Match(device)!;
        Assert.Equal(status, target.Collection);
        Assert.False(target.AutoReadCandidate);
        Assert.Equal(status, HidCatalog.Match(device with { Interfaces = [status, sibling] })?.Collection);
        Assert.Null(HidCatalog.Match(device with { Interfaces = [sibling] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [status, sibling with { FeatureLength = 15 }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [status, sibling with { Interface = 1 }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [status, sibling with { HandleKey = "status" }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [status, sibling, status with { HandleKey = "alias" }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [status, sibling, sibling with { HandleKey = "alias" }] }));
        foreach (var query in new[] { StatusQuery.ReceiverLink, StatusQuery.Battery, StatusQuery.Charging })
        {
            var request = HidCatalog.Request(target, query);
            var layout = request.FeatureLayout!.Value;
            Assert.True(WindowsHid.Fits(status, request));
            Assert.False(WindowsHid.Fits(sibling, request));
            Assert.True(NativeDevices.MatchesFeatureLayout([Field(6, 15)], 16, layout));
            Assert.False(NativeDevices.MatchesFeatureLayout([Field(5, 15)], 16, layout));
            Assert.False(NativeDevices.MatchesFeatureLayout([Field(6, 15), Field(0, 15)], 16, layout));
        }
    }
}
