using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Strict transcript of synthetic input and status request names, never a device backend.
internal sealed class HidReplay(params byte[][] replies) : IStatusTransport
{
    private sealed class Lease(HidReplay bus) : IDisposable
    {
        public void Dispose() => bus.Claimed = false;
    }

    public bool Claimed { get; private set; }
    public List<StatusQuery> Queries { get; } = [];
    public Action? AfterResponse { get; init; }

    public IDisposable Claim(Endpoint endpoint)
    {
        if (Claimed) throw new InvalidOperationException();
        Claimed = true;
        return new Lease(this);
    }

    public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!Claimed) throw new InvalidOperationException();
        Queries.Add(query);
        if (Queries.Count > replies.Length) throw new DeviceException(Failure.Timeout);
        AfterResponse?.Invoke();
        return Task.FromResult<ReadOnlyMemory<byte>>(replies[Queries.Count - 1]);
    }

    internal static Endpoint At(ushort vid, ushort pid, string? product = null)
    {
        var profile = HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid &&
            (product == null || p.HasName(product)));
        return HidCatalog.Classify(CatalogTests.Fixture(profile, product));
    }

    internal async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken token = default)
    {
        await using var adapter = new HidBatteryAdapter(this, TimeProvider.System);
        return await adapter.ReadAsync(endpoint, token);
    }
}
