using System.Text;
using PeriDock.Core;

namespace PeriDock.Application.Storage;

public static class LocalExport
{
    // Only fixed enum names and numbers enter the spreadsheet. Never interpolate
    // a device name, alias, URL, identifier or untrusted part description.
    public static string HistoryCsv(IReadOnlyList<HistoryPoint> points, LinkKind link, BatteryPosition position,
        IReadOnlyList<LinkKind>? pointLinks = null)
    {
        int limit = BatteryHistory.MaxPointsPerSeries * (pointLinks == null ? 1 : BatteryHistory.MaxSeries);
        if (!Enum.IsDefined(link) || !Enum.IsDefined(position) || points.Count > limit ||
            pointLinks != null && pointLinks.Count != points.Count)
            throw new InvalidDataException();
        var rows = new StringBuilder("time_utc,battery_percent,state,source,connection,position,break_before\r\n");
        for (int i = 0; i < points.Count; i++)
        {
            var point = points[i];
            var mode = pointLinks?[i] ?? link;
            if (!Enum.IsDefined(mode) || point.Percent > 100 || !Enum.IsDefined(point.Source) || point.Source == Origin.Windows ||
                !Enum.IsDefined(point.Phase) || point.Second < 0 ||
                point.Second > DateTimeOffset.MaxValue.ToUnixTimeSeconds()) throw new InvalidDataException();
            var when = DateTimeOffset.FromUnixTimeSeconds(point.Second);
            rows.Append(FormattableString.Invariant(
                $"{when:yyyy-MM-ddTHH:mm:ssZ},{point.Percent},{point.Phase},{point.Source},{mode},{position},{(point.BreakBefore ? 1 : 0)}\r\n"));
        }
        return rows.ToString();
    }

    public static async Task SaveAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        var full = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(full) ?? throw new IOException();
        var temp = Path.Combine(parent, $".peridock-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temp, text, new UTF8Encoding(false, true), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
