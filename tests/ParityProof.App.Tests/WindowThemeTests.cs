using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Checks the text that is really shown in the parts of the window that use the theme. Every check switches the open
/// window to dark and then to light.
/// </summary>
public sealed class WindowThemeTests : MainWindowTest
{
    private const double MINIMUM_CONTRAST = 4.5;
    private const double MINIMUM_MARK_CONTRAST = 3;
    private const double MINIMUM_FONT_SIZE = 12;

    private static readonly string[] ThemedAreas = ["HeaderBar", "VerdictArea", "SetupPanel", "FileToolbar", "FileList", "Inspector", "DuplicatesView"];

    private static readonly string[] Fonts = ["FontText", "FontHeading", "FontData"];

    private static readonly string[] Colors =
    [
        "SurfaceWindow", "SurfacePanel", "SurfaceRaised", "TextPrimary", "TextSecondary", "TextMuted",
        "ActionPrimary", "ActionPrimaryText"
    ];

    [AvaloniaTheory]
    [InlineData(null)]
    [InlineData(OverallSafetyStatus.SafeToFormat)]
    [InlineData(OverallSafetyStatus.PartiallyBackedUp)]
    [InlineData(OverallSafetyStatus.NotFullyChecked)]
    [InlineData(OverallSafetyStatus.UnsafeToFormat)]
    [InlineData(OverallSafetyStatus.NoMediaFound)]
    public async Task VerdictNoticeAndTotals_AreReadable(OverallSafetyStatus? status)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        if (status is not null)
        {
            app.Engine.Files = [MediaStatus.Verified];
            app.Engine.SafetyStatus = status;
            await app.VerifyAsync();
        }

