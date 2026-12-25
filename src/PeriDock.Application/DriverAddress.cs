using System.Diagnostics.CodeAnalysis;

namespace PeriDock.Application;

// A user-entered link is always a web address. Device names, local files and shell
// commands are never interpreted as launch targets.
public static class DriverAddress
{
    public const int MaxLength = 2048;

    public static bool TryParse(string? address, [NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (address is not { Length: > 0 and <= MaxLength } ||
            address.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '"' or '<' or '>') ||
            !Uri.TryCreate(address, UriKind.Absolute, out var target) ||
            target.Scheme is not ("http" or "https") ||
            target.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6) ||
            target.GetLeftPart(UriPartial.Authority).Contains('@')) return false;
        // IsWellFormedOriginalString can reject Unicode paths combined with escaped query
        // values. Check escape sequences directly and hand Windows the canonical AbsoluteUri.
        for (int i = address.IndexOf('%'); i >= 0; i = address.IndexOf('%', i + 3))
            if (!Uri.IsHexEncoding(address, i)) return false;
        uri = target;
        return true;
    }
}
