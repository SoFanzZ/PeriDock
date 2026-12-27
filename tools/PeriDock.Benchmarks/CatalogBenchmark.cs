using System.Diagnostics;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Benchmarks;

internal static class CatalogBenchmark
{
    public static void Run()
    {
        var known = HidCatalog.Profiles.Select(Fixture).ToArray();
        var names = known.Select(d => d with { Name = "Not in the catalog" }).ToArray();
        var unknown = known.Select(d => d with
        {
            Interfaces = d.Interfaces!.Select(i => i with { Vid = 0xeeee }).ToArray()
        }).ToArray();
        Console.WriteLine("workload,signatures,lookups,matched,milliseconds,bytesPerLookup");
        Measure("known", known, true);
        Measure("wrongName", names, false);
        Measure("unknownVendor", unknown, false);
    }

    private static void Measure(string workload, Endpoint[] endpoints, bool expected)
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
        if (matched != (expected ? total : 0)) throw new InvalidOperationException("Unexpected catalog result");
        Console.WriteLine(FormattableString.Invariant(
            $"{workload},{endpoints.Length},{total},{matched},{elapsed.TotalMilliseconds:F3},{(double)bytes / total:F2}"));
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
