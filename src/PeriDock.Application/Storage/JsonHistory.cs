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

    public BatteryHistory Load(DateTimeOffset now, int days = BatteryHistory.DefaultDays)
    {
        if (!File.Exists(FilePath)) return new(null, now, days);
        using var stream = File.OpenRead(FilePath);
        if (stream.Length > Limit) throw new InvalidDataException();
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        CheckSize(data);
        var snapshot = JsonSerializer.Deserialize<HistorySnapshot>(data, Format) ?? throw new InvalidDataException();
        return new(snapshot, now, days);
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
            if (File.Exists(FilePath)) File.Delete(FilePath);
        }
        else
        {
            BatteryHistory.Validate(snapshot);
            AtomicJson.Write(FilePath, null, snapshot, Format, Limit);
        }
    }
}
