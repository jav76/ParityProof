using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParityProof.App.Preferences;

/// <summary>
/// The content of the preferences file. A value that is missing or has the wrong type is null and means the default.
/// </summary>
/// <remarks>
/// Every property needs <see cref="InvalidAsNullConverter{T}"/> or <see cref="ValidEntriesConverter{T}"/>, and a line in
/// <see cref="ChangesSince"/> and <see cref="With"/>. Choices are stored by name, so that adding or reordering them
/// cannot change what a saved file means.
/// </remarks>
internal sealed record AppPreferences
{
    [JsonConverter(typeof(InvalidAsNullConverter<int?>))]
    public int? Version { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<double?>))]
    public double? TextScale { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? Theme { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? VerificationMode { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? FileFilter { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<bool?>))]
    public bool? ScanForDuplicates { get; init; }

    [JsonConverter(typeof(ValidEntriesConverter<bool>))]
    public Dictionary<string, bool>? Columns { get; init; }

    [JsonConverter(typeof(ValidEntriesConverter<double>))]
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

    /// <summary>
    /// Returns only the values that are not the same in <paramref name="earlier"/>.
    /// </summary>
    public AppPreferences ChangesSince(AppPreferences earlier) => new()
    {
        TextScale = TextScale == earlier.TextScale ? null : TextScale,
        Theme = Theme == earlier.Theme ? null : Theme,
        VerificationMode = VerificationMode == earlier.VerificationMode ? null : VerificationMode,
        FileFilter = FileFilter == earlier.FileFilter ? null : FileFilter,
        ScanForDuplicates = ScanForDuplicates == earlier.ScanForDuplicates ? null : ScanForDuplicates,
        Columns = ChangedEntries(Columns, earlier.Columns),
        PanelWidths = ChangedEntries(PanelWidths, earlier.PanelWidths),
        Window = Window == earlier.Window ? null : Window,
    };

    /// <summary>
    /// Returns these preferences with each value replaced that <paramref name="changes"/> has.
    /// </summary>
    public AppPreferences With(AppPreferences changes) => this with
    {
        TextScale = changes.TextScale ?? TextScale,
        Theme = changes.Theme ?? Theme,
        VerificationMode = changes.VerificationMode ?? VerificationMode,
        FileFilter = changes.FileFilter ?? FileFilter,
        ScanForDuplicates = changes.ScanForDuplicates ?? ScanForDuplicates,
        Columns = WithEntries(Columns, changes.Columns),
        PanelWidths = WithEntries(PanelWidths, changes.PanelWidths),
        Window = changes.Window ?? Window,
    };

    private static Dictionary<string, T>? ChangedEntries<T>(Dictionary<string, T>? entries, Dictionary<string, T>? earlier)
        where T : struct
    {
        Dictionary<string, T> changed = new(entries?.Except(earlier ?? []) ?? []);
        return changed.Count == 0 ? null : changed;
    }

    private static Dictionary<string, T>? WithEntries<T>(Dictionary<string, T>? entries, Dictionary<string, T>? changes)
        where T : struct
    {
        if (entries is null || changes is null)
        {
            return changes ?? entries;
        }

        Dictionary<string, T> result = new(entries);
        foreach ((string name, T value) in changes)
        {
            result[name] = value;
        }

        return result;
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AppPreferences))]
[JsonSerializable(typeof(int?))]
[JsonSerializable(typeof(double?))]
[JsonSerializable(typeof(bool?))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(Dictionary<string, double>))]
internal sealed partial class PreferencesJsonContext : JsonSerializerContext;
