using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ParityProof.App.Preferences;

/// <summary>
/// Reads named values and leaves out those that <see cref="InvalidAsNullConverter{T}"/> reads as null.
/// </summary>
internal sealed class ValidEntriesConverter<T> : JsonConverter<Dictionary<string, T>>
    where T : struct
{
    private static readonly InvalidAsNullConverter<T?> _valueConverter = new();

    public override Dictionary<string, T>? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            reader.Skip();
            return null;
        }

        Dictionary<string, T> entries = [];
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            string name = reader.GetString()!;
            reader.Read();
            if (_valueConverter.Read(ref reader, typeof(T?), options) is { } value)
            {
                entries[name] = value;
            }
        }

        return entries;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, T> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(
            writer,
            value,
            (JsonTypeInfo<Dictionary<string, T>>)options.GetTypeInfo(typeof(Dictionary<string, T>)));
}
