using System.Globalization;
using System.Reflection;

namespace PeriDock.Application;

// Diagnostics and the visible version must identify the same package. Never export build metadata.
public static class AppVersion
{
    public static string Current { get; } = Read();

    private static string Read()
    {
        var assembly = typeof(AppVersion).Assembly;
        var number = assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var label = info?.Split('+', 2)[0];
        return DisplayVersion(number, label);
    }

    internal static string DisplayVersion(string number, string? label)
    {
        if (label == null || !label.StartsWith(number + "-", StringComparison.Ordinal)) return number;
        var suffix = label.AsSpan(number.Length + 1);
        if (suffix.StartsWith("preview.", StringComparison.Ordinal)) suffix = suffix["preview.".Length..];
        else if (suffix.StartsWith("beta.", StringComparison.Ordinal)) suffix = suffix["beta.".Length..];
        else return number;
        return suffix is [>= '1' and <= '9', ..] &&
            int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out _) ? label : number;
    }
}
