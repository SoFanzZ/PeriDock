using System.Text.Json;
using System.Text.Json.Serialization;

namespace PeriDock.Application.Storage;

// Enum.TryParse also accepts numeric strings and comma-separated flags, even for
// non-flags enums. Only a single named choice is valid in these pickers.
internal sealed class NamedOptionConverter<T>(bool recover = false) : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } name &&
            Enum.TryParse<T>(name, true, out var option) &&
            string.Equals(Enum.GetName(option), name, StringComparison.OrdinalIgnoreCase)) return option;
        if (!recover) throw new JsonException("Unknown option.");
        reader.Skip();
        return default;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException("Unknown option."));
}
