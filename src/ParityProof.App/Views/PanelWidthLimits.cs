using System;
using Avalonia.Data.Converters;

namespace ParityProof.App.Views;

/// <summary>
/// How wide the resizable panels of the main window can be. The file list between them needs the rest of the window.
/// </summary>
internal static class PanelWidthLimits
{
    public const double MIN_SETUP_WIDTH = 240;
    public const double MAX_SETUP_WIDTH = 500;
    public const double MIN_INSPECTOR_WIDTH = 280;
    public const double MAX_INSPECTOR_WIDTH = 600;

    /// <summary>
    /// Turns the width of the window into the largest width of the setup.
    /// </summary>
    public static IValueConverter LargestSetup { get; } =
        new FuncValueConverter<double, double>(windowWidth => LimitSetup(double.PositiveInfinity, windowWidth));

    /// <summary>
    /// Turns the widths of the window and the setup into the largest width of the inspector.
    /// </summary>
    public static IMultiValueConverter LargestInspector { get; } =
        new FuncMultiValueConverter<double, double>(widths => LimitInspector(double.PositiveInfinity, widths[0], widths[1]));

    public static double LimitSetup(double width, double windowWidth) =>
        Math.Clamp(width, MIN_SETUP_WIDTH, Math.Min(MAX_SETUP_WIDTH, Math.Max(260, windowWidth - 600)));

    public static double LimitInspector(double width, double windowWidth, double setupWidth) =>
        Math.Clamp(
            width,
            MIN_INSPECTOR_WIDTH,
            Math.Min(MAX_INSPECTOR_WIDTH, Math.Max(MIN_INSPECTOR_WIDTH, windowWidth - (setupWidth + 400))));
}
