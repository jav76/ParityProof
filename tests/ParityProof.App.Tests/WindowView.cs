using System.Collections.Generic;
using System.Globalization;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Tests;

/// <summary>
/// The size, text size and theme that a state of the main window is looked at with.
/// </summary>
internal sealed record WindowView(int Width, int Height, int TextPercent, ThemeChoice Theme = ThemeChoice.Dark)
{
    public static WindowView LargeText { get; } = new(1440, 900, 160);

    public static WindowView SmallestWithLargeText { get; } = new(960, 650, 160);

    /// <summary>
    /// From the most to the least room for the layout. The file list makes its columns narrower when it has to, but never
    /// wider again, so one window can show all of them only in this order.
    /// </summary>
    /// <remarks>
    /// The theme changes no size, so one light view for the pictures is enough. WindowThemeTests checks the colors.
    /// </remarks>
    public static IReadOnlyList<WindowView> All { get; } =
    [
        new(1920, 1080, 100),
        new(1440, 900, 100),
        new(1440, 900, 100, ThemeChoice.Light),
        new(1920, 1080, 160),
        new(960, 650, 100),
        LargeText,
        SmallestWithLargeText
    ];

    public string TextScale => (TextPercent / 100.0).ToString("F2", CultureInfo.InvariantCulture);

    public string Description =>
        $"{Width} x {Height}, text at {TextPercent}%{(Theme == ThemeChoice.Light ? ", light theme" : string.Empty)}";

    public override string ToString() => $"{Width}x{Height}-{TextPercent}{(Theme == ThemeChoice.Light ? "-light" : string.Empty)}";
}
