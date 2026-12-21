using System.Text.Json;
using System.Text.Json.Serialization;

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
                if (new FileInfo(path).Length > MaxBytes) throw new JsonException();
                var data = File.ReadAllBytes(path);
                using var doc = JsonDocument.Parse(data, new() { MaxDepth = 24 });
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    (!root.TryGetProperty("schema", out var schema) && !root.TryGetProperty("version", out schema)) ||
                    schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out int version) || version < 1)
                    throw new JsonException();
                if (version > Preferences.CurrentSchema) return ReadOnly();
                var value = JsonSerializer.Deserialize<Preferences>(data, Format) ?? throw new JsonException();
                if (version == 1)
                {
                    // v1 stored a flat map from channel IDs to aliases.
                    if (root.TryGetProperty("aliases", out var aliases))
                    {
                        if (aliases.ValueKind != JsonValueKind.Object || value.Devices is null) throw new JsonException();
                        foreach (var alias in aliases.EnumerateObject())
                        {
                            if (alias.Value.ValueKind != JsonValueKind.String) throw new JsonException();
                            value.Devices[alias.Name] = value.For(alias.Name) with { Alias = alias.Value.GetString() };
                        }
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

    private LoadedSettings ReadOnly()
    {
        readOnly = true;
        return new(new(), LoadStatus.ReadOnly);
    }

    private static bool Validate(Preferences settings) =>
        settings.Schema == Preferences.CurrentSchema && Enum.IsDefined(settings.Sort)
        && settings.Devices is { Count: <= 500 } && settings.Devices.Values.All(x => x is { IsValid: true })
        && settings.Groups is { Count: <= 500 } && settings.Groups.Values.All(x => !string.IsNullOrWhiteSpace(x))
        && settings.Bindings is { Count: <= 500 } && settings.Bindings.Values.All(x => x is { Length: 32 } && x.All(char.IsAsciiHexDigit))
        && settings.Alerts is { Count: <= 2000 } && settings.Alerts.Values.All(Enum.IsDefined)
        && settings.Last is { Count: <= 500 } && settings.Last.Values.All(cells => cells is { Count: <= 32 }
            && cells.All(x => x?.Value is { IsValid: true } v && Enum.IsDefined(v.Source) && Enum.IsDefined(v.Power)
                && Enum.IsDefined(v.Charge) && (v.Tier is null || Enum.IsDefined(v.Tier.Value)) && !(x.EvidenceAt > v.ReadAt)));

    public void Save(Preferences value)
    {
        if (readOnly) throw new UnauthorizedAccessException();
        if (!Validate(value)) throw new InvalidDataException();
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, value, Format);
                if (file.Length > MaxBytes) throw new InvalidDataException();
                file.Flush(flushToDisk: true);
            }
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
