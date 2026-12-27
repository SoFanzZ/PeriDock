using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

// Bounded, data-only review. No transport, discovery, filesystem path or mutable registry.
internal enum RuleVerdict
{
    Accepted, Malformed, Version, Identity, Reserved, Conflict, Template, Layout, Descriptor, Replay
}

internal static class RuleReview
{
    internal const int Limit = 16 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 6,
        AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Collection(int Number, string Page, string Usage, int Input, int Output, int Feature);
    private sealed record Reply(string Report, int Percent, string Charge);
    private sealed record Proposal(int Schema, string Publisher, string Id, int Version, int Behavior,
        string Evidence, string Protocol, string TemplatePid, string Vid, string Pid, string Revision,
        string Name, string Link, Collection Collection, Reply Positive, string InvalidReport);

    public static RuleVerdict Inspect(Stream input)
    {
        try
        {
            var data = new byte[Limit + 1];
            int length = input.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
            if (length is 0 or > Limit) return RuleVerdict.Malformed;
            var bytes = data.AsSpan(0, length);
            if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[3..];
            return JsonSerializer.Deserialize<Proposal>(bytes, Options) is { } rule
                ? Check(rule) : RuleVerdict.Malformed;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or IOException or InvalidOperationException)
        {
            return RuleVerdict.Malformed;
        }
    }

    private static bool Identifier(string text) => text.Length is >= 2 and <= 64 &&
        char.IsAsciiLetterOrDigit(text[0]) && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static ushort Hex(string value) => value.Length == 4 && value.All(char.IsAsciiHexDigit)
        ? ushort.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) : throw new FormatException();

    private static RuleVerdict Check(Proposal rule)
    {
        if (rule.Schema != 1 || rule.Behavior != 1 || rule.Version < 1) return RuleVerdict.Version;
        if (!Identifier(rule.Publisher) || !Identifier(rule.Id) || !Identifier(rule.Evidence) ||
            rule.Name.Length is < 2 or > 96 || rule.Name != rule.Name.Trim() ||
            !rule.Name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '+' or '(' or ')'))
            return RuleVerdict.Identity;
        ushort vid = Hex(rule.Vid), pid = Hex(rule.Pid), rev = Hex(rule.Revision), basis = Hex(rule.TemplatePid);
        if (vid is 0 or 0xffff || pid is 0 or 0xffff || rev is 0 or 0xffff) return RuleVerdict.Identity;
        if (BatteryProtocols.RestrictedIdentity(vid, pid) || BatteryProtocols.RefusedRevision(vid, pid, rev))
            return RuleVerdict.Reserved;

        // Version 1 accepts two audited, single-collection families. Capture evidence
        // supplies an exact revision and may only narrow the template's shape.
        if (rule.Protocol is not ("NinjaStatus" or "RapooVt")) return RuleVerdict.Template;
        var templates = HidCatalog.Profiles.Where(p => p.Vid == vid && p.Pid == basis &&
            p.Protocol.ToString() == rule.Protocol && p.Link.ToString() == rule.Link &&
            p.Companion == null && p.SecondRole == null && p.Slots == 0 && p.Preview).Take(2).ToArray();
        if (templates is not [var template] || BatteryProtocols.Find(template.Protocol)?.Decode is not { } decode)
            return RuleVerdict.Template;
        if (HidCatalog.Profiles.Any(p => p.Vid == vid && p.Pid == pid &&
            (p.Protocol != template.Protocol || p.Revision == null || p.Revision == rev)))
            return RuleVerdict.Conflict;

        var c = rule.Collection;
        if (c.Number is < 0 or > 31 || c.Input is < 0 or > 1024 ||
            c.Output is < 0 or > 1024 || c.Feature is < 0 or > 1024) return RuleVerdict.Layout;
        var port = new HidInterface("fixture", vid, pid, rev, c.Number, Hex(c.Page), Hex(c.Usage),
            c.Input, c.Output, c.Feature);
        if (template.Channel.Select([port], out _) == null) return RuleVerdict.Layout;
        var proposed = template with
        {
            Vid = vid, Pid = pid, Revision = rev, Model = rule.Name, Products = [rule.Name],
            Source = rule.Evidence, ReviewedForAutomatic = false, Preview = true,
            Channel = new(port.Page, port.Usage, c.Input, c.Output, c.Feature, c.Number)
        };
        var device = new Endpoint(new("offline", LinkKind.Usb), rule.Name, DeviceKind.Other,
            LinkState.Unknown, Interfaces: [port]);
        bool Matches(Endpoint candidate) => HidCatalog.ReviewProfile(candidate, proposed) == UsbMatch.Preview;
        if (!Matches(device) || proposed.AutoReadCandidate || HidCatalog.Match(device) != null ||
            Matches(device with { Name = rule.Name + " firmware" }) ||
            Matches(device with { Interfaces = [port with { Revision = (ushort)(rev ^ 1) }] }) ||
            Matches(device with { Interfaces = [port with { Interface = c.Number ^ 1 }] }) ||
            Matches(device with { Interfaces = [port, port with { HandleKey = "duplicate" }] }))
            return RuleVerdict.Descriptor;

        int size = template.Protocol == HidProtocol.NinjaStatus ? 32 : 19;
        if (rule.Positive.Report.Length != size * 2 || rule.InvalidReport.Length != size * 2 ||
            rule.Positive.Percent is < 1 or > 100) return RuleVerdict.Replay;
        // Decode only supplied incoming status bytes. No request is constructed.
        var target = new HidTarget(template.Protocol, port, rule.Name, template.Vendor, template.Kind, template.Link)
            { StatusProduct = template.StatusProduct, RequiresPreview = true };
        var now = DateTimeOffset.UnixEpoch;
        var good = decode(target, Convert.FromHexString(rule.Positive.Report), now);
        var bad = decode(target, Convert.FromHexString(rule.InvalidReport), now);
        if (good.State != LinkState.Online || good.Error != Failure.None || !good.HasValidCells(now) ||
            good.Cells is not [var cell] || cell.Percent != rule.Positive.Percent ||
            cell.Charge.ToString() != rule.Positive.Charge ||
            bad.Error != Failure.InvalidReport || bad.Cells.Count != 0) return RuleVerdict.Replay;
        return RuleVerdict.Accepted;
    }
}
