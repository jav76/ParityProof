using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The file list in the window while a check runs.
/// </summary>
public sealed class LiveFileListTests : MainWindowTest
{
    private const string SO_FAR = "Problems found so far. The check is not finished. All files are listed at the end.";

    [AvaloniaTheory]
    [InlineData(960, 650, 2)]
    [InlineData(960, 650, 5)]
    [InlineData(1440, 900, 1)]
    public async Task ProblemsSoFar_AreLabeledAndOfferNothingThatNeedsAResult(double width, double height, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing, MediaStatus.Corrupt, MediaStatus.Verified];
        await app.StartVerifyingAsync();
        await ReportAsync(app, 2, 0, 1, 2);

        app.AssertFullyVisible(FindText(app, SO_FAR));
        app.AssertFullyVisible(FindText(app, "Check not finished, results so far:"));
        Assert.Equal(["IMG_0003.CR3", "IMG_0002.CR3"], ShownFiles(app));
        Assert.Equal(
            Enumerable.Range(1, backupCount).Select(number => $"Backup {number}: Corrupt"),
            FindRow(app, "IMG_0003.CR3").GetVisualDescendants().OfType<BackupStatusCell>()
                .SelectMany(cell => cell.GetVisualDescendants().OfType<StatusMark>())
                .Select(AutomationProperties.GetName));
        Assert.DoesNotContain(
            app.Window.GetVisualDescendants().OfType<RadioButton>()
                .Where(tab => tab.Classes.Contains("tab"))
                .SelectMany(tab => tab.GetVisualDescendants().OfType<TextBlock>()),
            text => text.Classes.Contains("figures") && text.IsEffectivelyVisible);
        Assert.False(app.Find<Button>("Export report").IsEffectivelyVisible);
        Assert.DoesNotContain(
            app.Window.GetVisualDescendants().OfType<Button>(),
            button => button.IsEffectivelyVisible && AutomationProperties.GetName(button)?.StartsWith("Copy ") == true);
        Assert.DoesNotContain(
            app.Window.GetVisualDescendants().OfType<Button>(),
            button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled && button.Classes.Contains("primary"));

        app.ViewModel.ActiveTab = "Verified";
        app.Settle();
        app.AssertFullyVisible(FindText(app, SO_FAR));
        app.AssertFullyVisible(FindText(app, "Status: Verified. Until the check ends, only problems are listed."));

