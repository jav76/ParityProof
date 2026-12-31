using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The text fonts would draw two hyphens as one long dash. Then a name is shown wrong, and a command that is typed from
/// the screen does not work.
/// </summary>
public sealed class DrawnTextTests : MainWindowTest
{
    [AvaloniaFact]
    public async Task ResultsAndSetup_ShowEveryCharacterOfAName()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);
        app.ViewModel.Setup.SourcePath = app.CreateDirectory("CARD--1");
        app.ViewModel.Setup.AddDestination(app.CreateDirectory("A--B"));
        app.WaitForBackups();
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.PathAndLength = _ => ("DCIM/P--Q/IMG--0001.JPG", 1000);
        await app.VerifyAsync();
        app.ViewModel.SelectedMediaItem = app.ViewModel.AllItems.Single();
        app.ViewModel.Notice = new Notice(NoticeSeverity.Info, "Exported to /home/user/C--D.html");
        app.Settle();

        AssertShown(app, "SetupPanel", "CARD--1", "A--B");
        AssertShown(app, "Results", "Checked 1 backup: A--B", "C--D.html", "DCIM/P--Q", "IMG--0001.JPG");
        AssertShown(app, "Strip", "A--B");
        AssertShown(app, "Inspector", "A--B", "IMG--0001.JPG");
    }

    [AvaloniaFact]
    public async Task RunningCheck_ShowsEveryCharacterOfAName()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);
        app.ViewModel.Setup.AddDestination(app.CreateDirectory("A--B"));
        app.WaitForBackups();
        app.ViewModel.Run.AreDetailsShown = true;
        await app.StartVerifyingAsync();
        app.ViewModel.Run.Display = app.ViewModel.Run.Display with { Status = "A--B is the slowest drive." };
        app.Settle();

        AssertShown(app, "RunStatus", "A--B is the slowest drive.");
        AssertShown(app, "DriveList", "A--B");
        AssertShown(app, "Strip", "A--B");
        AssertShown(app, "Results", "Checking 412 of 1,169 files");
    }

    [AvaloniaFact]
    public async Task Duplicates_ShowEveryCharacterOfAPath()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.WriteCardPhoto();
        MediaFile photo = new("P--Q/IMG--0001.JPG", "/media/A--B/P--Q/IMG--0001.JPG", 1000, DateTime.UnixEpoch, MediaCategory.PhotoStandard);
        DuplicateFileItem copy = new(photo, "A--B", "A--B", IsPrimary: false, photo.RelativePath);
        app.DuplicateAnalyzer.Result = new([new("IMG--0001.JPG", 1000, 1000, true, false, [copy])], 1, 1000, 0);
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();

        AssertShown(app, "DuplicatesView", "A--B", "IMG--0001.JPG", "/media/A--B/P--Q/");
    }

    [AvaloniaFact]
    public void FlatpakCommand_IsShownAsItMustBeTyped()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Flatpak has a document portal.");
        MainWindowHarness app = Open(960, 650, backupCount: 1);

        app.ViewModel.Setup.AddDestination("/run/user/1000/doc/1a2b3c4d/Photos");
        app.Settle();

        AssertShown(app, "SetupPanel", "override --user ", "--");
    }

    private static void AssertShown(MainWindowHarness app, string area, params string[] texts)
    {
        Control root = app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == area);
        List<GlyphRun> runs = [];
        foreach (Control control in root.GetSelfAndVisualDescendants().OfType<Control>().Where(item => item.IsEffectivelyVisible))
        {
            DrawingGroup drawing = new();
            using (DrawingContext context = drawing.Open())
            {
                control.Render(context);
            }

            AddGlyphRuns(drawing, runs);
        }

        string[] drawn = runs.Select(run => run.Characters.ToString()).ToArray();
        Assert.NotEmpty(drawn);
        Assert.All(texts, text => Assert.Contains(drawn, line => line.Contains(text)));
        Assert.All(runs, run => Assert.True(
            run.GlyphInfos.Count == run.Characters.Length,
            $"\"{run.Characters}\" has {run.Characters.Length} characters and {run.GlyphInfos.Count} glyphs"));
    }

    private static void AddGlyphRuns(DrawingGroup group, List<GlyphRun> runs)
    {
        foreach (Drawing drawing in group.Children)
        {
            if (drawing is DrawingGroup inner)
            {
                AddGlyphRuns(inner, runs);
            }
            else if (drawing is GlyphRunDrawing { GlyphRun: { } run })
            {
                runs.Add(run);
            }
        }
    }
}