        AssertVerdictNoticeAndTotalsAreReadable(app);
    }

    [AvaloniaFact]
    public async Task VerdictNoticeAndTotals_AreReadableAfterTheInputsChanged()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();

        app.ViewModel.Setup.SelectedPreset = FilterPreset.PhotosAndVideos;

        Assert.Equal(SafetyVerdictKind.InputsChanged, app.ViewModel.Verdict.Kind);
        AssertVerdictNoticeAndTotalsAreReadable(app);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 950)]
    public async Task RunningOperation_IsReadable(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        await app.StartVerifyingAsync();
        app.ViewModel.Run.AreDetailsShown = true;
        app.Settle();
        AssertThemedAreasAreReadable(app);

        app.ViewModel.RequestCancelCommand.Execute(null);
        app.Settle();
        AssertThemedAreasAreReadable(app);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 950)]
    public void Inspector_IsReadable(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 1);
        MediaItemViewModel item = InspectorTests.CreateFileWithEveryBackupResult();
        app.ShowInInspector(item);
        AssertAreaIsReadable(app, "Inspector", minimumTexts: 20);

        app.ViewModel.SelectedMediaItem = null;
        app.MediaDetails.KeepReading = true;
        app.ViewModel.SelectedMediaItem = item;
        app.MediaDetails.FinishMetadata(item.FullPath, new ExifMetadataInfo(
            "Canon", "Canon EOS R5", "RF24-70mm F2.8 L IS USM", "2026:01:01 12:00:00", "8192 x 5464", HasExif: true));
        app.Settle();
        Assert.True(app.ViewModel.Inspector.IsLoading);
        AssertAreaIsReadable(app, "Inspector", minimumTexts: 25);
    }

    [AvaloniaFact]
    public async Task DuplicatesView_IsReadableInEveryState()
    {
        MainWindowHarness app = Open(1280, 950, backupCount: 2);
        app.WriteCardPhoto();
        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();
        AssertAreaIsReadable(app, "DuplicatesView", minimumTexts: 3);

        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        Assert.True(app.ViewModel.IsDuplicateAllClear);
        AssertAreaIsReadable(app, "DuplicatesView", minimumTexts: 10);

        app.DuplicateAnalyzer.Result = DuplicatesViewTests.CreateResult();
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        ListBox groups = app.Window.GetVisualDescendants().OfType<ListBox>()
            .Single(list => list.ItemsSource == app.ViewModel.FilteredDuplicateGroups);
        groups.SelectedIndex = 0;
        app.Settle();
        AssertAreaIsReadable(app, "DuplicatesView", minimumTexts: 25);

        app.ViewModel.SearchText = "no such file";
        app.ViewModel.ApplyFilterCommand.Execute(null);
        app.Settle();
        Assert.True(app.ViewModel.AreDuplicateGroupsHiddenByFilter);
        AssertAreaIsReadable(app, "DuplicatesView", minimumTexts: 13);
    }

    [AvaloniaFact]
    public async Task FileFilterTexts_AreReadable()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified];
        await app.VerifyAsync();
        app.ViewModel.SelectedRange = new ParityMapRange(0, 1);
        app.ViewModel.ActiveTab = "Missing";
        app.Settle();

        AssertAreaIsReadable(app, "RangeBar", minimumTexts: 3);
        AssertAreaIsReadable(app, "NoMatchingFiles", minimumTexts: 3);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task BackupsThatAreNotThere_AreReadable(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 3);
        BackupCardTests.ChangeDrive(app, app.ViewModel.Setup.Destinations[1]);
        await app.VerifyAsync();
        Assert.True(app.ViewModel.HasBackupQuestion);
        AssertThemedAreasAreReadable(app);

        app.ViewModel.Setup.Destinations[0].StartRenamingCommand.Execute(null);
        app.ViewModel.Setup.Destinations[2].Availability = BackupAvailability.Checking;
        app.Settle();
        AssertThemedAreasAreReadable(app);
    }

    [AvaloniaFact]
    public void ProblemsInTheSetup_AreReadable()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.ViewModel.Setup.AddDestination(app.CardDir);
        app.ViewModel.Setup.Destinations[1].Problem = "This folder is on the card.";
        app.ViewModel.Setup.CardProblem = "This folder was not found.";
        app.Settle();
        AssertAreaIsReadable(app, "SetupPanel", minimumTexts: 20);
    }

    [AvaloniaTheory]
    [InlineData("Text and Interface Scaling")]
    [InlineData("About ParityProof")]
    [InlineData("Toggle Column Visibility")]
    [InlineData("What each check depth does")]
    public void Flyouts_AreReadable(string buttonName)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        Button button = app.Find<Button>(buttonName);
        Flyout flyout = Assert.IsType<Flyout>(button.Flyout);

        flyout.ShowAt(button);
        app.Settle();

        Control content = Assert.IsAssignableFrom<Control>(flyout.Content);
        ForEachTheme(app, () => Assert.True(AssertReadable(content) > 3));
        flyout.Hide();
    }

    [AvaloniaFact]
    public void SelectedRow_KeepsItsTextAndMarksVisible()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);

        ForEachTheme(app, () =>
        {
            Color row = Find<SolidColorBrush>(app.Window, "Line").Color;
            Assert.All(["TextPrimary", "TextSecondary"], token => AssertContrast(app, token, row, MINIMUM_CONTRAST));
            Assert.All(
                ["StatusVerified", "StatusPartial", "StatusMissing", "StatusCorrupt", "StatusNotChecked"],
                token => AssertContrast(app, token, row, MINIMUM_MARK_CONTRAST));
        });
    }

    // The path and the check marks say what is being checked, so they must stay clear while they cannot be changed.
    [AvaloniaFact]
    public async Task LightTheme_ShowsTheCardAndBackupsWhileACheckRuns()
    {
        MainWindowHarness app = Open(1280, 950, backupCount: 1);
        app.ViewModel.Theme = ThemeChoice.Light;
        await app.StartVerifyingAsync();

        TextBox path = app.Find<TextBox>("Source Media Storage Path");
        Assert.False(path.IsEffectivelyEnabled);
        Border field = path.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "PART_BorderElement");
        TextPresenter text = path.GetVisualDescendants().OfType<TextPresenter>().Single();
        double textContrast = ColorMeasurements.Contrast(
            GetColor(text.GetValue(TextElement.ForegroundProperty)), GetColor(field.Background));
        Assert.True(textContrast >= MINIMUM_CONTRAST, $"The path has a contrast of only {textContrast:F2}");

        CheckBox use = app.Find<CheckBox>("Use Backup 1");
        Assert.True(use.IsChecked);
        Border box = use.GetVisualDescendants().OfType<Border>().Single(border => border.Name == "NormalRectangle");
        Path mark = use.GetVisualDescendants().OfType<Path>().Single(shape => shape.Name == "CheckGlyph");
        double markContrast = ColorMeasurements.Contrast(GetColor(mark.Fill), GetColor(box.Background));
        Assert.True(markContrast >= MINIMUM_MARK_CONTRAST, $"The check mark has a contrast of only {markContrast:F2}");
    }

    [AvaloniaFact]
    public async Task ScreenReaders_GetTheNameAndTheNumberOfEveryTotal()
    {
        MainWindowHarness app = Open(1280, 950, backupCount: 1);
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = DuplicatesViewTests.CreateResult();
        app.ViewModel.ActiveTab = "Duplicates";
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();

        HeaderedContentControl[] totals = app.Window.GetVisualDescendants().OfType<HeaderedContentControl>()
            .Where(control => control.Classes.Contains("total") && control.IsEffectivelyVisible)
            .ToArray();

        Assert.Equal(4, totals.Length);
        Assert.All(totals, total => Assert.Equal(
            [total.Header?.ToString(), total.Content?.ToString()],
            GetAnnouncedTexts(ControlAutomationPeer.CreatePeerForElement(total))));
    }

    private static IEnumerable<string?> GetAnnouncedTexts(AutomationPeer peer) =>
        peer.GetChildren()
            .SelectMany(GetAnnouncedTexts)
            .Concat(peer.IsControlElement() ? [peer.GetName()] : []);

    private static void AssertContrast(MainWindowHarness app, string token, Color background, double minimum)
    {
        double contrast = ColorMeasurements.Contrast(Find<SolidColorBrush>(app.Window, token).Color, background);
        Assert.True(contrast >= minimum, $"{token} has a contrast of only {contrast:F2}");
    }

    private static void AssertVerdictNoticeAndTotalsAreReadable(MainWindowHarness app)
    {
        app.ViewModel.LastExportedReportPath = "/tmp/report.html";
        foreach (NoticeSeverity severity in Enum.GetValues<NoticeSeverity>())
        {
            app.ViewModel.Notice = new Notice(severity, "Something happened", "Open", app.ViewModel.DismissNoticeCommand);
            app.Settle();
            AssertThemedAreasAreReadable(app);
        }
    }

    private static void AssertThemedAreasAreReadable(MainWindowHarness app)
    {
        ForEachTheme(app, () => Assert.True(ThemedAreas.Sum(area => AssertReadable(FindArea(app, area))) > 15));
    }

    internal static void AssertAreaIsReadable(MainWindowHarness app, string area, int minimumTexts)
    {
        ForEachTheme(app, () =>
        {
            int texts = AssertReadable(FindArea(app, area));
            Assert.True(texts >= minimumTexts, $"Only {texts} texts were checked in {area}");
        });
    }

    private static void ForEachTheme(MainWindowHarness app, Action check)
    {
        foreach ((ThemeChoice choice, ThemeVariant variant) in new[]
            { (ThemeChoice.Dark, ThemeVariant.Dark), (ThemeChoice.Light, ThemeVariant.Light) })
        {
            app.ViewModel.Theme = choice;
            app.Settle();
            Assert.Equal(variant, app.Window.ActualThemeVariant);
            check();
        }
    }

    private static Color GetColor(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static Control FindArea(MainWindowHarness app, string name) =>
        app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);

    /// <returns>The number of texts that were checked. Disabled controls are left out, because they may be faint.</returns>
    private static int AssertReadable(Control area)
    {
        FontFamily[] fonts = Fonts.Select(token => Find<FontFamily>(area, token)).ToArray();
        Color[] colors = Colors.Select(token => Find<SolidColorBrush>(area, token).Color).ToArray();
        TextBlock[] texts = area.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.IsEffectivelyVisible && text.IsEffectivelyEnabled && !string.IsNullOrEmpty(text.Text))
            .ToArray();
        Assert.All(texts, text =>
        {
            Color foreground = Assert.IsAssignableFrom<ISolidColorBrush>(text.Foreground).Color;
            Color background = FindBackground(text);
            double contrast = ColorMeasurements.Contrast(foreground, background);
            Assert.True(
                text.GetSelfAndVisualAncestors().All(visual => visual.Opacity == 1),
                $"\"{text.Text}\" is partly transparent, so it is fainter than its color");
            Assert.True(contrast >= MINIMUM_CONTRAST, $"\"{text.Text}\" has a contrast of only {contrast:F2}");
            Assert.True(text.FontSize >= MINIMUM_FONT_SIZE, $"\"{text.Text}\" is only {text.FontSize} px");
            Assert.True(fonts.Contains(text.FontFamily), $"\"{text.Text}\" uses the font {text.FontFamily}");
            Assert.True(colors.Contains(foreground), $"\"{text.Text}\" uses {foreground}, which is not in the theme");
            Assert.True(colors.Contains(background), $"\"{text.Text}\" is on {background}, which is not in the theme");
        });
        return texts.Length;
    }

    private static Color FindBackground(Visual visual) =>
        visual.GetVisualAncestors()
            .Select(ancestor => ancestor switch
            {
                Border border => border.Background,
                Panel panel => panel.Background,
                ContentPresenter presenter => presenter.Background,
                Window window => window.Background,
                _ => null
            })
            .OfType<ISolidColorBrush>()
            .First(brush => brush.Color.A == byte.MaxValue)
            .Color;

    private static T Find<T>(Control area, string token) =>
        Assert.IsType<T>(area.FindResource(area.ActualThemeVariant, token));
}
