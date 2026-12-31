using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParityProof.App.Preferences;

/// <summary>
/// The content of the preferences file. A value that is missing or has the wrong type is null and means the default.
/// </summary>
/// <remarks>
/// Every property needs <see cref="InvalidAsNullConverter{T}"/>. Choices are stored by name, so that adding or
/// reordering them cannot change what a saved file means.
/// </remarks>
internal sealed record AppPreferences
{
    [JsonConverter(typeof(InvalidAsNullConverter<int?>))]
    public int? Version { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<double?>))]
    public double? TextScale { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? VerificationMode { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? FileFilter { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<bool?>))]
    public bool? ScanForDuplicates { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<Dictionary<string, bool>>))]
    public Dictionary<string, bool>? Columns { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<Dictionary<string, double>>))]
    public Dictionary<string, double>? PanelWidths { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<WindowPlacement>))]
    public WindowPlacement? Window { get; init; }

    /// <summary>
    /// Values saved by a newer version of the app. They are written back, so going back a version does not lose them.
    /// </summary>
    /// <remarks>
    /// Generated JSON code does not support extension data in an init property.
    /// </remarks>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownValues { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppPreferences))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(bool?))]
internal sealed partial class PreferencesJsonContext : JsonSerializerContext;
