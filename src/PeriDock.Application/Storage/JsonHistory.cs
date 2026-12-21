using System.Text.Json;

namespace PeriDock.Application.Storage;

public sealed class JsonHistory(string directory)
{
    private const int Limit = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new() { MaxDepth = 8 };
    public string FilePath { get; } = Path.Combine(directory, "history-v1.json");

    public BatteryHistory Load(DateTimeOffset now)
    {
        if (!File.Exists(FilePath)) return new(null, now);
        using var stream = File.OpenRead(FilePath);
        if (stream.Length > Limit) throw new InvalidDataException();
        var snapshot = JsonSerializer.Deserialize<HistorySnapshot>(stream, Format) ?? throw new InvalidDataException();
        return new(snapshot, now);
    }

    // Only called on explicit disable or on an opt-in capture. History has no backup after removal.
    public void Save(HistorySnapshot? snapshot)
    {
        if (snapshot is null)
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        else AtomicJson.Write(FilePath, null, snapshot, Format, Limit);
    }
}
