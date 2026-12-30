using System.ComponentModel;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.Core.Enums;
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

    private static DataGrid FindList(MainWindowHarness app) =>
        app.Window.GetVisualDescendants().OfType<DataGrid>().Single(grid => grid.Name == "FileList");

    private static void AssertHeadersFit(MainWindowHarness app)
    {
        TextBlock[] headers = FindList(app).GetVisualDescendants().OfType<DataGridColumnHeader>()
            .Where(header => header.IsEffectivelyVisible)
            .SelectMany(header => header.GetVisualDescendants().OfType<TextBlock>())
            .ToArray();
        Assert.Equal(["Type", "File", "Format", "Size", "Status", "Destinations", "Relative Path"], headers.Select(text => text.Text));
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
