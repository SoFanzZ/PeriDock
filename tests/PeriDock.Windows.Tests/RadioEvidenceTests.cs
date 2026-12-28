using PeriDock.Core;
using PeriDock.Windows.Discovery;
using static PeriDock.Windows.Discovery.BluetoothInventory;

namespace PeriDock.Windows.Tests;

public sealed class RadioEvidenceTests
{
    private const string Radio = "123456789ABC";
    private const string Other = "AB1234567890";
    private const string Id = "Bluetooth#Bluetooth01:02:03:04:05:06-12:34:56:78:9A:BC";
    private static readonly Guid Home = Guid.NewGuid();
    private static readonly Guid Foreign = Guid.NewGuid();

    [Theory]
    [InlineData("12:34:56:78:9a:bc")]
    [InlineData("12-34-56-78-9A-BC")]
    [InlineData("123456789abc")]
    public void AcceptOnlyWholeRadioAddressFormats(string value)
    {
        Assert.Equal(RadioHint(Radio), RadioHint(value));
        Assert.Equal(Radio, RemoteAddress("opaque", value, out _));
        Assert.Equal(0, MatchLevel(value, null, new([new(Radio, Home, 0)], Failure.None)).Percent);
    }

    [Theory]
    [InlineData("-123456789abc")]
    [InlineData("12:34-56:78:9A:BC")]
    [InlineData("1:23456:789abc")]
    [InlineData("123456789ABC:")]
    [InlineData("123456789ABC\n")]
    public void StrayPunctuationCannotCreateRadioIdentity(string malformed)
    {
        Assert.Null(RadioHint(malformed));
        Assert.Null(RemoteAddress("opaque", malformed, out _));
        Assert.Null(MatchLevel(malformed, null, new([new(Radio, Home, 43)], Failure.None)).Percent);
    }

