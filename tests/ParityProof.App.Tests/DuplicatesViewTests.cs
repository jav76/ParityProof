using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class DuplicatesViewTests : MainWindowTest
{
    private const string ALL = "All groups";
    private const string SAME_DRIVE = "Same-drive waste only";
    private const string MULTI_DRIVE = "Multi-drive redundancy only";

    [AvaloniaFact]
    public async Task GroupFilters_ShowWhichOneIsActive()
    {
        MainWindowHarness app = await ScanAsync(1280, 950);
        Assert.Equal([ALL], CheckedFilters(app));
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3"], ShownGroups(app));

        Click(app, FindFilter(app, SAME_DRIVE));
        Assert.Equal([SAME_DRIVE], CheckedFilters(app));
        Assert.Equal(["IMG_0001.CR3", "IMG_0003.CR3"], ShownGroups(app));

        Click(app, FindFilter(app, MULTI_DRIVE));
        Assert.Equal([MULTI_DRIVE], CheckedFilters(app));
        Assert.Equal(["IMG_0002.CR3"], ShownGroups(app));

        app.ViewModel.ClearDuplicateFiltersCommand.Execute(null);
        app.Settle();
        Assert.Equal([ALL], CheckedFilters(app));
    }

    [AvaloniaFact]
    public async Task SmallestWindow_CutsOffNoNumberNameOrFilter()
    {
        MainWindowHarness app = await ScanAsync(960, 650);
        Control view = app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == "DuplicatesView");
        Control[] controls = view.GetVisualDescendants().OfType<Control>()
            .Where(control => control is RadioButton || (control is TextBlock && control.FindAncestorOfType<HeaderedContentControl>() is not null))
            .ToArray();

        Assert.Equal(3 + (4 * 2), controls.Length);
        Assert.All(controls, app.AssertFullyVisible);
        Assert.All(controls.OfType<TextBlock>(), text => Assert.True(
            text.TextLayout.Width <= text.Bounds.Width + 0.5,
            $"\"{text.Text}\" needs {text.TextLayout.Width:F1} px and has {text.Bounds.Width:F1}"));
    }

    [AvaloniaFact]
    public async Task Scan_CanBeStartedAndRepeatedHere()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = CreateResult();
        app.ViewModel.ActiveTab = "Duplicates";
        app.Settle();
        Assert.False(app.Find<Button>("Scan for duplicates again").IsEffectivelyVisible);

        app.Click("Scan for duplicates");
        await app.WaitUntilOperationEndsAsync();
        Assert.Contains("IMG_0001.CR3", ShownGroups(app));
        app.AssertFullyVisible(app.Find<Button>("Scan for duplicates again"));

        app.DuplicateAnalyzer.Result = DuplicateAnalysisResult.Empty;
        app.Click("Scan again");
        await app.WaitUntilOperationEndsAsync();
        Assert.True(app.ViewModel.IsDuplicateAllClear);
        app.AssertFullyVisible(app.Find<Button>("Scan for duplicates again"));
    }

    // The list creates only the groups that are in sight, so Tab must not leave it at the last one of them.
    [AvaloniaFact]
    public async Task Tab_ReachesTheButtonsOfEveryGroup()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = new(
            Enumerable.Range(1, 20).Select(number => CreateGroup(number, isSameDrive: false, isMultiDrive: true)).ToArray(), 0, 0, 20);
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        app.Find<Button>("Scan for duplicates again").Focus(NavigationMethod.Tab);

        List<string> reached = [];
        for (int i = 0; i < 100; i++)
        {
            app.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            if (app.Window.FocusManager.GetFocusedElement() is Button { DataContext: DuplicateFileItemViewModel file } button)
            {
                app.AssertFullyVisible(button);
                reached.Add(file.FullPath);
            }
        }

        Assert.Equal(40, reached.Distinct().Count());
        Assert.Equal("/media/NAS photos/DCIM/IMG_0020.CR3", reached[39]);
    }

    internal static DuplicateAnalysisResult CreateResult()
    {
        DuplicateGroup[] groups =
        [
            CreateGroup(1, isSameDrive: true, isMultiDrive: false),
            CreateGroup(2, isSameDrive: false, isMultiDrive: true),
            CreateGroup(3, isSameDrive: true, isMultiDrive: true)
        ];
        return new DuplicateAnalysisResult(groups, 2, groups.Sum(group => group.ReclaimableBytes), 2);
    }

    private static DuplicateGroup CreateGroup(int number, bool isSameDrive, bool isMultiDrive)
    {
        const long FILE_LENGTH = 47_000_000;
        string name = $"IMG_{number:0000}.CR3";
        List<DuplicateFileItem> files = [CreateFile("Samsung T7", $"DCIM/{name}", isPrimary: true, isSameDrive)];
        if (isSameDrive)
        {
            files.Add(CreateFile("Samsung T7", $"Old imports/2025/Wedding/DCIM/100EOSR5/{name}", isPrimary: false, isSameDrive));
        }

        if (isMultiDrive)
        {
            files.Add(CreateFile("NAS photos", $"DCIM/{name}", isPrimary: true, isSameDrive: false));
        }

        return new DuplicateGroup(name, FILE_LENGTH, isSameDrive ? FILE_LENGTH : 0, isSameDrive, isMultiDrive, files);

        static DuplicateFileItem CreateFile(string drive, string relativePath, bool isPrimary, bool isSameDrive) => new(
            new MediaFile(relativePath, $"/media/{drive}/{relativePath}", FILE_LENGTH, DateTime.UnixEpoch, MediaCategory.PhotoRaw),
            drive,
            drive,
            isPrimary,
            relativePath,
            isSameDrive);
    }

    private async Task<MainWindowHarness> ScanAsync(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.WriteCardPhoto();
        app.DuplicateAnalyzer.Result = CreateResult();
        await app.ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        app.Settle();
        return app;
    }

    private static RadioButton FindFilter(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<RadioButton>().Single(button => button.Content as string == text);

    private static string[] CheckedFilters(MainWindowHarness app) =>
        new[] { ALL, SAME_DRIVE, MULTI_DRIVE }.Where(text => FindFilter(app, text).IsChecked == true).ToArray();

    private static string[] ShownGroups(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<ListBoxItem>()
            .Where(item => item.IsEffectivelyVisible && item.DataContext is DuplicateGroupViewModel)
            .OrderBy(item => app.BoundsInWindow(item).Top)
            .Select(item => ((DuplicateGroupViewModel)item.DataContext!).FileName)
            .ToArray();

    private static void Click(MainWindowHarness app, Control control)
    {
        Point center = app.BoundsInWindow(control).Center;
        app.Window.MouseDown(center, MouseButton.Left);
        app.Window.MouseUp(center, MouseButton.Left);
        app.Settle();
    }
}
