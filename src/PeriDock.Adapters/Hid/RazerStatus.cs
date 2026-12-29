using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal interface IRazerTransport
{
    IRazerMailbox OpenRazer(Endpoint device);
}

internal interface IRazerMailbox : IDisposable
{
    Task<ReadOnlyMemory<byte>> ReadAsync(RazerStatus.Request request, CancellationToken token);
}

// A narrowly typed, feature-only path. No HID input or output stream is opened,
// even when Windows publishes this mailbox on a mouse or consumer-control collection.
internal static partial class RazerStatus
{
    private readonly record struct Model(ushort Pid, string Name, LinkKind Link, byte Transaction,
        int DelayMs, bool Charging, bool Consumer);
    internal const int Size = 91;

    private static readonly FrozenDictionary<ushort, Model> Rules = Models().ToFrozenDictionary(x => x.Pid);
    private static readonly FrozenDictionary<ushort, HidProfile> Catalog =
        Rules.Values.Select(Profile).ToFrozenDictionary(x => x.Pid);
    private sealed record UnsupportedCharge(HidInterface Port, long Since);
    private static readonly ConditionalWeakTable<BatterySessionHint, UnsupportedCharge> Unsupported = new();

    private static IEnumerable<Model> Models()
    {
        const LinkKind cable = LinkKind.Cable, radio = LinkKind.Receiver;
        // Each pair is explicitly named. No inference from consecutive IDs or from the VID.
        (string Name, ushort Cable, ushort Radio)[] standard =
        [
            ("Basilisk Ultimate", 0x0086, 0x0088),
            ("Basilisk V3 Pro", 0x00aa, 0x00ab),
            ("Basilisk V3 Pro 35K", 0x00cc, 0x00cd),
            ("Basilisk V3 Pro 35K Phantom Green", 0x00d6, 0x00d7),
            ("Cobra Pro", 0x00af, 0x00b0),
            ("Cobra HyperSpeed", 0x00da, 0x00db),
            ("DeathAdder V3 Pro", 0x00b6, 0x00b7),
            ("DeathAdder V3 Pro", 0x00c2, 0x00c3),
            ("DeathAdder V3 HyperSpeed", 0x00c4, 0x00c5),
            ("DeathAdder V4 Pro", 0x00be, 0x00bf),
            ("Lancehead Wireless", 0x0070, 0x006f),
            ("Naga V2 Pro", 0x00a7, 0x00a8),
            ("Pro Click", 0x0080, 0x0077),
            ("Pro Click V2", 0x00d0, 0x00d1),
            ("Pro Click V2 Vertical", 0x00c7, 0x00c8),
            ("Viper V2 Pro", 0x00a5, 0x00a6)
        ];
        foreach (var pair in standard)
        {
            yield return new(pair.Cable, pair.Name, cable, 0x1f, 31, true, false);
            yield return new(pair.Radio, pair.Name, radio, 0x1f, 31, true, false);
        }
        yield return new(0x0072, "Mamba Wireless", radio, 0x3f, 31, true, false);
        yield return new(0x0073, "Mamba Wireless", cable, 0x3f, 31, true, false);
        yield return new(0x007a, "Viper Ultimate", cable, 0xff, 60, true, false);
        yield return new(0x007b, "Viper Ultimate", radio, 0xff, 60, true, false);
        yield return new(0x007c, "DeathAdder V2 Pro", cable, 0x3f, 60, true, false);
        yield return new(0x007d, "DeathAdder V2 Pro", radio, 0x3f, 60, true, false);
        yield return new(0x008f, "Naga Pro", cable, 0x1f, 1, true, false);
        yield return new(0x0090, "Naga Pro", radio, 0x1f, 31, true, false);
        yield return new(0x009e, "Viper Mini SE", cable, 0x1f, 60, true, false);
        yield return new(0x009f, "Viper Mini SE", radio, 0x1f, 60, true, false);
        yield return new(0x00c0, "Viper V3 Pro", cable, 0x1f, 31, true, false);
        yield return new(0x00c1, "Viper V3 Pro", radio, 0x1f, 60, true, false);
        yield return new(0x00de, "Viper V3 Pro SE", cable, 0x1f, 31, true, false);
        yield return new(0x00df, "Viper V3 Pro SE", radio, 0x1f, 60, true, false);
        yield return new(0x00e5, "Viper V4 Pro", cable, 0x1f, 60, false, true);
        yield return new(0x00e6, "Viper V4 Pro", radio, 0x1f, 60, true, true);
        // No charge request on AA/AAA devices or on variants without a reliable response.
        yield return new(0x0083, "Basilisk X HyperSpeed", radio, 0xff, 31, false, false);
        yield return new(0x0094, "Orochi V2", radio, 0x1f, 400, false, false);
        // 0095 is the Bluetooth identity. Never use the USB mailbox on that PID.
        yield return new(0x00e0, "Orochi V2", radio, 0x1f, 400, false, false);
        yield return new(0x009a, "Pro Click Mini", radio, 0x1f, 31, false, false);
        yield return new(0x009c, "DeathAdder V2 X HyperSpeed", radio, 0x1f, 31, false, false);
        yield return new(0x00b4, "Naga V2 HyperSpeed", radio, 0x1f, 31, false, false);
        yield return new(0x00b8, "Viper V3 HyperSpeed", radio, 0x1f, 60, false, false);
        yield return new(0x00b9, "Basilisk V3 X HyperSpeed", radio, 0x1f, 31, false, false);
        yield return new(0x00d3, "Basilisk Mobile", cable, 0x1f, 31, false, false);
        yield return new(0x00d4, "Basilisk Mobile", radio, 0x1f, 31, false, false);
    }

