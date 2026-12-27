using System.Text.Json;

namespace PeriDock.Application.Storage;

public sealed class JsonHistory(string directory)
{
    // v1 compact JSON: up to 78 UTF-8 bytes per point, 8,193,516 bytes for all 24 × 4,321 points.
    private const int Limit = 8 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        MaxDepth = 8, AllowDuplicateProperties = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };
    public string FilePath { get; } = Path.Combine(directory, "history-v1.json");

    // File.Exists also returns false for some access errors. Only treat a
    // missing file/directory as proof that there is no previous archive.
    public bool MayHaveArchive
    {
        get
        {
            try
            {
                try { _ = File.GetAttributes(FilePath); return true; }
                catch (FileNotFoundException) { return StagingFiles().Any(); }
            }
            catch (DirectoryNotFoundException) { return false; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return true; }
        }
    }

    // A power loss may leave an unfinished private staging file. It is never
    // trusted as a committed snapshot, even if its contents look complete.
    private IEnumerable<string> StagingFiles()
    {
        var prefix = Path.GetFileName(FilePath) + ".";
        foreach (string path in Directory.EnumerateFiles(Path.GetDirectoryName(FilePath)!, prefix + "*.tmp"))
        {
            string name = Path.GetFileName(path);
            if (name.Length == prefix.Length + 36 && name.StartsWith(prefix, StringComparison.Ordinal) &&
                name.EndsWith(".tmp", StringComparison.Ordinal) &&
                Guid.TryParseExact(name.AsSpan(prefix.Length, 32), "N", out var id) &&
                string.Equals(name, prefix + id.ToString("N") + ".tmp", StringComparison.Ordinal) &&
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                yield return path;
        }
    }

    public BatteryHistory Load(DateTimeOffset now, int days = BatteryHistory.DefaultDays, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        try { return Read(now, days, clock); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new(null, now, days, clock);
        }
    }

    private BatteryHistory Read(DateTimeOffset now, int days, TimeProvider clock)
    {
        using var stream = File.OpenRead(FilePath);
        if (stream.Length > Limit) throw new InvalidDataException();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        CheckSize(data);
        var snapshot = JsonSerializer.Deserialize<HistorySnapshot>(data, Format) ?? throw new InvalidDataException();
        return new(snapshot, now, days, clock);
    }

    // A small corrupt file can still contain millions of empty objects. Bound the v1 dictionary and
    // each array before deserialization rents buffers or allocates HistoryPoint instances for them.
    private static void CheckSize(ReadOnlySpan<byte> data)
    {
        var reader = new Utf8JsonReader(data, new JsonReaderOptions { MaxDepth = Format.MaxDepth });
        int series = 0, points = 0, owners = 0;
        while (reader.Read())
        {
            if (reader.CurrentDepth == 2 && reader.TokenType == JsonTokenType.PropertyName)
            {
                if (++series > BatteryHistory.MaxSeries) throw new InvalidDataException();
                points = 0;
            }
            else if (reader.CurrentDepth == 2 && reader.TokenType is JsonTokenType.StartObject or JsonTokenType.Null)
            {
                if (++owners > BatteryHistory.MaxSeries) throw new InvalidDataException();
                reader.Skip();
            }
            else if (reader.CurrentDepth == 3 && reader.TokenType == JsonTokenType.StartObject)
            {
                if (++points > BatteryHistory.MaxPointsPerSeries) throw new InvalidDataException();
                reader.Skip();
            }
        }
    }

    // Only called on explicit disable or on an opt-in capture. History has no backup after removal.
    public void Save(HistorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            try
            {
                // Only the explicit history purge gets to remove interrupted writes.
                foreach (string path in StagingFiles()) File.Delete(path);
                File.Delete(FilePath);
            }
            catch (DirectoryNotFoundException) { }
        }
        else
        {
            BatteryHistory.Validate(snapshot);
            AtomicJson.Write(FilePath, null, snapshot, Format, Limit);
        }
    }
}