    [Theory]
    [InlineData(@"BTHENUM\DEV_123456789ABC\7&0&AB1234567890_C000")]
    [InlineData(@"BTHLE\DEV_123456789ABC&AB1234567890")]
    [InlineData(@"BTHENUM\DEV_000000000000\7&0&123456789ABC")]
    [InlineData(@"BTHENUM\DEV_other\7&0&123456789ABC")]
    [InlineData(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}\7&0&123456789ABC_AB1234567890")]
    public void ContradictoryOrMalformedNativeIdentityCannotSupplyMetadata(string id) =>
        Assert.Null(DescribeNode(id, Home));

    [Theory]
    [InlineData("BluetoothLE#Bluetooth01:02:03:04:05:06-12:34:56:78:9A:BC")]
    [InlineData("Bluetooth#BluetoothLE01:02:03:04:05:06-12:34:56:78:9A:BC")]
    [InlineData(Id + "\n")]
    public void DoNotGuessFromPartialEndpointIds(string id) => Assert.Null(RemoteAddress(id, null, out _));

    [Fact]
    public void ConflictingNativeIdsCannotBecomeUnaddressedBatteryServices()
    {
        Assert.False(TryNodeAddress(@"BTHLEDEVICE\{SVC}_DEV_123456789ABC_000000000000", out var invalid));
        Assert.Null(invalid);
        Assert.False(TryNodeAddress(@"BTHHFENUM\{SVC}_DEV_123456789ABC&AB1234567890", out invalid));
        Assert.Null(invalid);
        Assert.True(TryNodeAddress(@"BTHHFENUM\{SVC}_DEV_123456789ABC&123456789abc", out var valid));
        Assert.Equal(Radio, valid);
        Assert.True(TryNodeAddress(@"BTHLEDEVICE\{SVC}\7&0", out var anonymous));
        Assert.Null(anonymous);
    }

    [Fact]
    public void RadioPriorityIsStableAcrossMixedDeviceOrder()
    {
        var props = new Dictionary<string, object> { [AepContainer] = Home };
        var random = new Random(173);
        for (int level = 0; level <= 100; level++)
        {
            Node[] entries =
            [
                new(Radio, Home, null) { Root = LinkKind.Bluetooth, Connected = true },
                new(Radio, Home, level, 0), new(Radio, Home, level),
                new(null, Home, 10, 1), new(Other, Home, 60, 1),
                new(Radio, Foreign, level, 1), new(Other, Foreign, 48)
            ];
            for (int round = 0; round < 12; round++)
            {
                random.Shuffle(entries);
                var endpoint = Resolve(Id, "Keyboard", false, props, new(entries, Failure.None));
                Assert.Equal(LinkState.Online, endpoint.Connection);
                Assert.Equal(level, endpoint.SystemPercent);
                Assert.False(endpoint.SystemCharging);
                Assert.Null(endpoint.ContainerHint);
            }
        }
    }

    [Fact]
    public void RepeatedAddressOnRootAndServiceIsNotAConflict()
    {
        var root = DescribeNode(@"BTHENUM\DEV_123456789ABC\7&0&BluetoothDevice_123456789abc", Home);
        Assert.Equal(Radio, root?.Address);
        Assert.Equal(LinkKind.Bluetooth, root?.Root);
        Assert.True(DescribeNode(@"BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}\7&0", Home)?.AudioSink);
    }

    [Fact]
    public void OnlyTheCorrectContainerMaySupplyTheSameRadiosPower()
    {
        var owned = new Node(Radio, Home, 0, 0);
        var stale = new Node(Radio, Foreign, 78, 1);
        var second = new Node(Other, Home, 15, 1);
        foreach (var order in new Node[][] { [owned, stale], [stale, owned], [second, stale, owned] })
        {
            var snapshot = new LevelSnapshot(order, Failure.None);
            Assert.Equal(new BatteryMatch(0, Failure.None, false), MatchLevel(Radio, Home, snapshot));
            var result = Resolve(Id, "Controller", false, new Dictionary<string, object> { [AepContainer] = Home }, snapshot);
            Assert.Equal(0, result.SystemPercent);
            Assert.False(result.SystemCharging);
            Assert.Equal(Failure.None, result.DiscoveryError);
        }
        Assert.Equal(new BatteryMatch(null, Failure.None), MatchLevel(Radio, Home, new([stale], Failure.None)));
        Assert.Equal(new BatteryMatch(78, Failure.None), MatchLevel(Radio, Home, new([stale], Failure.None), 78));
    }

    [Fact]
    public void TwoContainersWithMatchingNumbersAreStillAmbiguousWithoutAnOwner()
    {
        var snapshot = new LevelSnapshot([new(Radio, Home, 64, 1), new(Radio, Foreign, 64, 1)], Failure.None);
        Assert.Equal(new BatteryMatch(null, Failure.InvalidReport), MatchLevel(Radio, null, snapshot));
        Assert.Equal(new BatteryMatch(12, Failure.None, false), MatchLevel(Radio, null, snapshot, 12, 0));
    }

    [Fact]
    public void ContradictoryContainerPropertiesBlockBorrowingButPreserveOwnAepReading()
    {
        var props = new Dictionary<string, object> { [AepContainer] = Home, ["System.Devices.ContainerId"] = Foreign };
        var snapshot = new LevelSnapshot([new(null, Foreign, 51, 1), new(null, Home, 26, 0)], Failure.None);
        var ambiguous = Resolve("opaque", "Keyboard", true, props, snapshot);
        Assert.Null(ambiguous.ContainerHint);
        Assert.Null(ambiguous.SystemPercent);
        props["System.Devices.BatteryLife"] = (byte)0;
        var direct = Resolve("opaque", "Keyboard", true, props, snapshot);
        Assert.Null(direct.ContainerHint);
        Assert.Equal(0, direct.SystemPercent);
        Assert.Null(direct.SystemCharging);
    }
}
