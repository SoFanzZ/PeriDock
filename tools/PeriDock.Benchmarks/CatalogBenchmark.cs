using System.Diagnostics;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Benchmarks;

internal static class CatalogBenchmark
{
    public static void Run()
    {
        var profiles = HidCatalog.Profiles.ToArray();
        var known = profiles.Select(Fixture).ToArray();
        var names = known.Select(d => d with { Name = "Not in the catalog" }).ToArray();
        var firmware = known.Select(d => d with { Name = "Firmware Updater" }).ToArray();
        var unknown = known.Select(d => d with
        {
            Interfaces = d.Interfaces!.Select(i => i with { Vid = 0xeeee }).ToArray()
        }).ToArray();
        Console.WriteLine("workload,signatures,lookups,matched,milliseconds,bytesPerLookup");
        // The fixture has no mouse/keyboard input. Only reviewed audio families
        // can match an unlisted label on this exact layout. Assert each identity
        // before timing so a false match cannot cancel out a miss in the total.
        int audio = 0;
        for (int i = 0; i < profiles.Length; i++)
        {
            var p = profiles[i];
            bool accepts = p.Kind == DeviceKind.Headset &&
                (p.FamilyMatch || RadioHeadsets.RequiresAudioSource(p.Protocol, p.Vid));
            var match = HidCatalog.Match(names[i]);
            if (accepts ? match?.Protocol != p.Protocol || match.Link != p.Link : match != null)
                throw new InvalidOperationException($"Unexpected unlisted-name result for {p.Model}");
            if (accepts) audio++;
        }
        Measure("known", known, known.Length);
        Measure("unlistedName", names, audio);
        Measure("firmware", firmware, 0);
        Measure("unknownVendor", unknown, 0);
    }

    private static void Measure(string workload, Endpoint[] endpoints, int expectedPerPass)
    {
        int Count(int repeat)
        {
            int hits = 0;
            for (int i = 0; i < repeat; i++)
                foreach (var d in endpoints)
                    if (HidCatalog.Match(d) != null) hits++;
            return hits;
        }

        _ = Count(200);
        int loops = (200000 + endpoints.Length - 1) / endpoints.Length;
        int total = loops * endpoints.Length;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        int matched = Count(loops);
        var elapsed = Stopwatch.GetElapsedTime(start);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (matched != expectedPerPass * loops) throw new InvalidOperationException("Unexpected catalog result");
        Console.WriteLine(FormattableString.Invariant(
            $"{workload},{endpoints.Length},{total},{matched},{elapsed.TotalMilliseconds:F3},{(double)bytes / total:F2}"));
    }

    // Compare the same compiled rules in the same process. No transport call
    // is permitted, including for profiles that normally use notifications.
    private sealed class NoTransport : IStatusTransport, IPassiveHidTransport
    {
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint device, StatusQuery query, CancellationToken token) =>
            throw new InvalidOperationException("Selection attempted I/O.");
        public IStatusSubscription Listen(Endpoint device, Action<Observation> update, TimeProvider time, CancellationToken token) =>
            throw new InvalidOperationException("Selection attempted to subscribe.");
    }

    public static async Task SelectionAsync()
    {
        var devices = HidCatalog.Profiles.Select(p => HidCatalog.Classify(Fixture(p))).ToArray();
        await using IDeviceAdapter hid = new HidBatteryAdapter(new NoTransport(), TimeProvider.System);
        Capability Previous(Endpoint device) => hid.Matches(device) ? hid.Capabilities(device) : Capability.None;

        foreach (var device in devices)
            if (Previous(device) != hid.Describe(device) || hid.Describe(device) == Capability.None)
                throw new InvalidOperationException("Capability drift.");

        Console.WriteLine("selection,signatures,lookups,matched,milliseconds,bytesPerLookup");
        MeasureSelection("matches-and-capabilities", Previous);
        MeasureSelection("describe", hid.Describe);
        // Reverse the order to expose tiered JIT and warm-up effects.
        MeasureSelection("describe", hid.Describe);
        MeasureSelection("matches-and-capabilities", Previous);

        void MeasureSelection(string label, Func<Endpoint, Capability> describe)
        {
            int Count(int repeat)
            {
                int hits = 0;
                for (int i = 0; i < repeat; i++)
                    foreach (var device in devices)
                        if (describe(device) != Capability.None) hits++;
                return hits;
            }

            _ = Count(200);
            int loops = (200000 + devices.Length - 1) / devices.Length;
            int total = loops * devices.Length;
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var start = Stopwatch.GetTimestamp();
            int matched = Count(loops);
            var elapsed = Stopwatch.GetElapsedTime(start);
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (matched != total) throw new InvalidOperationException("Selection missed a known signature.");
            Console.WriteLine(FormattableString.Invariant(
                $"{label},{devices.Length},{total},{matched},{elapsed.TotalMilliseconds:F3},{(double)bytes / total:F2}"));
        }
    }

    private static Endpoint Fixture(HidProfile profile)
    {
        HidInterface Port(HidShape shape, string id) => new(id, profile.Vid, profile.Pid, profile.Revision ?? 0,
            shape.Interface ?? 0, shape.Page, shape.Usage, shape.Input ?? 0, shape.Output ?? 0, shape.Feature ?? 0)
            { DedicatedReport = shape.DedicatedReport };
        var ports = new List<HidInterface> { Port(profile.Channel, "synthetic-1") };
        if (profile.Companion is { } companion) ports.Add(Port(companion, "synthetic-2"));
        if (profile.SecondRole is { } secondRole) ports.Add(Port(secondRole, "synthetic-3"));
        return new(new("synthetic", LinkKind.Usb), profile.Products[0], DeviceKind.Other, LinkState.Unknown,
            Interfaces: ports.ToArray());
    }
}
