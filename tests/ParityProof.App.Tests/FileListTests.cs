using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class FileListTests : MainWindowTest
{
    [AvaloniaFact]
    public void Tabs_AnnounceTheActiveOneHoweverItWasChosen()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        AssertActiveTab(app, "All", "Filter All Media Files (Ctrl+1)");

        Point missing = app.BoundsInWindow(app.Find<RadioButton>("Filter Missing")).Center;
        app.Window.MouseDown(missing, MouseButton.Left);
        app.Window.MouseUp(missing, MouseButton.Left);
        app.Settle();
        AssertActiveTab(app, "Missing", "Filter Missing Media Files (Ctrl+3)");

        app.Find<RadioButton>("Filter Verified").Focus(NavigationMethod.Tab);
        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Settle();
        AssertActiveTab(app, "Verified", "Filter Verified Media Files (Ctrl+2)");
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Digit1, "All")]
    [InlineData(PhysicalKey.Digit2, "Verified")]
    [InlineData(PhysicalKey.Digit3, "Missing")]
    [InlineData(PhysicalKey.Digit4, "Partial")]
    [InlineData(PhysicalKey.Digit5, "Corrupt")]
    [InlineData(PhysicalKey.Digit6, "Duplicates")]
    public void CtrlAndANumber_OpensTheTabThatNamesIt(PhysicalKey key, string expectedTab)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.ViewModel.ActiveTab = expectedTab == "All" ? "Missing" : "All";
        app.Settle();

        app.Window.KeyPressQwerty(key, RawInputModifiers.Control);
        app.Settle();

        string name = AutomationProperties.GetName(FileTabs(app).Single(tab => tab.IsChecked == true))!;
        AssertActiveTab(app, expectedTab, name);
        Assert.EndsWith($"(Ctrl+{key.ToString()[^1]})", name);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task ColumnHeaders_AreNotCutOff(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();

        AssertHeadersFit(app);
        Assert.DoesNotContain(
            FindList(app).GetVisualDescendants().OfType<ScrollBar>(),
            bar => bar.Orientation == Avalonia.Layout.Orientation.Horizontal && bar.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task ColumnHeaders_StillFitWithTheSortArrow()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        DataGrid list = FindList(app);

        foreach (DataGridColumn column in list.Columns.Where(column => column.CanUserSort))
        {
            column.Sort(ListSortDirection.Ascending);
            app.Settle();
            AssertHeadersFit(app);
        }
    }

    [AvaloniaFact]
    public async Task UnsafeResult_StartsWithAProblem_WhateverWasSortedOrScrolledBefore()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [.. Enumerable.Repeat(MediaStatus.Verified, 200), MediaStatus.Missing, MediaStatus.Corrupt];
        await app.VerifyAsync();
        Assert.Equal(["IMG_0202.CR3", "IMG_0201.CR3", "IMG_0001.CR3"], ShownFiles(app).Take(3));

        SortByFileName(app);
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3"], ShownFiles(app).Take(3));
        FindList(app).ScrollIntoView(app.ViewModel.FilteredItems[150], null);
        app.Settle();

        await app.VerifyAsync();

        Assert.Equal(["IMG_0202.CR3", "IMG_0201.CR3", "IMG_0001.CR3"], ShownFiles(app).Take(3));
    }

    [AvaloniaTheory]
    [InlineData("tab")]
    [InlineData("search")]
    [InlineData("sort")]
    public async Task UnsafeResult_StartsWithAProblem_WhateverWasChosenDuringTheCheck(string choice)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [.. Enumerable.Repeat(MediaStatus.Verified, 200), MediaStatus.Missing, MediaStatus.Corrupt];
        await app.StartVerifyingAsync();

        switch (choice)
        {
            case "tab":
                app.ViewModel.SetActiveTabCommand.Execute("Verified");
                break;
            case "search":
                app.ViewModel.SearchText = "IMG_0001";
                break;
            case "sort":
                SortByFileName(app);
                break;
        }

        app.Engine.Finish();
        await app.WaitUntilOperationEndsAsync();

        Assert.Equal(["IMG_0202.CR3", "IMG_0201.CR3", "IMG_0001.CR3"], ShownFiles(app).Take(3));
        Assert.Equal(202, app.ViewModel.FilteredItems.Count);
        Assert.Equal(string.Empty, app.ViewModel.SearchText);
        AssertActiveTab(app, "All", "Filter All Media Files (Ctrl+1)");
    }

    [AvaloniaFact]
    public async Task ColumnSort_StaysWhileFilesAreFiltered()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing, MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        SortByFileName(app);

        app.ViewModel.SelectedRange = new ParityMapRange(0, 3);
        app.Settle();

        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3"], ShownFiles(app));
    }

    [AvaloniaFact]
    public async Task NewFilter_ScrollsBackToTheProblems()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [.. Enumerable.Repeat(MediaStatus.Verified, 300), MediaStatus.Missing];
        await app.VerifyAsync();
        FindList(app).ScrollIntoView(app.ViewModel.FilteredItems[250], null);
        app.Settle();
        Assert.DoesNotContain("IMG_0301.CR3", ShownFiles(app));

        app.ViewModel.SelectedRange = new ParityMapRange(100, 201);
        app.Settle();

        Assert.Equal("IMG_0301.CR3", ShownFiles(app).First());
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectedFile_StaysSelectedWhileItIsListed_AndLeavesTheInspectorAlone(bool isInspectorOpen)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [.. Enumerable.Repeat(MediaStatus.Verified, 10)];
        await app.VerifyAsync();
        MediaItemViewModel selected = app.ViewModel.AllItems[3];
        app.ViewModel.SelectedMediaItem = selected;
        app.ViewModel.IsInspectorOpen = isInspectorOpen;
        app.Settle();
        List<string?> changes = [];
        app.ViewModel.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        int readCount = app.MediaDetails.Files.Count;

        app.ViewModel.SelectedRange = new ParityMapRange(2, 5);
        app.Settle();

        Assert.Same(selected, app.ViewModel.SelectedMediaItem);
        Assert.Same(selected, FindList(app).SelectedItem);
        Assert.Equal(isInspectorOpen, app.ViewModel.IsInspectorOpen);
        Assert.DoesNotContain(nameof(MainViewModel.IsInspectorOpen), changes);
        Assert.Equal(readCount, app.MediaDetails.Files.Count);

        app.ViewModel.SelectedRange = new ParityMapRange(5, 5);
        app.Settle();

        Assert.Null(app.ViewModel.SelectedMediaItem);
        Assert.Null(FindList(app).SelectedItem);
        Assert.Null(app.ViewModel.HighlightedFile);
        Assert.False(app.ViewModel.IsInspectorOpen);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task Range_IsNamedAboveTheListAndCanBeCleared(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing, MediaStatus.Verified, MediaStatus.Verified];
        await app.VerifyAsync();
        Assert.False(FindArea(app, "RangeBar").IsVisible);

        app.ViewModel.SelectedRange = new ParityMapRange(1, 2);
        app.Settle();

        TextBlock[] texts = FindArea(app, "RangeBar").GetVisualDescendants().OfType<TextBlock>().ToArray();
        Assert.Equal(
            ["Showing only frames 0002 to 0003", "Clear", "Tab counts are for the whole card."],
            texts.Select(text => text.Text));
        Assert.All(texts, app.AssertFullyVisible);
        Assert.Equal(["IMG_0002.CR3", "IMG_0003.CR3"], ShownFiles(app));

        app.Click("Clear");
        Assert.Equal(["IMG_0002.CR3", "IMG_0001.CR3", "IMG_0003.CR3", "IMG_0004.CR3"], ShownFiles(app));
        Assert.False(FindArea(app, "RangeBar").IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(960, 650)]
    [InlineData(1440, 900)]
    public async Task NothingMatches_SaysWhyAndOffersToClearTheFilter(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        Assert.False(FindArea(app, "NoMatchingFiles").IsVisible);

        app.ViewModel.SelectedRange = new ParityMapRange(0, 2);
        app.ViewModel.ActiveTab = "Missing";
        app.Settle();

        TextBlock[] texts = FindArea(app, "NoMatchingFiles").GetVisualDescendants().OfType<TextBlock>().ToArray();
        Assert.Equal(
            ["No files match this filter.", "Status: Missing. Range: frames 0001 to 0002.", "Clear filter"],
            texts.Select(text => text.Text));
        Assert.All(texts, app.AssertFullyVisible);

        app.Click("Clear filter");
        Assert.Equal(["IMG_0003.CR3", "IMG_0001.CR3", "IMG_0002.CR3"], ShownFiles(app));
        Assert.False(FindArea(app, "NoMatchingFiles").IsVisible);
        AssertActiveTab(app, "All", "Filter All Media Files (Ctrl+1)");
    }

    [AvaloniaTheory]
    [InlineData("Clear", "All")]
    [InlineData("Clear filter", "Missing")]
    public async Task ClearingFromTheKeyboard_ContinuesInTheList(string buttonText, string activeTab)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        app.ViewModel.SelectedRange = new ParityMapRange(0, 2);
        app.ViewModel.ActiveTab = activeTab;
        app.Settle();
        Button button = app.Window.GetVisualDescendants().OfType<Button>()
            .Single(candidate => candidate.Content as string == buttonText && candidate.IsEffectivelyVisible);
        Assert.True(button.Focus(NavigationMethod.Tab));

        app.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        app.Settle();

        Assert.False(button.IsEffectivelyVisible);
        Assert.True(FindList(app).IsKeyboardFocusWithin);
        Assert.Null(app.ViewModel.SelectedMediaItem);
        Assert.False(app.ViewModel.IsInspectorOpen);

        app.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        app.Settle();
        Assert.Equal("IMG_0003.CR3", app.ViewModel.SelectedMediaItem?.FileName);
    }

    [AvaloniaFact]
    public async Task ParityStrip_FiltersTheListWhileDraggingAndMarksTheSelectedFile()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [.. Enumerable.Repeat(MediaStatus.Verified, 10)];
        await app.VerifyAsync();
        ParityStrip strip = new() { DataContext = app.ViewModel };
        strip.Bind(ParityStrip.MapProperty, CompiledBinding.Create((MainViewModel viewModel) => viewModel.CardMap));
        strip.Bind(
            ParityStrip.SelectionProperty,
            CompiledBinding.Create((MainViewModel viewModel) => viewModel.SelectedRange, mode: BindingMode.TwoWay));
        strip.Bind(
            ParityStrip.HighlightedFileProperty,
            CompiledBinding.Create((MainViewModel viewModel) => viewModel.HighlightedFile));
        Window stripWindow = new() { Width = 600, Height = 200, Content = strip };
        stripWindow.Show();

        Point first = FindStripCell(stripWindow, strip, "IMG_0001.CR3");
        Point third = FindStripCell(stripWindow, strip, "IMG_0003.CR3");
        Point last = FindStripCell(stripWindow, strip, "IMG_0010.CR3");
        stripWindow.MouseDown(third, MouseButton.Left);
        app.Settle();
        Assert.Equal(["IMG_0003.CR3"], ShownFiles(app));
        stripWindow.MouseMove(first);
        app.Settle();
        Assert.Equal(["IMG_0001.CR3", "IMG_0002.CR3", "IMG_0003.CR3"], ShownFiles(app));
        stripWindow.MouseMove(last);
        stripWindow.MouseUp(last, MouseButton.Left);
        app.Settle();
        Assert.Equal(8, app.ViewModel.FilteredItems.Count);

        app.ViewModel.SelectedMediaItem = app.ViewModel.AllItems[7];
        Assert.Same(app.ViewModel.CardMap!.Files[7], strip.HighlightedFile);

        app.ViewModel.Setup.SelectedMode = VerificationMode.Deep;
        Assert.Null(strip.Selection);
        Assert.Null(strip.Map);
        stripWindow.Close();
    }

    private static Point FindStripCell(Window window, ParityStrip strip, string file)
    {
        for (int x = 0; x < window.Width; x++)
        {
            Point position = new(x, 45);
            window.MouseMove(position);
            if (ToolTip.GetIsOpen(strip) && (ToolTip.GetTip(strip) as string)?.Contains(file) == true)
            {
                return position;
            }
        }

        throw new InvalidOperationException($"The strip has no cell for {file}");
    }

    private static void SortByFileName(MainWindowHarness app)
    {
        FindList(app).Columns.Single(column => column.Header as string == "File").Sort(ListSortDirection.Ascending);
        app.Settle();
    }

    /// <summary>
    /// The names in the rows that are on the screen, from top to bottom.
    /// </summary>
    private static string[] ShownFiles(MainWindowHarness app) => FindList(app).GetVisualDescendants().OfType<DataGridRow>()
        .Where(row => row.IsEffectivelyVisible)
        .OrderBy(row => row.Bounds.Y)
        .Select(row => ((MediaItemViewModel)row.DataContext!).FileName)
        .ToArray();

    private static Control FindArea(MainWindowHarness app, string name) =>
        app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);

    private static DataGrid FindList(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<DataGrid>().Single(grid => grid.Name == "FileList");

    private static void AssertHeadersFit(MainWindowHarness app)
    {
        TextBlock[] headers = FindList(app).GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Where(header => header.IsEffectivelyVisible)
            .SelectMany(header => header.GetVisualDescendants().OfType<TextBlock>())
            .ToArray();
        Assert.Equal(["Type", "File", "Size", "Status", "Backup 1", "Folder"], headers.Select(text => text.Text));
        Assert.All(headers, text => Assert.True(
            text.TextLayout.Width <= text.Bounds.Width + 0.5,
            $"\"{text.Text}\" needs {text.TextLayout.Width:F1} px and has {text.Bounds.Width:F1}"));
    }

    private static void AssertActiveTab(MainWindowHarness app, string expectedTab, string expectedName)
    {
        Assert.Equal(expectedTab, app.ViewModel.ActiveTab);
        Assert.Equal(
            [expectedName],
            FileTabs(app)
                .Select(ControlAutomationPeer.CreatePeerForElement)
                .Where(peer => Assert.IsAssignableFrom<ISelectionItemProvider>(peer).IsSelected)
                .Select(peer => peer.GetName()));
    }

    private static IEnumerable<RadioButton> FileTabs(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<RadioButton>().Where(button => button.GroupName == "FileTabs");
}
