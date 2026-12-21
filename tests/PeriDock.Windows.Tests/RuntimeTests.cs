using System.IO;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class RuntimeTests
{
    [Fact]
    public void SingleInstanceSignalsAreDistinctAndReleaseTheMutex()
    {
        var name = @"Local\PeriDock.Tests." + Guid.NewGuid().ToString("N");
        using var open = new ManualResetEventSlim();
        using var exit = new ManualResetEventSlim();
        // Use a unique namespace. Never signal or depend on a real tray instance.
        using (var owner = new SingleInstance(name))
        using (var other = new SingleInstance(name))
        {
            Assert.True(owner.Owner);
            Assert.False(other.Owner);
            owner.Listen(closing => (closing ? exit : open).Set());
            other.Signal(false);
            Assert.True(open.Wait(TimeSpan.FromSeconds(5)));
            Assert.False(exit.IsSet);
            other.Signal(true);
            Assert.True(exit.Wait(TimeSpan.FromSeconds(5)));
        }
        using var restarted = new SingleInstance(name);
        Assert.True(restarted.Owner);
    }

    [Fact]
    public async Task AsynchronousSafeHandlesSupportReadWriteCancellationAndClose()
    {
        var path = Path.Combine(Path.GetTempPath(), "PeriDock-io-" + Guid.NewGuid().ToString("N"));
        var expected = Enumerable.Range(0, 17).Select(i => (byte)i).ToArray();
        var actual = new byte[expected.Length];
        // Same async handle + FileStream API as the HID transport, using a private temporary file.
        using (var handle = File.OpenHandle(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            FileOptions.Asynchronous | FileOptions.DeleteOnClose))
        await using (var stream = new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true))
        {
            Assert.True(stream.IsAsync);
            await stream.WriteAsync(expected);
            stream.Position = 0;
            await stream.ReadExactlyAsync(actual);
            Assert.Equal(expected, actual);
            using var cancel = new CancellationTokenSource();
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stream.ReadAsync(actual, cancel.Token).AsTask());
        }
        Assert.False(File.Exists(path));
    }
}
