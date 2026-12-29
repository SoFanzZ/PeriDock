using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class GattBatteryComponentTests
{
    private static readonly GattBatteryComponent Left = GattBatteryComponent.From(
        "bas-0005", BatteryPosition.Left, 0x010d, true);

    [Theory]
    [InlineData("0329000D0142", 1, 66, ChargeState.Charging)]
    [InlineData("0329000D0100", 1, 0, ChargeState.Charging)]
    [InlineData("0141000D01", 2, 72, ChargeState.Discharging)]
    [InlineData("000100", 2, 72, ChargeState.Unknown)]
    public async Task ACompleteStatusSavesOneUncachedRead(string status, int expectedReads, int level, ChargeState charge)
    {
        int count = 0;
        var result = await Left.ReadAsync(true, true, TimeProvider.System, details =>
        {
            Assert.Equal(count++ == 0, details);
            return Task.FromResult((Failure.None, details ? Convert.FromHexString(status) : new byte[] { 72 }));
        });
        Assert.Equal(expectedReads, count);
        Assert.Null(result.Absent);
        Assert.Equal(Failure.None, result.Error);
        Assert.Equal("left", result.Cell?.Part);
        Assert.Equal(BatteryPosition.Left, result.Cell?.Position);
        Assert.Equal(level, result.Cell?.Percent);
        Assert.Equal(charge, result.Cell?.Charge);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AccessDeniedAsAnExceptionBehavesLikeAStatusCode(bool status)
    {
        int count = 0;
        var result = await Left.ReadAsync(true, status, TimeProvider.System, details =>
        {
            count++;
            if (details || !status) throw new UnauthorizedAccessException();
            return Task.FromResult((Failure.None, new byte[] { 39 }));
        });
        Assert.Equal(status ? 2 : 1, count);
        Assert.Equal(status ? Failure.None : Failure.AccessDenied, result.Error);
        Assert.Equal(status ? 39 : (int?)null, result.Cell?.Percent);
        Assert.Null(result.Absent);
    }

    [Fact]
    public async Task CancellationOfAnOptionalReadNeverStartsAnotherRead()
    {
        int count = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Left.ReadAsync(true, true, TimeProvider.System,
            _ => { count++; throw new OperationCanceledException(); }).AsTask());
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(Failure.AccessDenied, 2)]
    [InlineData(Failure.Unsupported, 2)]
    [InlineData(Failure.Disconnected, 1)]
    [InlineData(Failure.InvalidReport, 1)]
    [InlineData(Failure.Timeout, 1)]
    public async Task OnlyUnavailableOptionalPropertiesCanFallBackToAnIndependentLevel(Failure status, int reads)
    {
        int count = 0;
        var result = await Left.ReadAsync(true, true, TimeProvider.System, details =>
        {
            count++;
            return Task.FromResult((details ? status : Failure.None, new byte[] { 70 }));
        });
        Assert.Equal(reads, count);
        Assert.Equal(reads == 2 ? Failure.None : status, result.Error);
        Assert.Equal(reads == 2 ? 70 : (int?)null, result.Cell?.Percent);
    }

    [Theory]
    [InlineData("0100000D01", true)]
    [InlineData("000000", true)]
    [InlineData("002000", false)]
    [InlineData("006000", false)]
    [InlineData("008000", false)]
    [InlineData("000002", false)]
    [InlineData("001400", true)]
    [InlineData("02000000", false)]
    [InlineData("0100000E01", false)]
    [InlineData("000080", false)]
    [InlineData("00000000", false)]
    [InlineData("0301000E01FF", false)]
    [InlineData("0301000D", false)]
    [InlineData("0301000D01FF00", false)]
    [InlineData("0300000D01FF", false)]
    [InlineData("0307800D01FF", false)]
    public async Task OnlyExplicitWellFormedAbsenceCanRetireTheCorrectPart(string status, bool absent)
    {
        var packet = Convert.FromHexString(status);
        var result = await Left.ReadAsync(true, true, TimeProvider.System, details =>
        {
            Assert.True(details);
            return Task.FromResult((Failure.None, packet));
        });
        Assert.Null(result.Cell);
        Assert.Equal(absent ? Failure.None : Failure.InvalidReport, result.Error);
        Assert.Equal(absent ? "left" : null, result.Absent?.Part);
        var now = DateTimeOffset.UnixEpoch.AddDays(40);
        var arrival = now.AddSeconds(-2);
        var push = Left.Notification(packet, true, arrival, now, TimeSpan.FromMinutes(1));
        if (absent)
        {
            Assert.NotNull(push);
            Assert.Empty(push.Cells);
            Assert.Equal(new AbsentBattery("left", arrival), Assert.Single(push.Absent));
            Assert.True(push.IsValidUpdate(now));
        }
        else Assert.Null(push);
        Assert.Null(Left.Notification(packet, true, arrival, now, TimeSpan.FromSeconds(1)));
        Assert.Null(Left.Notification(packet, true, now.AddSeconds(1), now, TimeSpan.FromMinutes(1)));
    }

    [Theory]
    [InlineData("0301000D01FF")]
    [InlineData("0329000D01")]
    [InlineData("0729000D013A80")]
    [InlineData("04290003")]
    public async Task MalformedOptionalTailUsesOnlyTheIndependentLevelOfTheSameBattery(string status)
    {
        var payload = Convert.FromHexString(status);
        int reads = 0;
        var result = await Left.ReadAsync(true, true, TimeProvider.System, details =>
        {
            Assert.Equal(reads++ == 0, details);
            return Task.FromResult((Failure.None, details ? payload : new byte[] { 41 }));
        });
        Assert.Equal(2, reads);
        Assert.Equal(Failure.None, result.Error);
        Assert.Null(result.Absent);
        Assert.True(result.Cell is { Part: "left", Percent: 41, Charge: ChargeState.Unknown, Power: PowerSource.Unknown });
        var standalone = await Left.ReadAsync(false, true, TimeProvider.System,
            _ => Task.FromResult((Failure.None, payload)));
        Assert.Equal(Failure.InvalidReport, standalone.Error);
        var now = DateTimeOffset.UtcNow;
        Assert.Null(Left.Notification(payload, true, now, now, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public async Task DirectReadUsesRequestStartRatherThanTheTimeTheResponseArrived()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var start = time.GetUtcNow();
        var result = await Left.ReadAsync(true, false, time, _ =>
        {
            time.Advance(TimeSpan.FromSeconds(1));
            return Task.FromResult((Failure.None, new byte[] { 35 }));
        });
        Assert.Equal(start, result.Cell?.SampledAt);
        Assert.Equal(time.GetUtcNow(), result.Cell?.ReadAt);
    }

    [Fact]
    public void StatusOnlyPresenceCannotRenewAnOlderMeasurement()
    {
        var now = DateTimeOffset.UnixEpoch;
        var status = Left.Notification([0, 0x29, 0], true, now, now, TimeSpan.FromSeconds(2));
        Assert.NotNull(status);
        Assert.True(status.IsValidUpdate(now));
        Assert.Empty(status.Cells);
        Assert.Equal(new BatteryStatusUpdate("left", now, ChargeState.Charging, PowerSource.External), status.Status);
        var value = Left.Notification([2, 0x29, 0, 43], true, now, now.AddSeconds(1), TimeSpan.FromSeconds(2));
        Assert.Equal(43, value?.Cells.Single().Percent);
        Assert.Equal(now, value?.Cells.Single().SampledAt);
        Assert.Equal("left", value?.Cells.Single().Part);
    }
}
