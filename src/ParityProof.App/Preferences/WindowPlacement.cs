using System.Text.Json.Serialization;

namespace ParityProof.App.Preferences;

/// <summary>
/// Size in device-independent pixels, position in screen pixels. Both describe the window when it is not maximized.
/// </summary>
internal sealed record WindowPlacement(
    [property: JsonConverter(typeof(InvalidAsNullConverter<double?>))] double? Width,
    [property: JsonConverter(typeof(InvalidAsNullConverter<double?>))] double? Height,
    [property: JsonConverter(typeof(InvalidAsNullConverter<int?>))] int? X,
    [property: JsonConverter(typeof(InvalidAsNullConverter<int?>))] int? Y,
    [property: JsonConverter(typeof(InvalidAsNullConverter<bool?>))] bool? IsMaximized);
