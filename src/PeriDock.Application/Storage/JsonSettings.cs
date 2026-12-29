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
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { ConfigureSettings } },
        Converters = { new NamedOptionConverter<ColorTheme>(recover: true), new NamedOptionConverter<TaskbarStyle>(recover: true),
            new NamedOptionConverter<DeviceIcon>(recover: true), new GlanceShortcutConverter(),
            new JsonStringEnumConverter() }
    };

    private static readonly JsonSerializerOptions Compact = new(Format) { WriteIndented = false };

    // Recovery applies only to these display properties. Readings, bindings and
    // monitoring permissions must still be validated without permissive converters.
    private static void ConfigureSettings(JsonTypeInfo type)
    {
        if (type.Type == typeof(Preferences))
        {
            var expansion = type.Properties.Single(p => p.Name == JsonNamingPolicy.CamelCase.ConvertName(nameof(Preferences.Expansion)));
            expansion.CustomConverter = new ExpansionConverter();
            type.Properties.Single(p => p.Name == "glanceKey").ShouldSerialize =
                static (_, value) => value is GlanceShortcut key && key != GlanceShortcut.Disabled;
            var seconds = type.Properties.Single(p => p.Name == "glanceSeconds");
            seconds.CustomConverter = new GlanceSecondsConverter();
            seconds.ShouldSerialize = static (_, value) => value is not GlanceDuration.Default;
            type.Properties.Single(p => p.Name == "reminders").ShouldSerialize =
                static (_, value) => value is ReminderTemplate t && t != ReminderTemplate.Standard;
            type.Properties.Single(p => p.Name == "boundAlerts").ShouldSerialize =
                static (owner, _) => ((Preferences)owner).BoundAlerts.Count > 0;
            // Keep earlier schemas byte-compatible. In v9 both fields are
            // mandatory, so an omitted opt-out cannot turn into an opt-in.
            foreach (var field in type.Properties.Where(p => p.Name is "automaticReading" or "readingChoices"))
                field.ShouldSerialize = static (owner, _) => ((Preferences)owner).Schema >= 9;
            return;
        }
        if (type.Type == typeof(TaskbarPreferences))
        {
            string key = JsonNamingPolicy.CamelCase.ConvertName(nameof(TaskbarPreferences.ShowPercentage));
            type.Properties.Single(p => p.Name == key).CustomConverter = new ShowPercentageConverter();
            return;
        }
        if (type.Type != typeof(DeviceSettings)) return;
        var icon = type.Properties.Single(p => p.Name == JsonNamingPolicy.CamelCase.ConvertName(nameof(DeviceSettings.Icon)));
        icon.ShouldSerialize = static (_, value) => value is not DeviceIcon.Automatic;
        type.Properties.Single(p => p.Name == "quietDischarge").ShouldSerialize = static (_, value) => value != null;
        string name = JsonNamingPolicy.CamelCase.ConvertName(nameof(DeviceSettings.TaskbarColor));
        var color = type.Properties.Single(p => p.Name == name);
        color.CustomConverter = new TaskbarColorConverter();
        color.ShouldSerialize = static (_, value) => value != null;
    }

    private sealed class GlanceShortcutConverter : JsonConverter<GlanceShortcut>
    {
        // Schema 7 stored only these names. Never turn arbitrary strings, numeric
        // enum values or an incomplete pair into a system-wide registration.
        private static readonly (string Name, GlanceShortcut Key)[] Presets =
        [
            (nameof(GlanceShortcut.CtrlAltB), GlanceShortcut.CtrlAltB),
            (nameof(GlanceShortcut.CtrlAltP), GlanceShortcut.CtrlAltP),
            (nameof(GlanceShortcut.CtrlShiftF8), GlanceShortcut.CtrlShiftF8),
            (nameof(GlanceShortcut.CtrlShiftF9), GlanceShortcut.CtrlShiftF9),
            (nameof(GlanceShortcut.CtrlAltF10), GlanceShortcut.CtrlAltF10)
        ];

        internal static string? PresetName(GlanceShortcut key)
        {
            foreach (var preset in Presets)
                if (preset.Key == key) return preset.Name;
            return null;
        }

        public override GlanceShortcut Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                var name = reader.GetString();
                foreach (var preset in Presets)
                    if (preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return preset.Key;
                return default;
            }
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                return default;
            }
            using var document = JsonDocument.ParseValue(ref reader);
            uint modifiers = 0, key = 0;
            foreach (var field in document.RootElement.EnumerateObject())
            {
                if (field.Value.ValueKind != JsonValueKind.Number || !field.Value.TryGetUInt32(out var number) ||
                    number == 0) return default;
                if (field.NameEquals("modifiers") && modifiers == 0) modifiers = number;
                else if (field.NameEquals("key") && key == 0) key = number;
                else return default;
            }
            var choice = new GlanceShortcut(modifiers, key);
            return choice.IsValid ? choice : default;
        }

        public override void Write(Utf8JsonWriter writer, GlanceShortcut value, JsonSerializerOptions options)
        {
            if (PresetName(value) is { } name)
            {
                writer.WriteStringValue(name);
                return;
            }
            writer.WriteStartObject();
            writer.WriteNumber("modifiers", value.Modifiers);
            writer.WriteNumber("key", value.Key);
            writer.WriteEndObject();
        }
    }

    private sealed class GlanceSecondsConverter : JsonConverter<int>
    {
        public override int Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var seconds) &&
                GlanceDuration.IsValid(seconds)) return seconds;
            reader.Skip();
            return GlanceDuration.Default;
        }

        public override void Write(Utf8JsonWriter writer, int value, JsonSerializerOptions options) =>
            writer.WriteNumberValue(value);
    }

    // Registered on Preferences.Expansion only, so the value itself can use
    // normal serialization without recursion or a duplicated list of properties.
    private sealed class ExpansionConverter : JsonConverter<PanelExpansion>
    {
        public override bool HandleNull => true;
        public override PanelExpansion Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var node = JsonDocument.ParseValue(ref reader);
            try { return node.RootElement.Deserialize<PanelExpansion>(options) ?? new(); }
            catch (JsonException) { return new(); }
        }

        public override void Write(Utf8JsonWriter writer, PanelExpansion value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value, options);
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

    public LoadedSettings Load() => Read(preserveFiles: false);
    public LoadedSettings LoadSnapshot() => Read(preserveFiles: true);

    private LoadedSettings Read(bool preserveFiles)
    {
        bool damaged = false;
        foreach (string path in new[] { FilePath, BackupPath })
        {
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
                var (version, aliases, namedShortcut) = ReadHeader(doc.RootElement);
                if (version > Preferences.CurrentSchema) return ReadOnly();
                var value = JsonSerializer.Deserialize<Preferences>(data, Format) ?? throw new JsonException();
                if (version < 8)
                    value = value with
                    {
                        Schema = Preferences.CurrentSchema,
                        GlanceKey = version == 7 && namedShortcut ? value.GlanceKey : GlanceShortcut.Disabled,
                        GlanceSeconds = GlanceDuration.Default
                    };
                else if (version < Preferences.CurrentSchema) value = value with { Schema = Preferences.CurrentSchema };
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
                }
                if (value.Taskbar is not { IsValid: true }) value = value with { Taskbar = new() };
                if (!ValidPositions(value.PanelPositions)) value = value with { PanelPositions = [] };
                if (!ValidConnections(value.KnownConnections)) value = value with { KnownConnections = [] };
                if (!ValidDismissals(value.DismissedAssociations)) value = value with { DismissedAssociations = [] };
                // Discard only the invalid link, retaining aliases, history and other devices.
                if (value.Devices is { Count: <= Preferences.DeviceLimit })
                    foreach (var (id, device) in value.Devices)
                        if (device?.DriverUrl is { } url && !DriverAddress.TryParse(url, out _))
                            value.Devices[id] = device with { DriverUrl = null };
                if (!Validate(value)) throw new JsonException();
                DeviceOrder.RepairDuplicates(value);
                // A backup can predate an opt-out. Do not re-register global keys,
                // contact the update server, discover controllers or record new history
                // on the strength of the previous settings file alone.
                if (path == BackupPath) return new(value with
                {
                    CheckUpdatesOnStartup = false,
                    AutomaticReading = false,
                    ReadingChoices = value.ReadingChoices.Where(p => !p.Value.Enabled).ToDictionary(),
                    GlanceKey = GlanceShortcut.Disabled,
                    GamepadsEnabled = false,
                    HistoryPaused = value.HistoryEnabled
                }, LoadStatus.Restored);
                return new(value, version == 1 ? LoadStatus.Migrated : LoadStatus.Loaded);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                // File.Exists also reports false on access errors. Only confirmed
                // absence permits stepping back to an older preference snapshot.
            }
            catch (JsonException)
            {
                damaged = true;
                if (preserveFiles) return ReadOnly();
                try { File.Move(path, path + ".broken-" + Guid.NewGuid().ToString("N")); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return ReadOnly(); }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return ReadOnly(); }
        }
        // A shutdown or a failed first write can leave only the quarantined
        // files. Missing configuration in this case is not a new installation.
        if (!damaged)
        {
            try
            {
                damaged = HasQuarantinedFile(FilePath) || HasQuarantinedFile(BackupPath);
            }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { return ReadOnly(); }
        }
        return damaged ? new(new() { CheckUpdatesOnStartup = false, AutomaticReading = false }, LoadStatus.Reset) :
            new(new(), LoadStatus.New);
    }

    private static bool HasQuarantinedFile(string path)
    {
        var prefix = Path.GetFileName(path) + ".broken-";
        return Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(path))!, prefix + "*")
            .Any(file => Path.GetFileName(file) is { } name && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out _));
    }

    // Scan every version declaration before binding. A duplicate must never hide a newer schema.
    private static (int Version, JsonElement Aliases, bool NamedShortcut) ReadHeader(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
        int declarations = 0, version = 0, aliasMaps = 0;
        JsonElement aliases = default;
        bool namedShortcut = false, automaticReading = false, readingChoices = false, rollback = false, invalidRollback = false;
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
                    return (version, default, false);
            }
            else if (key.Equals("glanceKey", StringComparison.OrdinalIgnoreCase))
                namedShortcut = property.Value.ValueKind == JsonValueKind.String;
            else if (key.Equals("automaticReading", StringComparison.OrdinalIgnoreCase))
                automaticReading = true;
            else if (key.Equals("readingChoices", StringComparison.OrdinalIgnoreCase))
                readingChoices = true;
            else if (key.Equals("alternateRollback", StringComparison.OrdinalIgnoreCase))
            {
                invalidRollback |= rollback || property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False);
                rollback = true;
            }
            else if (key.Equals("aliases", StringComparison.OrdinalIgnoreCase))
            {
                aliasMaps++;
                aliases = property.Value;
            }
        }
        if (declarations != 1 || version < 1 || (version == 1 && aliasMaps > 1) ||
            automaticReading != (version >= 9) || readingChoices != (version >= 9) ||
            invalidRollback || rollback && version < 10 || !rollback && version == 10) throw new JsonException();
        return (version, aliases, namedShortcut);
    }

    private LoadedSettings ReadOnly()
    {
        readOnly = true;
        return new(new() { CheckUpdatesOnStartup = false, AutomaticReading = false }, LoadStatus.ReadOnly);
    }

    private static bool ValidPositions(Dictionary<string, PanelPositions>? positions) =>
        positions is { Count: <= PanelPositions.Limit } &&
        positions.All(pair => !string.IsNullOrWhiteSpace(pair.Key) && pair.Value is { IsValid: true });

    private static bool ValidDismissals(List<string>? items) =>
        items is { Count: <= Preferences.SuggestionLimit } &&
        items.All(id => id is { Length: 64 } && id.All(char.IsAsciiHexDigitUpper)) &&
        items.Distinct(StringComparer.Ordinal).Count() == items.Count;

    private static bool ValidConnections(Dictionary<string, ConnectionInfo>? items) =>
        items is { Count: <= Preferences.DeviceLimit } && items.Values.All(c => c is { IsValid: true });

    internal static bool Validate(Preferences settings) =>
        settings.Schema == Preferences.CurrentSchema && settings.Reminders is { IsValid: true }
        && settings.GlanceKey.IsValid && GlanceDuration.IsValid(settings.GlanceSeconds)
        && settings.Taskbar is { IsValid: true } && Enum.IsDefined(settings.Sort) && Enum.IsDefined(settings.Theme)
        && settings.Expansion is not null && BatteryHistory.SupportsRetention(settings.HistoryDays) && ValidPositions(settings.PanelPositions)
        && settings.Devices is { Count: <= Preferences.DeviceLimit } && settings.Devices.Values.All(x => x is { IsValid: true })
        && settings.Groups is { Count: <= Preferences.DeviceLimit } && settings.Groups.Values.All(x => !string.IsNullOrWhiteSpace(x))
        && settings.PreviouslySeparate is { Count: <= Preferences.DeviceLimit }
        && settings.PreviouslySeparate.All(id => !string.IsNullOrWhiteSpace(id) && settings.Groups.ContainsKey(id))
        && settings.Bindings is { Count: <= Preferences.DeviceLimit } && settings.Bindings.Values.All(x => x is { Length: 32 } && x.All(char.IsAsciiHexDigit))
        && ValidConnections(settings.KnownConnections)
        && ValidDismissals(settings.DismissedAssociations)
        && settings.ReadingChoices is { Count: <= Preferences.DeviceLimit }
        && settings.ReadingChoices.All(p => ReadingChoice.ValidChannel(p.Key) && p.Value is { IsValid: true })
        && settings.OfflineLevels is { Count: <= Preferences.DeviceLimit } && settings.OfflineLevels.Values.All(p => p is >= 0 and <= 100)
        && settings.Alerts is { Count: <= Preferences.AlertLimit } && settings.Alerts.Values.All(a => a is AlertSeverity.None or AlertSeverity.Low or AlertSeverity.Critical)
        && BindingAlerts.Valid(settings)
        && settings.Last is { Count: <= Preferences.DeviceLimit } && settings.Last.Values.All(cells => cells is { Count: <= Observation.MaxParts }
            && cells.All(x => x?.Value is { IsValid: true } v && !(x.EvidenceAt > v.ReadAt)
                && x.SupersededWindowsPercent is null or (>= 0 and <= 100)));

    public void Save(Preferences value)
    {
        if (readOnly) throw new UnauthorizedAccessException();
        // If even the currently connected cells exceed the persistent notification
        // limit, retain every latch in memory to avoid repeating alerts this session.
        if (value.Alerts is { Count: > Preferences.AlertLimit })
            value = value with { Alerts = new(value.Alerts.Take(Preferences.AlertLimit)) };
        if (!Validate(value)) throw new InvalidDataException();
        // Keep the earliest safe schema. Older readers must not quarantine a new
        // component enum or silently resume recording when history was paused.
        bool needsV4 = value.HistoryPaused || value.Last.Values.Any(list =>
            list.Any(c => c.Value.Position == BatteryPosition.Case));
        bool needsV5 = value.GamepadsEnabled || value.KnownConnections.Values.Any(c => c.Kind == DeviceKind.Gamepad)
            || value.Last.Values.Any(list => list.Any(c => c.Value.Source == Origin.StandardHid));
        // v5 would quarantine the entire file if an observation carried only
        // a charging flag, without a percentage, tier or voltage.
        bool needsV6 = value.Reminders != ReminderTemplate.Standard || value.Devices.Values.Any(d => d.QuietDischarge != null)
            || value.Last.Values.Any(cells => cells.Any(c => c.Value.ChargeOnly));
        bool needsV8 = value.GlanceSeconds != GlanceDuration.Default ||
            value.GlanceKey != GlanceShortcut.Disabled && GlanceShortcutConverter.PresetName(value.GlanceKey) == null;
        bool needsV9 = !value.AutomaticReading || value.ReadingChoices.Count != 0;
        // Older versions validate Origin and would quarantine settings containing
        // a broadcast reading. Only require v11 when this new value is present.
        bool needsV11 = value.Last.Values.Any(cells => cells.Any(c => c.Value.Source == Origin.BluetoothAdvert));
        var persisted = value with { Schema = needsV11 ? 11 : value.AlternateRollback.HasValue ? 10 : needsV9 ? 9 : needsV8 ? 8 : value.GlanceKey != GlanceShortcut.Disabled ? 7 :
            needsV6 ? 6 : needsV5 ? 5 : needsV4 ? 4 : value.HistoryDays == 30 ? 3 : 2 };
        AtomicJson.Write(FilePath, BackupPath, persisted, Format, MaxBytes, Compact);
    }
}