        app.Engine.Finish();
        await app.WaitUntilOperationEndsAsync();
        Assert.False(IsTextShown(app, SO_FAR));
        Assert.False(IsTextShown(app, "Check not finished, results so far:"));
        Assert.Equal(["IMG_0003.CR3", "IMG_0002.CR3", "IMG_0001.CR3", "IMG_0004.CR3"], ShownFiles(app));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewProblems_LeaveTheScrollPositionTheSelectionAndTheSortOrder(bool isSorted)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 300).ToArray();
        await app.StartVerifyingAsync();
        await ReportAsync(app, 100, Enumerable.Range(100, 100).ToArray());
        FileTable list = FindList(app);
        if (isSorted)
        {
            list.Columns.Single(column => column.Header as string == "File").Sort();
        }

        MediaItemViewModel selected = app.ViewModel.FilteredItems[50];
        app.ViewModel.SelectedMediaItem = selected;
        list.ScrollIntoView(app.ViewModel.FilteredItems[60], null);
        app.Settle();
        string[] before = ShownFiles(app);
        Assert.Contains("IMG_0151.CR3", before);
        Assert.DoesNotContain("IMG_0101.CR3", before);

        await ReportAsync(app, 200, Enumerable.Range(200, 100).ToArray());

        Assert.Equal(before, ShownFiles(app));
        Assert.Same(selected, list.SelectedItem);
        Assert.Same(selected, app.ViewModel.SelectedMediaItem);

        await ReportAsync(app, 300, Enumerable.Range(0, 100).ToArray());
        list.ScrollIntoView(list.CollectionView!.Cast<object>().First(), null);
        app.Settle();
        Assert.Equal(isSorted ? "IMG_0001.CR3" : "IMG_0101.CR3", ShownFiles(app)[0]);
        Assert.Same(selected, list.SelectedItem);

        app.Engine.Finish();
        await app.WaitUntilOperationEndsAsync();
        Assert.Equal("IMG_0001.CR3", ShownFiles(app)[0]);
        Assert.Empty(list.CollectionView!.SortDescriptions);
        Assert.Equal("IMG_0151.CR3", (list.SelectedItem as MediaItemViewModel)?.FileName);
    }

    [AvaloniaFact]
    public async Task ACancelledCheck_LeavesNoRowsAndNoStrip()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Missing, MediaStatus.Verified];
        await app.StartVerifyingAsync();
        await ReportAsync(app, 1, 0, 1);

        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await app.WaitUntilOperationEndsAsync();

        Assert.False(FindList(app).IsEffectivelyVisible);
        Assert.False(IsTextShown(app, SO_FAR));
        Assert.False(IsTextShown(app, "Check not finished, results so far:"));
        Assert.Equal(
            [new ParityStripProgress("Backup 1"), new ParityStripProgress("Backup 2")],
            app.Find<ParityStrip>("Card by backup").Progress!);
    }

    [AvaloniaFact]
    public async Task ACheckAfterACopy_StartsWithoutRowsAndSaysThatProblemsWillBeListed()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);

        Task copy = await app.StartCopyingAsync();
        while (app.ViewModel.StripProgress is not { Count: > 0 } || app.ViewModel.AllItems.Count > 0)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        while (app.ViewModel.Run.Drives.Count == 0)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
        Assert.False(copy.IsCompleted);
        Assert.False(FindList(app).IsEffectivelyVisible);
        app.AssertFullyVisible(FindText(
            app,
            "Problems are listed here as soon as they are found. All files are listed after the check."));
    }

    [AvaloniaFact]
    public async Task TheFilesOfAFinishedCheck_AreNeverMixedWithLiveOnes()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();

        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Running));

        Assert.Equal(["IMG_0002.CR3", "IMG_0001.CR3"], ShownFiles(app));
        Assert.False(app.ViewModel.IsFileListLive);
    }

    // The list goes away, and the keyboard focus must not go with it.
    [AvaloniaFact]
    public async Task InputsThatChangeDuringTheCheck_MoveTheFocusFromTheListToTheOperation()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Missing, MediaStatus.Verified];
        await app.StartVerifyingAsync();
        await ReportAsync(app, 1, 0);
        FindList(app).Focus(NavigationMethod.Tab);
        Assert.True(FindList(app).IsKeyboardFocusWithin);

        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();

        Assert.False(FindList(app).IsEffectivelyVisible);
        Assert.Same(app.Find<Button>("Pause or Resume"), app.Window.FocusManager!.GetFocusedElement());
    }

    // The next key would otherwise press the button that starts a new check, and take the result away.
    [AvaloniaTheory]
    [InlineData("list")]
    [InlineData("Search Media Files")]
    [InlineData("Toggle Column Visibility")]
    [InlineData("Close Inspector")]
    public async Task TheEndOfTheCheck_LeavesTheFocusWhereItWas(string focused)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Missing, MediaStatus.Verified];
        await app.StartVerifyingAsync();
        await ReportAsync(app, 1, 0);
        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        app.Settle();
        Control control = focused == "list" ? FindList(app) : app.Find<Control>(focused);
        control.Focus(NavigationMethod.Tab);
        object? before = app.Window.FocusManager!.GetFocusedElement();
        Assert.NotNull(before);
        Assert.True(control.IsKeyboardFocusWithin);
        List<object?> focusedLater = [];
        app.Window.AddHandler(InputElement.GotFocusEvent, (_, e) => focusedLater.Add(e.Source), handledEventsToo: true);

        app.Engine.Finish();
        await app.WaitUntilOperationEndsAsync();

        Assert.Same(before, app.Window.FocusManager!.GetFocusedElement());
        Assert.Empty(focusedLater);
        Assert.True(app.ViewModel.IsInspectorOpen);
        Assert.Equal("IMG_0001.CR3", app.ViewModel.Inspector.Item?.FileName);
        Assert.Same(app.ViewModel.SelectedMediaItem, app.ViewModel.Inspector.Item);

        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Settle();
        Assert.False(app.ViewModel.IsOperationActive);
        Assert.NotNull(app.ViewModel.LastVerificationSummary);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFilterThatFindsFilesAgain_MovesTheFocusFromItsMessageToTheList(bool isAtTheEnd)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Missing, MediaStatus.Corrupt];
        await app.StartVerifyingAsync();
        await ReportAsync(app, 1, 0);
        app.ViewModel.ActiveTab = "Corrupt";
        app.Settle();
        Button clear = app.Window.GetVisualDescendants().OfType<Button>()
            .Single(button => button.Content as string == "Clear filter" && button.IsEffectivelyVisible);
        clear.Focus(NavigationMethod.Tab);
        Assert.True(clear.IsKeyboardFocusWithin);

        if (isAtTheEnd)
        {
            app.Engine.Finish();
            await app.WaitUntilOperationEndsAsync();
        }
        else
        {
            await ReportAsync(app, 2, 1);
        }

        Assert.False(clear.IsEffectivelyVisible);
        Assert.True(FindList(app).IsKeyboardFocusWithin);
    }

    private static async Task ReportAsync(MainWindowHarness app, int problemCount, params int[] fileIndexes)
    {
        app.Engine.ReportFinishedFiles(fileIndexes);
        while (app.ViewModel.AllItems.Count < problemCount)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
    }

    private static FileTable FindList(MainWindowHarness app) => app.Window.GetVisualDescendants().OfType<FileTable>().Single();

    private static string[] ShownFiles(MainWindowHarness app) => ShownRows(app)
        .Select(row => ((MediaItemViewModel)row.DataContext!).FileName)
        .ToArray();

    private static DataGridRow FindRow(MainWindowHarness app, string fileName) =>
        ShownRows(app).Single(row => ((MediaItemViewModel)row.DataContext!).FileName == fileName);

    private static IEnumerable<DataGridRow> ShownRows(MainWindowHarness app) =>
        FindList(app).GetVisualDescendants().OfType<DataGridRow>()
            .Where(row => row.IsEffectivelyVisible)
            .OrderBy(row => app.BoundsInWindow(row).Top);

    private static bool IsTextShown(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == text && block.IsEffectivelyVisible);

    private static TextBlock FindText(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == text && block.IsEffectivelyVisible);
}
