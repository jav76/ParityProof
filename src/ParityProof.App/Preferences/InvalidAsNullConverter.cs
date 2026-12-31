using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ParityProof.App.Preferences;

/// <summary>
/// Reads a value of the wrong type or a number that is too large as null, so that one bad value does not make the whole
/// file unreadable.
/// </summary>
internal sealed class InvalidAsNullConverter<T> : JsonConverter<T>
{
    public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        JsonElement element = JsonElement.ParseValue(ref reader);
        try
        {
            T? value = element.Deserialize(GetTypeInfo(options));

            // A number such as 1e999 is read as infinity, which cannot be written again.
            return value is double number && !double.IsFinite(number) ? default : value;
        }
        catch (JsonException)
        {
            return default;
        }
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, value, GetTypeInfo(options));

    private static JsonTypeInfo<T> GetTypeInfo(JsonSerializerOptions options) =>
        (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
}
