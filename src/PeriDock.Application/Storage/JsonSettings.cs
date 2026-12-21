using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Core;

namespace PeriDock.Application.Storage;

public enum LoadStatus { New, Loaded, Migrated, Restored, Reset, ReadOnly }
public sealed record LoadedSettings(Preferences Value, LoadStatus Status);

public interface ISettingsStore
{
    LoadedSettings Load();
    void Save(Preferences value);
}

public sealed class JsonSettings(string directory) : ISettingsStore
{
    public string FilePath { get; } = Path.Combine(directory, "settings.json");
    public string BackupPath => FilePath + ".bak";
    private bool readOnly;
    private const int MaxBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        AllowDuplicateProperties = false,
        WriteIndented = true,
        MaxDepth = 24,
        Converters = { new JsonStringEnumConverter() }
    };

    public LoadedSettings Load()
    {
        bool damaged = false;
        foreach (string path in new[] { FilePath, BackupPath })
        {
            if (!File.Exists(path)) continue;
            try
            {
                byte[] data;
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length > MaxBytes) throw new JsonException();
                    data = new byte[stream.Length];
                    stream.ReadExactly(data);
                }
                using var doc = JsonDocument.Parse(data, new() { MaxDepth = Format.MaxDepth });
                var (version, aliases) = ReadHeader(doc.RootElement);
                if (version > Preferences.CurrentSchema) return ReadOnly();
                var value = JsonSerializer.Deserialize<Preferences>(data, Format) ?? throw new JsonException();
                if (version == 1)
                {
                    // v1 stored a flat map from channel IDs to aliases.
                    if (aliases.ValueKind != JsonValueKind.Undefined)
                    {
                        if (aliases.ValueKind != JsonValueKind.Object || value.Devices is null) throw new JsonException();
                        var names = aliases.Deserialize<Dictionary<string, string?>>(Format) ?? throw new JsonException();
                        foreach (var (id, name) in names)
                            value.Devices[id] = value.For(id) with { Alias = name ?? throw new JsonException() };
                    }
                    value = value with { Schema = Preferences.CurrentSchema };
                }
                if (!Validate(value)) throw new JsonException();
                return new(value, path == BackupPath ? LoadStatus.Restored :
                    version == 1 ? LoadStatus.Migrated : LoadStatus.Loaded);
            }
            catch (JsonException)
            {
                damaged = true;
                try { File.Move(path, path + ".broken-" + Guid.NewGuid().ToString("N")); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return ReadOnly(); }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return ReadOnly(); }
        }
        return new(new(), damaged ? LoadStatus.Reset : LoadStatus.New);
    }

    // Scan every version declaration before binding. A duplicate must never hide a newer schema.
    private static (int Version, JsonElement Aliases) ReadHeader(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        int declarations = 0, version = 0, aliasMaps = 0;
        JsonElement aliases = default;
        foreach (var property in root.EnumerateObject())
        {
            string key;
            try { key = property.Name; }
            catch (InvalidOperationException ex) { throw new JsonException("Invalid settings key.", ex); }
            if (key.Equals("schema", StringComparison.OrdinalIgnoreCase) ||
                key.Equals("version", StringComparison.OrdinalIgnoreCase))
            {
                declarations++;
                if (property.Value.ValueKind == JsonValueKind.Number &&
                    property.Value.TryGetInt32(out version) && version > Preferences.CurrentSchema)
                    return (version, default);
            }
            else if (key.Equals("aliases", StringComparison.OrdinalIgnoreCase))
            {
                aliasMaps++;
                aliases = property.Value;
            }
        }
        if (declarations != 1 || version < 1 || (version == 1 && aliasMaps > 1)) throw new JsonException();
        return (version, aliases);
    }

    private LoadedSettings ReadOnly()
    {
        readOnly = true;
        return new(new(), LoadStatus.ReadOnly);
    }

    private static bool Validate(Preferences settings) =>
        settings.Schema == Preferences.CurrentSchema && Enum.IsDefined(settings.Sort) && settings.HistoryDays is 1 or 7
        && settings.Devices is { Count: <= 500 } && settings.Devices.Values.All(x => x is { IsValid: true })
        && settings.Groups is { Count: <= 500 } && settings.Groups.Values.All(x => !string.IsNullOrWhiteSpace(x))
        && settings.PreviouslySeparate is { Count: <= 500 }
        && settings.PreviouslySeparate.All(id => !string.IsNullOrWhiteSpace(id) && settings.Groups.ContainsKey(id))
        && settings.Bindings is { Count: <= 500 } && settings.Bindings.Values.All(x => x is { Length: 32 } && x.All(char.IsAsciiHexDigit))
        && settings.OfflineLevels is { Count: <= 500 } && settings.OfflineLevels.Values.All(p => p is >= 0 and <= 100)
        && settings.Alerts is { Count: <= 2000 } && settings.Alerts.Values.All(Enum.IsDefined)
        && settings.Last is { Count: <= 500 } && settings.Last.Values.All(cells => cells is { Count: <= Observation.MaxParts }
            && cells.All(x => x?.Value is { IsValid: true } v && !(x.EvidenceAt > v.ReadAt)
                && x.SupersededWindowsPercent is null or (>= 0 and <= 100)));

    public void Save(Preferences value)
    {
        if (readOnly) throw new UnauthorizedAccessException();
        if (!Validate(value)) throw new InvalidDataException();
        AtomicJson.Write(FilePath, BackupPath, value, Format, MaxBytes);
    }
}
