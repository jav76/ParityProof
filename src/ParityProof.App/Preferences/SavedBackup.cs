using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParityProof.App.Preferences;

/// <summary>
/// A backup in the preferences file, under the path of its folder. A value that is missing or has the wrong type is null.
/// </summary>
internal record struct SavedBackup
{
    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? Name { get; init; }

    [JsonConverter(typeof(InvalidAsNullConverter<bool?>))]
    public bool? IsEnabled { get; init; }

    /// <summary>
    /// The drive that the backup is on. Empty when that drive has no ID.
    /// </summary>
    [JsonConverter(typeof(InvalidAsNullConverter<string>))]
    public string? VolumeId { get; init; }

    /// <summary>
    /// Values saved by a newer version of the app. They are written back.
    /// </summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownValues { get; set; }

    /// <summary>
    /// Marks a change that takes the backup out of the file.
    /// </summary>
    [JsonIgnore]
    public bool IsRemoved { get; init; }
}

/// <summary>
/// The app treats folders as the same if their paths differ only in case or in a separator at the end.
/// </summary>
internal sealed class BackupPathComparer : IEqualityComparer<string>
{
    public static BackupPathComparer Instance { get; } = new();

    public bool Equals(string? x, string? y) => StringComparer.OrdinalIgnoreCase.Equals(Trim(x), Trim(y));

    public int GetHashCode(string path) => StringComparer.OrdinalIgnoreCase.GetHashCode(Trim(path)!);

    private static string? Trim(string? path) => path is null ? null : Path.TrimEndingDirectorySeparator(path);
}
