using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class PanelSplitterTests : MainWindowTest
{
    private const string SETUP = "Width of the setup";
    private const string INSPECTOR = "Width of the inspector";

    [AvaloniaFact]
    public void ArrowKeys_ResizeBothPanels()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);

        app.Find<PanelSplitter>(SETUP).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight, times: 2);
        Assert.Equal((320, 320), (app.ViewModel.SidebarWidth, WidthOf(app, "SetupColumn")));
        Press(app, PhysicalKey.ArrowLeft, times: 3);
        Assert.Equal((290, 290), (app.ViewModel.SidebarWidth, WidthOf(app, "SetupColumn")));

        app.Find<PanelSplitter>(INSPECTOR).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowLeft, times: 2);
        Assert.Equal((380, 380), (app.ViewModel.InspectorWidth, WidthOf(app, "Inspector")));
        Press(app, PhysicalKey.ArrowRight, times: 3);
        Assert.Equal((350, 350), (app.ViewModel.InspectorWidth, WidthOf(app, "Inspector")));

        Press(app, PhysicalKey.ArrowUp);
        Press(app, PhysicalKey.ArrowDown);
        Assert.Equal((290, 350), (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
    }

    // The same limits as for dragging.
    [AvaloniaTheory]
    [InlineData(960, 360, 280)]
    [InlineData(1440, 500, 540)]
    [InlineData(1700, 500, 600)]
    public void ArrowKeys_LeaveRoomForTheFileList(double windowWidth, double largestSetup, double largestInspector)
    {
        MainWindowHarness app = OpenWithInspector(windowWidth, 900);

        app.Find<PanelSplitter>(SETUP).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight, times: 40);
        app.Find<PanelSplitter>(INSPECTOR).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowLeft, times: 40);
        Assert.Equal((largestSetup, largestInspector), (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
        Assert.Equal((largestSetup, largestInspector), (WidthOf(app, "SetupColumn"), WidthOf(app, "Inspector")));

        app.Find<PanelSplitter>(SETUP).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowLeft, times: 40);
        app.Find<PanelSplitter>(INSPECTOR).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight, times: 40);
        Assert.Equal((240, 280), (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
        Assert.Equal((240, 280), (WidthOf(app, "SetupColumn"), WidthOf(app, "Inspector")));
    }

    [AvaloniaTheory]
    [InlineData(SETUP)]
    [InlineData(INSPECTOR)]
    public void HomeAndDoubleClick_BringTheFirstWidthBack(string splitterName)
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        app.ViewModel.SidebarWidth = 420;
        app.ViewModel.InspectorWidth = 420;
        app.Settle();
        PanelSplitter splitter = app.Find<PanelSplitter>(splitterName);
        (double, double) expected = splitterName == SETUP ? (300, 420) : (420, 360);

        app.DoubleClick(app.BoundsInWindow(splitter).Center);
        Assert.Equal(expected, (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));

        splitter.Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowLeft, times: 4);
        Assert.NotEqual(expected, (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
        Press(app, PhysicalKey.Home);
        Assert.Equal(expected, (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
    }

    // A hand moves the mouse a little during a double click.
    [AvaloniaTheory]
    [InlineData(SETUP, 420)]
    [InlineData(SETUP, 260)]
    [InlineData(INSPECTOR, 420)]
    [InlineData(INSPECTOR, 300)]
    public void DoubleClick_BringsTheFirstWidthBackAlsoWhenTheMouseMoves(string splitterName, double width)
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        app.ViewModel.SidebarWidth = width;
        app.ViewModel.InspectorWidth = width;
        app.Settle();
        PanelSplitter splitter = app.Find<PanelSplitter>(splitterName);
        (double, double) expected = splitterName == SETUP ? (300, width) : (width, 360);
        Point position = app.BoundsInWindow(splitter).Center;

        app.Window.MouseDown(position, MouseButton.Left);
        app.Window.MouseUp(position, MouseButton.Left);
        app.Window.MouseDown(position, MouseButton.Left);
        app.Settle();
        app.Window.MouseMove(position + new Point(1, 0));
        app.Settle();
        app.Window.MouseMove(position + new Point(3, 1));
        app.Settle();
        app.Window.MouseUp(position + new Point(3, 1), MouseButton.Left);
        app.Settle();
        Assert.Equal(expected, (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));

        position = app.BoundsInWindow(splitter).Center;
        app.Window.MouseDown(position, MouseButton.Left);
        app.Window.MouseMove(position + new Point(20, 0));
        app.Window.MouseUp(position + new Point(20, 0), MouseButton.Left);
        app.Settle();
        expected = splitterName == SETUP ? (320, width) : (width, 340);
        Assert.Equal(expected, (app.ViewModel.SidebarWidth, app.ViewModel.InspectorWidth));
    }

    [AvaloniaFact]
    public void BothEdges_CanBeReachedWithTab()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        app.Find<Button>("Check ").Focus(NavigationMethod.Tab);

        string?[] names = Enumerable.Range(0, 40)
            .Select(_ =>
            {
                Press(app, PhysicalKey.Tab);
                return (app.Window.FocusManager.GetFocusedElement() as PanelSplitter)
                    ?.GetValue(AutomationProperties.NameProperty);
            })
            .ToArray();

        Assert.Contains(SETUP, names);
        Assert.Contains(INSPECTOR, names);
    }

    // The saved width must not change either, because nothing on the screen would show it.
    [AvaloniaFact]
    public void WithLargeText_TheSetupKeepsItsOnlyWidth()
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        app.ViewModel.SetTextScaleCommand.Execute("1.25");
        app.Settle();
        PanelSplitter splitter = app.Find<PanelSplitter>(SETUP);

        splitter.Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight);
        Press(app, PhysicalKey.Home);

        Assert.False(splitter.IsFocused);
        Assert.Equal((240, 300), (WidthOf(app, "SetupColumn"), app.ViewModel.SidebarWidth));
        Assert.True(GetRange(splitter).IsReadOnly);

        app.ViewModel.ResetTextScaleCommand.Execute(null);
        app.Settle();
        Assert.Equal(300, WidthOf(app, "SetupColumn"));
        splitter.Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowRight);
        Assert.Equal((310, 310), (WidthOf(app, "SetupColumn"), app.ViewModel.SidebarWidth));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LargerText_MovesTheFocusFromTheEdgeThatItDisables(bool hasFiles)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 1);
        if (hasFiles)
        {
            app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
            await app.VerifyAsync();
        }

        PanelSplitter splitter = app.Find<PanelSplitter>(SETUP);
        splitter.Focus(NavigationMethod.Tab);
        app.Window.KeyPressQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
        app.Window.KeyReleaseQwerty(PhysicalKey.Equal, RawInputModifiers.Control);
        app.Settle();

        Assert.False(splitter.IsEffectivelyEnabled);
        Assert.True(FindNamed(app, "CheckButton").IsKeyboardFocusWithin, "The keyboard focus is lost");
        app.AssertFullyVisible(app.Window.GetVisualDescendants().OfType<TextBlock>()
            .Single(text => text.Text == (hasFiles ? "Do not format this card" : "Not checked yet") && text.IsEffectivelyVisible));
    }

    [AvaloniaFact]
    public void ClosingTheInspectorWithoutFiles_MovesTheFocusToTheCheckButton()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        app.Find<PanelSplitter>(INSPECTOR).Focus(NavigationMethod.Tab);

        Press(app, PhysicalKey.Escape);

        Assert.False(app.ViewModel.IsInspectorOpen);
        Assert.True(FindNamed(app, "CheckButton").IsKeyboardFocusWithin, "The keyboard focus is lost");
    }

    [AvaloniaFact]
    public async Task ACopyThatClosesTheInspector_MovesTheFocusToTheOperation()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        await app.StartCopyingAsync(beforeCopy: () =>
        {
            app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
            app.Settle();
            PanelSplitter splitter = app.Find<PanelSplitter>(INSPECTOR);
            splitter.Focus(NavigationMethod.Tab);
            Assert.True(splitter.IsFocused);
        });

        while (app.ViewModel.IsInspectorOpen)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        app.Settle();
        Assert.Same(app.Find<Button>("Pause or Resume"), app.Window.FocusManager.GetFocusedElement());
    }

    [AvaloniaFact]
    public async Task AClosedInspector_TakesNoRoomAndKeepsItsWidth()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 1);
        app.Engine.Files = [MediaStatus.Verified, MediaStatus.Missing];
        await app.VerifyAsync();
        Assert.Equal(1440 - 308 - 12, WidthOf(app, "FileList"));

        app.ViewModel.SelectedMediaItem = app.ViewModel.FilteredItems[0];
        app.Settle();
        PanelSplitter splitter = app.Find<PanelSplitter>(INSPECTOR);
        splitter.Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowLeft, times: 4);
        Assert.Equal((400, 720), (WidthOf(app, "Inspector"), WidthOf(app, "FileList")));

        Press(app, PhysicalKey.Escape);
        Assert.False(app.ViewModel.IsInspectorOpen);
        Assert.Equal(1440 - 308 - 12, WidthOf(app, "FileList"));
        Assert.True(FindNamed(app, "FileList").IsKeyboardFocusWithin, "The keyboard focus is lost");

        app.ViewModel.IsInspectorOpen = true;
        app.Settle();
        Assert.Equal((400, 720), (WidthOf(app, "Inspector"), WidthOf(app, "FileList")));
    }

    [AvaloniaFact]
    public void ClosingTheInspectorWhileItsEdgeIsDragged_LeavesNoGap()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        Point start = app.BoundsInWindow(app.Find<PanelSplitter>(INSPECTOR)).Center;

        app.Window.MouseDown(start, MouseButton.Left);
        app.Window.MouseMove(start - new Point(50, 0));
        app.Settle();
        Press(app, PhysicalKey.Escape);
        app.Window.MouseUp(start - new Point(50, 0), MouseButton.Left);
        app.Settle();

        Assert.Equal(1440 - 308, WidthOf(app, "EmptyFileList"));
        Assert.Equal(410, app.ViewModel.InspectorWidth);
        app.ViewModel.IsInspectorOpen = true;
        app.Settle();
        Assert.Equal(410, WidthOf(app, "Inspector"));
    }

    [AvaloniaFact]
    public void MovingTheFocusDuringADrag_KeepsTheWidthThatIsShown()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        Point start = app.BoundsInWindow(app.Find<PanelSplitter>(SETUP)).Center;

        app.Window.MouseDown(start, MouseButton.Left);
        app.Window.MouseMove(start + new Point(50, 0));
        app.Settle();
        app.Find<Button>("Check ").Focus();
        app.Settle();
        app.Window.MouseUp(start + new Point(50, 0), MouseButton.Left);
        app.Settle();

        Assert.Equal((350, 350), (app.ViewModel.SidebarWidth, WidthOf(app, "SetupColumn")));
    }

    // Both panels start with this width in a window of any size.
    [AvaloniaFact]
    public void AWidthAboveTheLimit_StaysUntilTheEdgeIsMoved()
    {
        MainWindowHarness app = OpenWithInspector(960, 650);
        Assert.Equal(360, WidthOf(app, "Inspector"));

        app.Find<PanelSplitter>(INSPECTOR).Focus(NavigationMethod.Tab);
        Press(app, PhysicalKey.ArrowUp);
        Press(app, PhysicalKey.Tab);
        Assert.Equal(360, WidthOf(app, "Inspector"));
    }

    [AvaloniaFact]
    public void ScreenReaders_GetTheWidthAndItsLimits()
    {
        MainWindowHarness app = OpenWithInspector(1440, 900);
        PanelSplitter splitter = app.Find<PanelSplitter>(SETUP);
        IRangeValueProvider range = GetRange(splitter);
        Assert.Equal((300, 240, 500), (range.Value, range.Minimum, range.Maximum));
        Assert.False(range.IsReadOnly);

        object? announced = null;
        ControlAutomationPeer.CreatePeerForElement(splitter).PropertyChanged += (_, e) =>
            announced = e.Property == RangeValuePatternIdentifiers.ValueProperty ? e.NewValue : announced;
        range.SetValue(410);
        app.Settle();
        Assert.Equal((410, 410), (app.ViewModel.SidebarWidth, WidthOf(app, "SetupColumn")));
        Assert.Equal(410.0, announced);

        range.SetValue(900);
        Assert.Equal(500, app.ViewModel.SidebarWidth);
        range = GetRange(app.Find<PanelSplitter>(INSPECTOR));
        Assert.Equal((360, 280, 540), (range.Value, range.Minimum, range.Maximum));
    }

    private MainWindowHarness OpenWithInspector(double width, double height)
    {
        MainWindowHarness app = Open(width, height, backupCount: 1);
        app.ViewModel.IsInspectorOpen = true;
        app.Settle();
        return app;
    }

    private static IRangeValueProvider GetRange(PanelSplitter splitter) =>
        Assert.IsAssignableFrom<IRangeValueProvider>(ControlAutomationPeer.CreatePeerForElement(splitter));

    private static double WidthOf(MainWindowHarness app, string name) => FindNamed(app, name).Bounds.Width;

    private static Control FindNamed(MainWindowHarness app, string name) =>
        app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);

    private static void Press(MainWindowHarness app, PhysicalKey key, int times = 1)
    {
        for (int i = 0; i < times; i++)
        {
            app.Window.KeyPressQwerty(key, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            app.Settle();
        }
    }
}
