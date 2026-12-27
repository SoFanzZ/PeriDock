using System.Buffers.Binary;
using PeriDock.Adapters;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BatteryServiceBoundaryTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);

    [Fact]
    public void EveryPowerWordKeepsRemovalStatusAndPercentageMutuallyExclusive()
    {
        Span<byte> message = stackalloc byte[4];
        var sampled = Now.AddSeconds(-4);
        int removals = 0, levels = 0;
        for (int bits = 0; bits <= ushort.MaxValue; bits++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(message[1..], (ushort)bits);
            message[0] = 0;
            var status = BatteryServiceCodec.StatusNotification(message[..3], "ear", sampled, Now);
            message[0] = 2;
            message[3] = 37;
            var level = BatteryServiceCodec.StatusNotification(message, "ear", sampled, Now);
            if (status == null)
            {
                Assert.Null(level);
                continue;
            }
            Assert.True(status.IsValidUpdate(Now));
            Assert.Empty(status.Cells);
            if ((bits & 1) == 0)
            {
                removals++;
                Assert.Equal(sampled, Assert.Single(status.Absent).ObservedAt);
                Assert.Null(status.Status);
                Assert.Null(level);
                continue;
            }
            levels++;
            Assert.Empty(status.Absent);
            Assert.NotNull(status.Status);
            Assert.NotNull(level);
            Assert.True(level.IsValidUpdate(Now));
            Assert.Null(level.Status);
            Assert.Empty(level.Absent);
            var cell = Assert.Single(level.Cells);
            Assert.Equal(37, cell.Percent);
            Assert.Equal(sampled, cell.SampledAt);
            Assert.Equal(Now, cell.ReadAt);
            Assert.Equal(status.Status.Charge, cell.Charge);
            Assert.Equal(status.Status.Power, cell.Power);
            Assert.Equal((bits & 0x60) == 0x20, cell.Charge == ChargeState.Charging);
        }
        Assert.True(removals > 0 && levels > 0);
    }

    [Fact]
    public void OptionalFieldsCannotShiftThePercentageOrTurnATruncationIntoRemoval()
    {
        Span<byte> frame = stackalloc byte[8];
        for (byte flags = 0; flags <= 7; flags++)
        {
            frame.Clear();
            frame[0] = flags;
            frame[1] = 0x41;
            int offset = 3;
            if ((flags & 1) != 0) { frame[offset++] = 0x0d; frame[offset++] = 1; }
            int levelIndex = offset;
            bool level = (flags & 2) != 0;
            if (level) offset++;
            if ((flags & 4) != 0) frame[offset++] = 1;
            for (int length = 0; length <= offset + 1; length++)
            {
                if (length == offset) continue;
                Assert.Null(BatteryServiceCodec.StatusNotification(frame[..length], "ear", Now, Now));
            }
            for (int value = 0; value < (level ? 256 : 1); value++)
            {
                if (level) frame[levelIndex] = (byte)value;
                var update = BatteryServiceCodec.StatusNotification(frame[..offset], "ear", Now, Now);
                if (value > 100) { Assert.Null(update); continue; }
                Assert.NotNull(update);
                Assert.True(update.IsValidUpdate(Now));
                Assert.Empty(update.Absent);
                if (level) Assert.Equal(value, Assert.Single(update.Cells).Percent);
                else Assert.Empty(update.Cells);
            }
        }
    }
}
