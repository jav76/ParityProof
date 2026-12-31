using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;
using ParityProof.App.Controls;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class RunViewTests : MainWindowTest
{
    private const string PAUSE = "Pause or Resume";
    private const string CANCEL = "Cancel Active Operation";

    private static readonly OperationSnapshot _scan = DesignTimeData.CreateScan();
    private static readonly OperationSnapshot _copy = DesignTimeData.CreateCopy();

    public static TheoryData<string> States => ["scanning", "running", "pausing", "paused", "cancelling", "copying", "duplicates"];

    [AvaloniaTheory]
    [MemberData(nameof(States))]
    public void EveryState_IsReadableInBothThemes(string state)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 2);
        app.ViewModel.Run.AreDetailsShown = true;

        app.ShowSnapshot(CreateSnapshot(state));

        WindowThemeTests.AssertAreaIsReadable(app, "VerdictArea", minimumTexts: 10);
    }

    [AvaloniaTheory]
    [MemberData(nameof(States))]
    public void EveryState_ShowsPauseCancelAndOneProgressBarInTheSmallestWindow(string state)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 5);

        foreach (string scale in new[] { "1.00", "1.25", "1.50" })
        {
            app.ViewModel.SetTextScaleCommand.Execute(scale);
            app.ShowSnapshot(CreateSnapshot(state));

            app.AssertFullyVisible(FindNamed(app, "RunHeadline"));
            app.AssertFullyVisible(FindNamed(app, "RunStatus"));
            app.AssertFullyVisible(app.Find<Button>(PAUSE));
            app.AssertFullyVisible(app.Find<Button>(CANCEL));

            ProgressBar bar = Assert.Single(ShownBars());
            Assert.Equal("Overall Progress", AutomationProperties.GetName(bar));
            Assert.True(app.BoundsInWindow(bar).Width > 100, $"The progress bar is only {app.BoundsInWindow(bar).Width} wide");
            app.AssertFullyVisible(bar);
            Assert.Equal(state == "scanning", bar.IsIndeterminate);
        }

        app.ViewModel.Run.AreDetailsShown = true;
        app.Settle();
        Assert.Single(ShownBars());

        // The setup panel has bars too. They show how full the drives are.
        ProgressBar[] ShownBars() => app.Window.GetVisualDescendants().OfType<ProgressBar>()
            .Except(FindNamed(app, "SetupPanel").GetVisualDescendants().OfType<ProgressBar>())
            .Where(bar => bar.IsEffectivelyVisible)
            .ToArray();
    }

    [AvaloniaTheory]
    [InlineData("1.00")]
    [InlineData("1.25")]
    [InlineData("1.50")]
    public void CancelQuestion_IsFullyVisibleInTheSmallestWindow(string scale)
    {
        MainWindowHarness app = Open(960, 650, backupCount: 5);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.ShowSnapshot(_copy);

        app.ViewModel.RequestCancelCommand.Execute(null);
        app.Settle();

        app.AssertFullyVisible(FindButton(app, "Yes, Cancel"));
        app.AssertFullyVisible(FindButton(app, "Keep Running"));
        app.AssertFullyVisible(FindText(app, app.ViewModel.CancelConfirmationMessage));
    }

    // The files and the strips below must stay where they are.
    [AvaloniaTheory]
    [InlineData(960, 650, "1.00", 2)]
    [InlineData(960, 650, "1.50", 2)]
    [InlineData(1440, 900, "1.00", 5)]
    public async Task StartAndEnd_MoveTheStripsOnlyALittle(double width, double height, string scale, int backupCount)
    {
        MainWindowHarness app = Open(width, height, backupCount);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.Engine.Files = Enumerable.Repeat(MediaStatus.Missing, 40).ToArray();
        await app.VerifyAsync();
        double before = StripTop(app);
        List<double> tops = [];

        foreach (string state in States)
        {
            app.ShowSnapshot(CreateSnapshot(state));
            tops.Add(StripTop(app));
        }

        double limit = 40 * app.ViewModel.TextScale;
        Assert.All(tops, top => Assert.True(Math.Abs(top - before) <= limit, $"The strips moved from {before} to {string.Join(", ", tops)}"));
    }

    // Counting must not make the text wrap or push anything around.
    [AvaloniaTheory]
    [InlineData(960, 650, "1.00")]
    [InlineData(960, 650, "1.50")]
    [InlineData(1440, 900, "1.00")]
    public void Counting_MovesNothing(double width, double height, string scale)
    {
        MainWindowHarness app = Open(width, height, backupCount: 2);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        OperationSnapshot check = DesignTimeData.CreateCheck(OperationState.Running);
        List<(Rect Pause, double Strip, double Text)> places = [];

        foreach (int done in new[] { 11_111, 14_808, 18_888 })
        {
            app.ShowSnapshot(check with { State = OperationState.Paused });
            app.ShowSnapshot(check with { Progress = check.Progress with { FilesDone = done, FilesTotal = 20_000 } });
            places.Add((
                app.BoundsInWindow(app.Find<Button>(PAUSE)),
                StripTop(app),
                ((TextBlock)FindNamed(app, "RunHeadline")).TextLayout.WidthIncludingTrailingWhitespace));
        }

        TextBlock status = (TextBlock)FindNamed(app, "RunStatus");
        double statusHeight = status.Bounds.Height;
        status.Text = "About 2 minutes left, 413 MB/s overall. Travel drive is the slowest at 42 MB/s.";
        app.Settle();
        Assert.Equal(statusHeight, status.Bounds.Height);

        Assert.All(places, place => Assert.Equal(places[0], place));
    }

    [AvaloniaFact]
    public void Details_AreClosedAtFirstAndStayOpenForTheNextOperation()
    {
        MainWindowHarness app = Open(1440, 900, backupCount: 2);
        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Running));
        Assert.False(IsTextShown(app, "42.4 MB/s"));
        Assert.False(IsTextShown(app, "DCIM/100EOSR5/IMG_0412.CR3"));

        app.Window.MouseDown(DetailsCenter(), MouseButton.Left);
        app.Window.MouseUp(DetailsCenter(), MouseButton.Left);
        app.Settle();

        foreach (string text in new[]
            {
                "Card", "Studio SSD", "Travel drive", "206.3 MB/s", "181.7 MB/s", "42.4 MB/s", "Current file",
                "DCIM/100EOSR5/IMG_0412.CR3", "19.00 GB of 57.00 GB. Running for 1 min 5 s."
            })
        {
            app.AssertFullyVisible(FindText(app, text));
        }

        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Completed));
        app.ShowSnapshot(_copy);
        Assert.True(IsTextShown(app, "DCIM/100EOSR5/IMG_0641.CR3 (12.0 MB of 45.0 MB)"));

        Point DetailsCenter() => app.BoundsInWindow(FindNamed(app, "DetailsButton")).Center;
    }

    // Seven drives fit. With more, the list scrolls.
    [AvaloniaTheory]
    [InlineData(5, "1.00", false)]
    [InlineData(5, "1.50", false)]
    [InlineData(9, "1.00", true)]
    public void Details_ShowTheWholeSpeedOfEveryDriveInTheSmallestWindow(int backupCount, string scale, bool isScrolling)
    {
        MainWindowHarness app = Open(960, 650, backupCount);
        app.ViewModel.SetTextScaleCommand.Execute(scale);
        app.ViewModel.Run.AreDetailsShown = true;
        OperationSnapshot check = DesignTimeData.CreateCheck(OperationState.Running);
        app.ShowSnapshot(check with
        {
            Drives = Enumerable.Range(0, backupCount + 1)
                .Select(i => new DriveReading($"drive {i}", $"Drive {i}", "COMPLETE", 1169, "VERIFYING", 101 + i))
                .ToList()
        });
        ScrollViewer list = (ScrollViewer)FindNamed(app, "DriveList");
        ScrollBar bar = list.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Orientation == Orientation.Vertical);
        Assert.Equal(isScrolling, bar.IsEffectivelyVisible);

        list.ScrollToEnd();
        app.Settle();
        TextBlock last = FindText(app, $"{101 + backupCount}.0 MB/s");
        app.AssertFullyVisible(last);
        double free = app.BoundsInWindow(list).Right - app.BoundsInWindow(last).Right;
        Assert.True(free >= app.BoundsInWindow(bar).Width, $"Only {free} of {app.BoundsInWindow(bar).Width} are left for the scroll bar");
        if (!isScrolling)
        {
            app.AssertFullyVisible(FindText(app, "101.0 MB/s"));
        }
    }

    [AvaloniaTheory]
    [InlineData("pause", PAUSE)]
    [InlineData("cancel", "Keep Running")]
    [InlineData("confirm", "Check backups")]
    [InlineData("keep", PAUSE)]
    public async Task KeyboardFocus_IsNeverLost(string action, string expected)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        await app.StartVerifyingAsync();
        if (action == "pause")
        {
            Press(app.Find<Button>(PAUSE));
            await app.PauseVerifyingAsync();
        }
        else
        {
            Press(app.Find<Button>(CANCEL));
        }

        if (action is "confirm" or "keep")
        {
            Press(FindButton(app, action == "confirm" ? "Yes, Cancel" : "Keep Running"));
        }

        Button focused = Assert.IsType<Button>(app.Window.FocusManager!.GetFocusedElement(), exactMatch: false);
        Assert.StartsWith(expected, AutomationProperties.GetName(focused) ?? focused.Content as string);

        void Press(Button button)
        {
            button.Focus(NavigationMethod.Tab);
            app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            app.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            app.Settle();
        }
    }

    [AvaloniaFact]
    public void WhileCancelling_TheKeyboardFocusIsOnAButtonThatWorks()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Running));
        app.ViewModel.RequestCancelCommand.Execute(null);
        app.Settle();
        FindButton(app, "Yes, Cancel").Focus();

        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Cancelling));

        Assert.Same(app.Find<Button>(CANCEL), app.Window.FocusManager!.GetFocusedElement());
    }

    [AvaloniaFact]
    public void Announcements_ReachScreenReadersEvenAfterTheEnd()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        TextBlock region = Assert.Single(
            FindNamed(app, "VerdictEdge").GetVisualDescendants().OfType<TextBlock>(),
            text => AutomationProperties.GetLiveSetting(text) != AutomationLiveSetting.Off);
        Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(region));
        AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(region);
        List<string?> announced = [];
        peer.PropertyChanged += (_, e) =>
        {
            if (e.Property == AutomationElementIdentifiers.NameProperty)
            {
                announced.Add(e.NewValue as string);
            }
        };

        app.ShowSnapshot(_scan);
        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Running));
        app.ShowSnapshot(DesignTimeData.CreateCheck(OperationState.Completed));

        Assert.Equal(["Check started.", "First problem found. The check is not finished.", "Check ended."], announced);
        Assert.True(region.IsEffectivelyVisible);
        Assert.True(region.Bounds is { Width: <= 1, Height: <= 1 });
    }

    private static OperationSnapshot CreateSnapshot(string state) => state switch
    {
        "scanning" => _scan,
        "running" => DesignTimeData.CreateCheck(OperationState.Running),
        "pausing" => DesignTimeData.CreateCheck(OperationState.Pausing),
        "paused" => DesignTimeData.CreateCheck(OperationState.Paused),
        "cancelling" => DesignTimeData.CreateCheck(OperationState.Cancelling),
        "copying" => _copy,
        _ => DesignTimeData.CreateCheck(OperationState.Running) with { Kind = OperationKind.DuplicateScan }
    };

    private static double StripTop(MainWindowHarness app) => app.BoundsInWindow(app.Find<ParityStrip>("Card by backup")).Top;

    private static Button FindButton(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == text && button.IsEffectivelyVisible);

    private static Control FindNamed(MainWindowHarness app, string name) =>
        app.Window.GetVisualDescendants().OfType<Control>().Single(control => control.Name == name);

    private static TextBlock FindText(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>().First(block => block.Text == text && block.IsEffectivelyVisible);

    private static bool IsTextShown(MainWindowHarness app, string text) =>
        app.Window.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == text && block.IsEffectivelyVisible);
}
