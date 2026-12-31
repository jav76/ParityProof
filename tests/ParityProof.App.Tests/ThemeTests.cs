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
    public void EveryColor_HasALightValueOfItsOwn()
    {
        string[] tokens = GetColorTokens(ThemeVariant.Dark);
        Assert.Contains("StatusVerified", tokens);

        Assert.Empty(tokens.Except(GetColorTokens(ThemeVariant.Light)));
        Assert.All(tokens, token => Assert.NotEqual(FindColor(token, ThemeVariant.Dark), FindColor(token, ThemeVariant.Light)));
    }

    // The other tests cannot notice when two statuses have each other's color.
    [AvaloniaTheory]
    [InlineData("StatusVerified", "#ff3d9a74", "#ff0a6852")]
    [InlineData("StatusPartial", "#ffd6a32a", "#ff977300")]
    [InlineData("StatusMissing", "#ffe4572e", "#ffab1116")]
    [InlineData("StatusCorrupt", "#ffb07be8", "#ff7f50c8")]
    [InlineData("StatusNotChecked", "#ffc8c8c4", "#ff2a2a28")]
    public void StatusColors_KeepTheirMeaning(string status, string dark, string light)
    {
        Assert.Equal(dark, FindColor(status, ThemeVariant.Dark).ToString());
        Assert.Equal(light, FindColor(status, ThemeVariant.Light).ToString());
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void StatusColors_CanBeToldApartAlsoWithColorBlindness(string theme)
    {
        ThemeVariant variant = GetVariant(theme);
        for (int i = 0; i < Statuses.Length; i++)
        {
            for (int j = i + 1; j < Statuses.Length; j++)
            {
                Color first = FindColor(Statuses[i], variant);
                Color second = FindColor(Statuses[j], variant);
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

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void StockControls_UseTheThemeColors(string theme)
    {
        ThemeVariant variant = GetVariant(theme);
        Assert.Equal(FindColor("SurfaceWindow", variant), Find<Color>("SystemRegionColor", variant));
        Assert.Equal(FindColor("SurfaceRaised", variant), Find<Color>("SystemChromeMediumLowColor", variant));
        Assert.Equal(FindColor("TextPrimary", variant), Find<Color>("SystemBaseHighColor", variant));
        Assert.Equal(FindColor("StatusMissing", variant), Find<Color>("SystemErrorTextColor", variant));
        Color accent = Find<Color>("SystemAccentColor", variant);
        Assert.Equal(FindColor("ControlAccent", variant), accent);
        Assert.True(ColorMeasurements.Contrast(accent, Colors.White) >= MINIMUM_TEXT_CONTRAST);
        Assert.All(Surfaces, surface =>
            Assert.True(ColorMeasurements.Contrast(accent, FindColor(surface, variant)) >= MINIMUM_MARK_CONTRAST));
    }

    [AvaloniaTheory]
    [InlineData("TextPrimary", "TextControlSelectionHighlightColor")]
    [InlineData("TextControlForegroundDisabled", "TextControlBackgroundDisabled")]
    [InlineData("ComboBoxForegroundDisabled", "ComboBoxBackgroundDisabled")]
    [InlineData("CheckBoxForegroundCheckedDisabled", "SurfacePanel")]
    [InlineData("CheckBoxForegroundUncheckedDisabled", "SurfacePanel")]
    public void StockControls_StayReadableOnLightSurfaces(string text, string background)
    {
        AssertContrast(MINIMUM_TEXT_CONTRAST, text, background, ThemeVariant.Light);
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
    [InlineData("Dark", "primary", "ActionPrimary", "ActionPrimaryHover", "ActionPrimaryText")]
    [InlineData("Dark", "secondary", null, "SurfaceRaised", "TextPrimary")]
    [InlineData("Dark", "quiet", null, "SurfaceRaised", "TextPrimary")]
    [InlineData("Light", "primary", "ActionPrimary", "ActionPrimaryHover", "ActionPrimaryText")]
    [InlineData("Light", "secondary", null, "SurfaceRaised", "TextPrimary")]
    [InlineData("Light", "quiet", null, "SurfaceRaised", "TextPrimary")]
    public void Buttons_FollowTheThemeAlsoUnderThePointer(
        string theme,
        string buttonClass,
        string? normal,
        string hover,
        string text)
    {
        ThemeVariant variant = GetVariant(theme);
        Button button = new() { Content = "Verify", Classes = { buttonClass } };
        Window window = Show(button, variant);
        ContentPresenter face = button.GetVisualDescendants().OfType<ContentPresenter>().First();
        Assert.Equal(normal is null ? Colors.Transparent : FindColor(normal, variant), ColorOf(face.Background));
        Assert.Equal(FindColor(text, variant), ColorOf(face.Foreground));

        window.MouseMove(button.Bounds.Center);
        Dispatcher.UIThread.RunJobs();

        Assert.True(button.IsPointerOver);
        Assert.Equal(FindColor(hover, variant), ColorOf(face.Background));
        Assert.Equal(FindColor(text, variant), ColorOf(face.Foreground));

        button.IsEnabled = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(FindColor("TextMuted", variant), ColorOf(face.Foreground));
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void PanelAndCaption_FollowTheTheme(string theme)
    {
        ThemeVariant variant = GetVariant(theme);
        TextBlock caption = new() { Text = "Free space", Classes = { "caption" } };
        Border panel = new() { Child = caption, Classes = { "panel" } };
        Show(panel, variant);

        Assert.Equal(FindColor("SurfacePanel", variant), ColorOf(panel.Background));
        Assert.Equal(FindColor("Line", variant), ColorOf(panel.BorderBrush));
        Assert.Equal(Find<CornerRadius>("ControlRadius"), panel.CornerRadius);
        Assert.Equal(FindColor("TextMuted", variant), ColorOf(caption.Foreground));
        Assert.Equal(Find<double>("FontSizeCaption"), caption.FontSize);
    }

    public void Dispose()
    {
        foreach (Window window in _windows)
        {
            window.Close();
        }
    }

    private static ThemeVariant GetVariant(string theme) => theme == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;

    private static void AssertContrast(double minimum, string foreground, string background)
    {
        AssertContrast(minimum, foreground, background, ThemeVariant.Dark);
        AssertContrast(minimum, foreground, background, ThemeVariant.Light);
    }

    private static void AssertContrast(double minimum, string foreground, string background, ThemeVariant variant)
    {
        double contrast = ColorMeasurements.Contrast(FindColor(foreground, variant), FindColor(background, variant));
        Assert.True(contrast >= minimum, $"{variant}: {foreground} on {background} has a contrast of only {contrast:F2}");
    }

    private static string[] GetColorTokens(ThemeVariant variant) =>
        Assert.IsAssignableFrom<IResourceDictionary>(Application.Current!.Resources.ThemeDictionaries[variant])
            .Keys.Cast<string>().ToArray();

    private static Color FindColor(string token, ThemeVariant variant) =>
        Assert.IsAssignableFrom<ISolidColorBrush>(Find<object>(token, variant)).Color;

    private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static T Find<T>(string token) => Find<T>(token, ThemeVariant.Default);

    private static T Find<T>(string token, ThemeVariant variant)
    {
        Assert.True(Application.Current!.TryGetResource(token, variant, out object? value), $"{token} does not exist");
        return Assert.IsAssignableFrom<T>(value);
    }

    private Window Show(Control content, ThemeVariant? variant = null)
    {
        content.HorizontalAlignment = HorizontalAlignment.Left;
        content.VerticalAlignment = VerticalAlignment.Top;
        Window window = new() { Width = 400, Height = 200, Content = content, RequestedThemeVariant = variant };
        _windows.Add(window);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }
}
