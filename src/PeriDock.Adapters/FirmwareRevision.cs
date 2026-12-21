using System.Text;

namespace PeriDock.Adapters;

public static class FirmwareRevision
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public static string? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is 0 or > 128) return null;
        try
        {
            string text = Utf8.GetString(bytes).TrimEnd('\0');
            if (text.Any(char.IsControl) || text.Length > 64) return null;
            text = text.Trim();
            return text.Length == 0 ? null : text;
        }
        catch (DecoderFallbackException) { return null; }
    }
}
