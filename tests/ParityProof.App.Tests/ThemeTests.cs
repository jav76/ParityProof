using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class ThemeTests : IDisposable
{
    private const double MINIMUM_TEXT_CONTRAST = 4.5;
    private const double MINIMUM_MARK_CONTRAST = 3;
    private const double MINIMUM_COLOR_BLIND_DISTANCE = 8;
    private const double MINIMUM_DISTANCE = 15;
    private const double MINIMUM_FONT_SIZE = 12;

    private static readonly string[] Surfaces = ["SurfaceWindow", "SurfacePanel", "SurfaceRaised"];

    private static readonly string[] Statuses =
        ["StatusVerified", "StatusPartial", "StatusMissing", "StatusCorrupt", "StatusNotChecked"];

    private readonly List<Window> _windows = [];

    [AvaloniaTheory]
    [InlineData("TextPrimary")]
    [InlineData("TextSecondary")]
    [InlineData("TextMuted")]
    public void Text_IsReadableOnEverySurface(string text)
    {
        Assert.All(Surfaces, surface => AssertContrast(MINIMUM_TEXT_CONTRAST, text, surface));
    }

    [AvaloniaTheory]
    [InlineData("ActionPrimary")]
    [InlineData("ActionPrimaryHover")]
    [InlineData("ActionPrimaryPressed")]
    public void PrimaryButtonText_IsReadable(string background)
    {
        AssertContrast(MINIMUM_TEXT_CONTRAST, "ActionPrimaryText", background);
    }

    [AvaloniaFact]
    public void StatusColors_StandOutFromEverySurface()
    {
        Assert.All(Statuses, status =>
            Assert.All(Surfaces, surface => AssertContrast(MINIMUM_MARK_CONTRAST, status, surface)));
    }

    [AvaloniaFact]
    public void StatusColors_CanBeToldApartAlsoWithColorBlindness()
    {
        for (int i = 0; i < Statuses.Length; i++)
        {
            for (int j = i + 1; j < Statuses.Length; j++)
            {
                Color first = FindColor(Statuses[i]);
                Color second = FindColor(Statuses[j]);
                double distance = ColorMeasurements.Distance(first, second);
                double colorBlindDistance = ColorMeasurements.ColorBlindDistance(first, second);
                Assert.True(
                    distance >= MINIMUM_DISTANCE && colorBlindDistance >= MINIMUM_COLOR_BLIND_DISTANCE,
                    $"{Statuses[i]} and {Statuses[j]}: {distance:F1}, with color blindness {colorBlindDistance:F1}");
            }
        }
    }

    // Known values, so that a mistake in the measurements cannot make the tests above pass.
    [Fact]
    public void ColorMeasurements_MatchKnownValues()
    {
        Assert.Equal(21, ColorMeasurements.Contrast(Colors.Black, Colors.White), 3);
        Assert.Equal(4.54, ColorMeasurements.Contrast(Color.Parse("#767676"), Colors.White), 2);
        Assert.Equal(100, ColorMeasurements.Distance(Colors.Black, Colors.White), 1);
        Assert.Equal(
            5.6,
            ColorMeasurements.ColorBlindDistance(Color.Parse("#10B981"), Color.Parse("#F43F5E")),
            1);
    }

    [AvaloniaFact]
    public void StockControls_UseTheThemeColors()
    {
        Assert.Equal(FindColor("SurfaceWindow"), Find<Color>("SystemRegionColor"));
        Assert.Equal(FindColor("SurfaceRaised"), Find<Color>("SystemChromeMediumLowColor"));
        Assert.Equal(FindColor("TextPrimary"), Find<Color>("SystemBaseHighColor"));
        Color accent = Find<Color>("SystemAccentColor");
        Assert.Equal(FindColor("ControlAccent"), accent);
        Assert.True(ColorMeasurements.Contrast(accent, Colors.White) >= MINIMUM_TEXT_CONTRAST);
        Assert.All(Surfaces, surface =>
            Assert.True(ColorMeasurements.Contrast(accent, FindColor(surface)) >= MINIMUM_MARK_CONTRAST));
    }

    [AvaloniaTheory]
    [InlineData("FontText", "Barlow", FontWeight.Normal)]
    [InlineData("FontText", "Barlow", FontWeight.Medium)]
    [InlineData("FontText", "Barlow", FontWeight.SemiBold)]
    [InlineData("FontHeading", "Barlow Semi Condensed", FontWeight.Medium)]
    [InlineData("FontHeading", "Barlow Semi Condensed", FontWeight.SemiBold)]
    [InlineData("FontData", "IBM Plex Mono", FontWeight.Normal)]
    [InlineData("FontData", "IBM Plex Mono", FontWeight.Medium)]
    public void Fonts_ComeFromTheBundledFiles(string token, string familyName, FontWeight weight)
    {
        Assert.True(FontManager.Current.TryGetGlyphTypeface(
            new Typeface(Find<FontFamily>(token), FontStyle.Normal, weight),
            out GlyphTypeface? typeface));

        Assert.StartsWith(familyName, typeface.FamilyName);
        Assert.Equal(weight, typeface.Weight);
        Assert.Equal(FontSimulations.None, typeface.PlatformTypeface.FontSimulations);
    }

    [AvaloniaFact]
    public void Fonts_ShipWithTheirLicenses()
    {
        string[] families = AssetLoader.GetAssets(new Uri("avares://ParityProof.App/Assets/Fonts"), null)
            .Where(asset => asset.AbsolutePath.EndsWith(".ttf", StringComparison.Ordinal))
            .Select(asset => asset.Segments[^2].TrimEnd('/'))
            .Distinct()
            .ToArray();

        Assert.Equal(3, families.Length);
        Assert.All(families, family => Assert.Contains(
            "SIL Open Font License",
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "licenses", family, "OFL.txt")),
            StringComparison.OrdinalIgnoreCase));
    }

    [AvaloniaTheory]
    [InlineData("FontSizeCaption")]
    [InlineData("FontSizeSmall")]
    [InlineData("FontSizeBody")]
    [InlineData("FontSizeEmphasis")]
    [InlineData("FontSizeTitle")]
    [InlineData("FontSizeVerdict")]
    public void FontSizes_AreLargeEnoughToRead(string token)
    {
        Assert.True(Find<double>(token) >= MINIMUM_FONT_SIZE);
    }

    [AvaloniaFact]
    public void Spacing_GrowsStepByStep()
    {
        double[] steps = new[] { "SpaceXSmall", "SpaceSmall", "SpaceMedium", "SpaceLarge", "SpaceXLarge" }
            .Select(Find<double>)
            .ToArray();

        Assert.Equal(steps.Distinct().Order(), steps);
    }

    [AvaloniaTheory]
    [InlineData("figures")]
    [InlineData("data")]
    public void Digits_LineUp(string textClass)
    {
        TextBlock ones = new() { Text = "111111", Classes = { textClass } };
        TextBlock eights = new() { Text = "888888", Classes = { textClass } };
        Show(new StackPanel { Orientation = Orientation.Horizontal, Children = { ones, eights } });

        Assert.True(ones.Bounds.Width > 0);
        Assert.Equal(ones.Bounds.Width, eights.Bounds.Width);
    }

    [AvaloniaTheory]
    [InlineData("primary", "ActionPrimary", "ActionPrimaryHover", "ActionPrimaryText")]
    [InlineData("secondary", null, "SurfaceRaised", "TextPrimary")]
    [InlineData("quiet", null, "SurfaceRaised", "TextPrimary")]
    public void Buttons_FollowTheThemeAlsoUnderThePointer(string buttonClass, string? normal, string hover, string text)
    {
        Button button = new() { Content = "Verify", Classes = { buttonClass } };
        Window window = Show(button);
        ContentPresenter face = button.GetVisualDescendants().OfType<ContentPresenter>().First();
        Assert.Equal(normal is null ? Colors.Transparent : FindColor(normal), ColorOf(face.Background));
        Assert.Equal(FindColor(text), ColorOf(face.Foreground));

        window.MouseMove(button.Bounds.Center);
        Dispatcher.UIThread.RunJobs();

        Assert.True(button.IsPointerOver);
        Assert.Equal(FindColor(hover), ColorOf(face.Background));
        Assert.Equal(FindColor(text), ColorOf(face.Foreground));

        button.IsEnabled = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(FindColor("TextMuted"), ColorOf(face.Foreground));
    }

    [AvaloniaFact]
    public void PanelAndCaption_FollowTheTheme()
    {
        TextBlock caption = new() { Text = "Free space", Classes = { "caption" } };
        Border panel = new() { Child = caption, Classes = { "panel" } };
        Show(panel);

        Assert.Equal(FindColor("SurfacePanel"), ColorOf(panel.Background));
        Assert.Equal(FindColor("Line"), ColorOf(panel.BorderBrush));
        Assert.Equal(Find<CornerRadius>("ControlRadius"), panel.CornerRadius);
        Assert.Equal(FindColor("TextMuted"), ColorOf(caption.Foreground));
        Assert.Equal(Find<double>("FontSizeCaption"), caption.FontSize);
    }

    public void Dispose()
    {
        foreach (Window window in _windows)
        {
            window.Close();
        }
    }

    private static void AssertContrast(double minimum, string foreground, string background)
    {
        double contrast = ColorMeasurements.Contrast(FindColor(foreground), FindColor(background));
        Assert.True(contrast >= minimum, $"{foreground} on {background} has a contrast of only {contrast:F2}");
    }

    private static Color FindColor(string token) => Find<SolidColorBrush>(token).Color;

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static T Find<T>(string token)
    {
        Assert.True(
            Application.Current!.TryGetResource(token, ThemeVariant.Dark, out object? value),
            $"{token} does not exist");
        return Assert.IsType<T>(value);
    }

    private Window Show(Control content)
    {
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        Window window = new() { Width = 400, Height = 200, Content = content };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }
}