    // A new manual rule, even for an existing model, does not extend this list.
    // Generic HyperPolling receivers and docks cannot attribute a report by PID.
    private static bool Reviewed(Model model) => model.Link switch
    {
        LinkKind.Cable => model.Pid is 0x0070 or 0x0073 or 0x007a or 0x007c or 0x0080 or 0x0086 or
            0x008f or 0x009e or 0x00a5 or 0x00a7 or 0x00aa or 0x00af or 0x00b6 or 0x00be or 0x00c0 or
            0x00c2 or 0x00c4 or 0x00c7 or 0x00cc or 0x00d0 or 0x00d3 or 0x00d6 or 0x00da or 0x00de or 0x00e5,
        LinkKind.Receiver => model.Pid is 0x006f or 0x0072 or 0x0077 or 0x007b or 0x007d or 0x0083 or
            0x0088 or 0x0090 or 0x0094 or 0x009a or 0x009c or 0x009f or 0x00a6 or 0x00a8 or 0x00ab or
            0x00b0 or 0x00b4 or 0x00b7 or 0x00b8 or 0x00b9 or 0x00bf or 0x00c1 or 0x00c3 or 0x00c5 or
            0x00c8 or 0x00cd or 0x00d1 or 0x00d4 or 0x00d7 or 0x00db or 0x00df or 0x00e0 or 0x00e6,
        _ => false
    };

    private static HidProfile Profile(Model model)
    {
        string name = "Razer " + model.Name;
        var shape = model.Consumer ? new HidShape(0x0c, 1, 0, 0, Size, 3) :
            new HidShape(1, 2, null, 0, Size, 0);
        ImmutableArray<string> products = model.Link == LinkKind.Receiver
            ? [name, model.Name, name + " Dongle"] : [name, model.Name];
        // Additional iProduct values limited to their recorded cable or receiver PIDs.
        products = model.Pid switch
        {
            0x009a => products.Add("ProClickM"),
            0x009f => products.Add("Razer Viper Mini Signature Edition"),
            0x00c7 or 0x00c8 => products.Add("Razer Pro Click V2 Vertical Edition"),
            0x00d6 or 0x00d7 => products.Add("Razer Basilisk V3 Pro 35K"),
            _ => products
        };
        return new(0x1532, model.Pid, null, products,
            name, DeviceKind.Mouse, model.Link, HidProtocol.RazerFeature, shape, "razer-feature",
            Capabilities: model.Charging ? Capability.Percent | Capability.Charging : Capability.Percent)
            { ReviewedForAutomatic = Reviewed(model) };
    }

    internal static IEnumerable<HidProfile> Profiles() => Catalog.Values.OrderBy(p => p.Pid);

