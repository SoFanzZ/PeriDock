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
        var prefix = number + "-preview.";
        return label != null && label.StartsWith(prefix, StringComparison.Ordinal) &&
            int.TryParse(label.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var revision) &&
            revision > 0 ? label : number;
    }
}
