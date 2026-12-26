using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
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
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ConfigureTaskbarSettings } },
        Converters = { new AppearanceConverter<ColorTheme>(), new AppearanceConverter<TaskbarStyle>(),
            new JsonStringEnumConverter() }
    };

    // Keep recovery local to this optional preference. Other nullable integers, such as
    // battery percentages, must still be validated without a permissive converter.
    private static void ConfigureTaskbarSettings(JsonTypeInfo type)
    {
        if (type.Type == typeof(TaskbarPreferences))
        {
            string key = JsonNamingPolicy.CamelCase.ConvertName(nameof(TaskbarPreferences.ShowPercentage));
            type.Properties.Single(p => p.Name == key).CustomConverter = new ShowPercentageConverter();
            return;
        }
        if (type.Type != typeof(DeviceSettings)) return;
        string name = JsonNamingPolicy.CamelCase.ConvertName(nameof(DeviceSettings.TaskbarColor));
        var color = type.Properties.Single(p => p.Name == name);
        color.CustomConverter = new TaskbarColorConverter();
        color.ShouldSerialize = static (_, value) => value != null;
    }

    private sealed class TaskbarColorConverter : JsonConverter<int?>
    {
        public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var rgb)
                && DeviceSettings.ValidTaskbarColor(rgb)) return rgb;
            reader.Skip();
            return null;
        }

        public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
        {
            if (value is int rgb) writer.WriteNumberValue(rgb);
            else writer.WriteNullValue();
        }
    }

    private sealed class ShowPercentageConverter : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.False) return false;
            reader.Skip();
            return true;
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) =>
            writer.WriteBooleanValue(value);
    }

    // The zero values (Jade and Bar) are the defaults for unknown appearance options.
    // SettingsBackup uses its own strict format and never applies these fallbacks.
    private sealed class AppearanceConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String &&
                Enum.TryParse<T>(reader.GetString(), true, out var option) && Enum.IsDefined(option)) return option;
            reader.Skip();
            return default;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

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
                if (version is 2 or 3) value = value with { Schema = Preferences.CurrentSchema };
                // Respect the automatic-check opt-out from preview.6 when upgrading.
                if (doc.RootElement.TryGetProperty("checkUpdatesOnSettings", out var legacy) &&
                    legacy.ValueKind == JsonValueKind.False && !doc.RootElement.TryGetProperty("checkUpdatesOnStartup", out _))
                    value = value with { CheckUpdatesOnStartup = false };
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
                if (value.Taskbar is not { IsValid: true }) value = value with { Taskbar = new() };
                if (!ValidPositions(value.PanelPositions)) value = value with { PanelPositions = [] };
                // Discard only the invalid link, retaining aliases, history and other devices.
                if (value.Devices is { Count: <= 500 })
                    foreach (var (id, device) in value.Devices)
                        if (device?.DriverUrl is { } url && !DriverAddress.TryParse(url, out _))
                            value.Devices[id] = device with { DriverUrl = null };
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

    private static bool ValidPositions(Dictionary<string, PanelPositions>? positions) =>
        positions is { Count: <= PanelPositions.Limit } &&
        positions.All(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is { IsValid: true });

    private static bool Validate(Preferences settings) =>
        settings.Schema == Preferences.CurrentSchema && settings.Taskbar is { IsValid: true } && Enum.IsDefined(settings.Sort) && Enum.IsDefined(settings.Theme)
        && BatteryHistory.SupportsRetention(settings.HistoryDays) && ValidPositions(settings.PanelPositions)
        && settings.Devices is { Count: <= 500 } && settings.Devices.Values.All(x => x is { IsValid: true })
        && settings.Groups is { Count: <= 500 } && settings.Groups.Values.All(x => !string.IsNullOrWhiteSpace(x))
        && settings.PreviouslySeparate is { Count: <= 500 }
        && settings.PreviouslySeparate.All(id => !string.IsNullOrWhiteSpace(id) && settings.Groups.ContainsKey(id))
        && settings.Bindings is { Count: <= 500 } && settings.Bindings.Values.All(x => x is { Length: 32 } && x.All(char.IsAsciiHexDigit))
        && settings.OfflineLevels is { Count: <= 500 } && settings.OfflineLevels.Values.All(p => p is >= 0 and <= 100)
        && settings.Alerts is { Count: <= 2000 } && settings.Alerts.Values.All(a => a is AlertSeverity.None or AlertSeverity.Low or AlertSeverity.Critical)
        && settings.Last is { Count: <= 500 } && settings.Last.Values.All(cells => cells is { Count: <= Observation.MaxParts }
            && cells.All(x => x?.Value is { IsValid: true } v && !(x.EvidenceAt > v.ReadAt)
                && x.SupersededWindowsPercent is null or (>= 0 and <= 100)));

    public void Save(Preferences value)
    {
        if (readOnly) throw new UnauthorizedAccessException();
        if (!Validate(value)) throw new InvalidDataException();
        // Keep the earliest safe schema. Older readers must not quarantine a new
        // component enum or silently resume recording when history was paused.
        bool needsV4 = value.HistoryPaused || value.Last.Values.Any(list =>
            list.Any(c => c.Value.Position == BatteryPosition.Case));
        var persisted = needsV4 ? value : value with { Schema = value.HistoryDays == 30 ? 3 : 2 };
        AtomicJson.Write(FilePath, BackupPath, persisted, Format, MaxBytes);
    }
}
