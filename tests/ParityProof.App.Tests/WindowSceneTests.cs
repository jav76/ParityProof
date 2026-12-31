using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Every state of the main window at every supported size and text size.
/// </summary>
public sealed class WindowSceneTests : MainWindowTest
{
    public static TheoryData<string> SceneNames => new(WindowScenes.All.Select(scene => scene.Name));

    // One window for all sizes of a state, because opening one takes much longer than resizing it.
    [AvaloniaTheory]
    [MemberData(nameof(SceneNames))]
    public async Task EveryState_KeepsTheRulesAtEverySize(string sceneName)
    {
        WindowScene scene = WindowScenes.All.Single(candidate => candidate.Name == sceneName);
        WindowPictures? pictures = WindowPictures.FromEnvironment();
        MainWindowHarness app = Open(
            WindowView.All[0].Width,
            WindowView.All[0].Height,
            backupCount: 0,
            pictures is null ? null : WindowPictures.FindFolderForSampleFiles());
        await WindowScenes.ShowAsync(app, scene);
        WindowChecks checks = new(app, scene);
        List<string> faults = [];
        foreach (WindowView view in WindowView.All)
        {
            Resize(app, view);
            checks.ScrollToTop();
            pictures?.Save(app, scene, view);

            Assert.Equal(scene.Headline, FindHeadline(app));
            faults.AddRange(new[]
                {
                    checks.FindActionsOutOfSight(view),
                    checks.FindTooFewFiles(view),
                    checks.FindCutOffTexts(),
                    checks.FindKeyboardFaults(),
                    checks.FindFalseSuccesses(),
                    checks.FindWrongResults()
                }
                .SelectMany(found => found)
                .Select(fault => $"{view.Description}: {fault}"));
        }

        Assert.True(faults.Count == 0, string.Join('\n', faults));
    }

    [AvaloniaFact]
    public async Task Pictures_ShowTheWindowAndAreAllOnThePage()
    {
        MainWindowHarness app = Open(1920, 1080, backupCount: 0);
        string folder = app.CreateDirectory("Pictures");
        WindowPictures pictures = new(folder, userFolder: Path.Combine(folder, "nobody"));
        WindowScene scene = WindowScenes.All.Single(candidate => candidate.Name == "unsafe");
        await WindowScenes.ShowAsync(app, scene);

        foreach (WindowView view in new WindowView[] { new(960, 650, 100), new(1440, 900, 100, ThemeChoice.Light) })
        {
            Resize(app, view);
            pictures.Save(app, scene, view);
        }

        Assert.Equal(
            ["index.html", "unsafe-1440x900-100-light.png", "unsafe-960x650-100.png"],
            Directory.GetFiles(folder).Select(Path.GetFileName).Order());
        AssertPicture("unsafe-960x650-100.png", 960, 650);
        AssertPicture("unsafe-1440x900-100-light.png", 1440, 900);

        string page = File.ReadAllText(Path.Combine(folder, "index.html"));
        string[] shown = Regex.Matches(page, "<img src=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(WindowScenes.All.Count * WindowView.All.Count, shown.Distinct().Count());
        Assert.Contains("unsafe-960x650-100.png", shown);
        Assert.Contains("unsafe-1440x900-100-light.png", shown);

        // A window that is not drawn gives a picture with one color, which is tiny as a file.
        void AssertPicture(string name, int width, int height)
        {
            string path = Path.Combine(folder, name);
            using Bitmap picture = new(path);
            Assert.Equal((width, height), (picture.PixelSize.Width, picture.PixelSize.Height));
            Assert.InRange(new FileInfo(path).Length, 20_000, 2_000_000);
        }
    }

    [AvaloniaFact]
    public async Task APictureWithAPathInTheUserFolder_IsNotSaved()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 0);
        string folder = app.CreateDirectory("Pictures");
        WindowPictures pictures = new(folder, userFolder: Path.GetDirectoryName(app.CardDir)!);
        WindowScene scene = WindowScenes.All.Single(candidate => candidate.Name == "unsafe");
        await WindowScenes.ShowAsync(app, scene);

        Assert.Throws<InvalidOperationException>(() => pictures.Save(app, scene, new WindowView(1440, 900, 100)));
        Assert.Empty(Directory.GetFiles(folder));
    }

    private static void Resize(MainWindowHarness app, WindowView view)
    {
        app.Window.Width = view.Width;
        app.Window.Height = view.Height;
        app.ViewModel.SetTextScaleCommand.Execute(view.TextScale);
        app.ViewModel.Theme = view.Theme;
        app.Settle();
    }

    private static string? FindHeadline(MainWindowHarness app) => app.Window.GetVisualDescendants().OfType<TextBlock>()
        .Single(text => text.Classes.Contains("verdict") && text.IsEffectivelyVisible)
        .Text;
}