    internal sealed class Request
    {
        private readonly byte transaction;
        private readonly byte command;
        internal int DelayMs { get; }
        internal ushort Pid { get; }
        internal bool IsBattery => command == 0x80;

        internal Request(ushort pid, bool charging)
        {
            if (!Rules.TryGetValue(pid, out var config) || charging && !config.Charging)
                throw new DeviceException(Failure.Unsupported);
            Pid = pid;
            transaction = config.Transaction;
            command = charging ? (byte)0x84 : (byte)0x80;
            DelayMs = config.DelayMs;
        }

        internal byte[] Create()
        {
            var data = new byte[Size];
            data[2] = transaction;
            data[6] = 2;
            data[7] = 7;
            data[8] = command;
            data[89] = Checksum(data);
            return data;
        }

        // Includes the Windows 00 report prefix. The transaction ID is outside the XOR range.
        private static byte Checksum(ReadOnlySpan<byte> data)
        {
            byte result = 0;
            foreach (byte value in data[3..89]) result ^= value;
            return result;
        }

        internal byte Extract(ReadOnlySpan<byte> data)
        {
            // A foreign or stale failure must not disable a getter on this session.
            if (data.Length != Size || data[0] != 0 || data[2] != transaction ||
                data[3..6].ContainsAnyExcept((byte)0) || data[6] != 2 || data[7] != 7 ||
                data[8] != command || data[89] != Checksum(data) || data[90] != 0)
                throw new DeviceException(Failure.InvalidReport);
            if (data[1] != 2)
                throw new DeviceException(data[1] switch
                {
                    1 => Failure.Busy, 4 => Failure.Disconnected, 5 => Failure.Unsupported,
                    _ => Failure.InvalidReport
                });
            return data[10];
        }
    }

    internal static async Task<Observation> ReadAsync(IRazerMailbox box, HidTarget target,
        BatterySessionHint? hint, TimeProvider time, CancellationToken token)
    {
        var port = target.Collection;
        if (target.Protocol != HidProtocol.RazerFeature || port.Vid != 0x1532 ||
            !Rules.TryGetValue(port.Pid, out var spec) || target.Link != spec.Link)
            throw new DeviceException(Failure.Unsupported);
        if (target.AutomaticRead && !AdmitsAutomaticRead(target))
            throw new DeviceException(Failure.PreviewDisabled);
        UnsupportedCharge? prior = null;
        if (hint != null) Unsupported.Remove(hint, out prior);
        async Task<byte> Read(bool charging)
        {
            token.ThrowIfCancellationRequested();
            var request = new Request(port.Pid, charging);
            var result = await box.ReadAsync(request, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            try { return request.Extract(result.Span); }
            catch (DeviceException ex) when (charging && hint != null && ex.Reason == Failure.Unsupported)
            {
                // Only the device's checked 0x84 reply is evidence. A refusal from
                // the transport or another request cannot suppress a future read.
                Unsupported.AddOrUpdate(hint, new(port, time.GetTimestamp()));
                throw;
            }
        }
        int raw = await Read(false).ConfigureAwait(false);
        if (raw == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        int percent = Math.Clamp((raw * 100 + 127) / 255, 1, raw == 255 ? 100 : 99);
        var now = time.GetUtcNow();
        var state = ChargeState.Unknown;
        // Always read a fresh level. Forget the hint on a failed level read,
        // a changed port, a new session, or after a bounded quiet period.
        if (hint != null && prior != null && prior.Port == port &&
            time.GetElapsedTime(prior.Since) < TimeSpan.FromMinutes(15))
            Unsupported.AddOrUpdate(hint, prior);
        // Automatic use gets a single level exchange. No charging query,
        // transaction fallback, pairing enumeration or retry after a busy reply.
        else if (spec.Charging && !target.AutomaticRead)
        {
            try
            {
                state = await Read(true).ConfigureAwait(false) switch
                {
                    0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
                };
            }
            catch (DeviceException ex) when (ex.Reason == Failure.Unsupported)
            {
                // The optional charging getter is unsupported on some firmware revisions.
            }
        }
        token.ThrowIfCancellationRequested();
        return Observation.Report(new Cell(Cell.Main, percent, null, Origin.VendorHid, now, now, state));
    }
}
