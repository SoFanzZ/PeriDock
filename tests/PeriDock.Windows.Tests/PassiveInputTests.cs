using System.IO;
using System.Threading.Channels;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class PassiveInputTests
{
    private sealed class Pipe : MemoryStream
    {
        public readonly Channel<byte[]> Input = Channel.CreateUnbounded<byte[]>();
        public int Outstanding;
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Outstanding);
            try
            {
                var p = await Input.Reader.ReadAsync(cancellationToken);
                p.CopyTo(buffer);
                return p.Length;
            }
            finally { Interlocked.Decrement(ref Outstanding); }
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("No writes");
    }

    private static readonly HidTarget Target = new(HidProtocol.Incott,
        new("port", 0x093a, 0x522c, 1, 3, 0xff05, 1, 33, 33, 9), "test", Vendor.Other, DeviceKind.Mouse, LinkKind.Receiver);

    private static byte[] Frame(byte level)
    {
        var p = new byte[33];
        p[0] = 9;
        p[1] = level;
        return p;
    }

    [Fact]
    public async Task StreamCoalescesRepeatedStatusClearsOnSilenceAndRecoversWithoutAnotherOpen()
    {
        using var port = new Pipe();
        using var claim = new MemoryStream();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var updates = Channel.CreateUnbounded<Observation>();
        port.Input.Writer.TryWrite(Frame(63));
        port.Input.Writer.TryWrite(Frame(63));
        port.Input.Writer.TryWrite(Frame(79));
        await using var pump = new PassiveInput(port, claim, Target, o => updates.Writer.TryWrite(o),
            () => true, TimeProvider.System, TimeSpan.FromMilliseconds(240));
        async Task<Observation> Next() => await updates.Reader.ReadAsync(deadline.Token);
        Assert.Equal(63, Assert.Single((await Next()).Cells).Percent);
        Assert.Equal(79, Assert.Single((await Next()).Cells).Percent);
        port.Input.Writer.TryWrite(new byte[33]);
        Assert.Equal(Failure.Timeout, (await Next()).Error);
        port.Input.Writer.TryWrite(Frame(79));
        Assert.Equal(79, Assert.Single((await Next()).Cells).Percent);
        await pump.DisposeAsync();
        Assert.Equal(Failure.None, await pump.Completion);
        Assert.Equal(0, port.Outstanding);
        Assert.False(port.CanRead || claim.CanRead);
    }

    [Theory]
    [InlineData(0, Failure.Disconnected)]
    [InlineData(3, Failure.InvalidReport)]
    [InlineData(33, Failure.PreviewDisabled)]
    public async Task BrokenSessionStopsWithoutPublishingAndReleasesClaim(int length, Failure failure)
    {
        using var port = new Pipe();
        using var claim = new MemoryStream();
        port.Input.Writer.TryWrite(new byte[length]);
        int messages = 0;
        await using var pump = new PassiveInput(port, claim, Target, _ => messages++, () => length != 33, TimeProvider.System);
        Assert.Equal(failure, await pump.Completion.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, messages);
        Assert.False(port.CanRead || claim.CanRead);
    }

    [Fact]
    public async Task NonStatusFloodStopsBeforeItCanKeepTheReaderBusy()
    {
        using var port = new Pipe();
        using var claim = new MemoryStream();
        var frame = new byte[33];
        for (int i = 0; i < 257; ++i) port.Input.Writer.TryWrite(frame);
        await using var pump = new PassiveInput(port, claim, Target, _ => throw new InvalidOperationException(),
            () => true, new FrozenTime());
        Assert.Equal(Failure.InvalidReport, await pump.Completion.WaitAsync(TimeSpan.FromSeconds(4)));
        Assert.Equal(0, port.Outstanding);
        Assert.False(port.CanRead || claim.CanRead);
    }

    private sealed class FrozenTime : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }
}
