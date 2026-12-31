using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Which button is highlighted in each state of the window. There is never more than one.
/// </summary>
public sealed class NextActionTests : MainWindowTest
{
    private const string CHECK = "Check backups (Ctrl+R)";
    private const string CHECK_AGAIN = "Check again (Ctrl+R)";
    private const string COPY = "Copy 1 file to the backups (Ctrl+Shift+C)";

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(2)]
    public void BeforeTheFirstCheck_ItIsCheck(int backupCount)
    {
        MainWindowHarness app = Open(1280, 800, backupCount);

        AssertHighlighted(app, SafetyVerdictKind.NotChecked, CHECK);
    }

    // The app must never nudge anyone towards formatting a card.
    [AvaloniaFact]
    public async Task AfterASafeResult_NothingIsHighlighted()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];

        await app.VerifyAsync();

        AssertHighlighted(app, SafetyVerdictKind.Safe);
        Assert.False(FindCopy(app).IsEffectivelyVisible);
        Assert.True(app.Find<Button>(CHECK_AGAIN).IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task AfterASafeResult_NothingIsHighlightedWhileDuplicatesAreScanned()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        await app.VerifyAsync();

        await app.StartScanningDuplicatesAsync();

        AssertHighlighted(app, SafetyVerdictKind.Safe);
    }

    [AvaloniaTheory]
    [InlineData(MediaStatus.Missing, MediaStatus.Missing, OverallSafetyStatus.UnsafeToFormat, SafetyVerdictKind.Unsafe)]
    [InlineData(MediaStatus.Verified, MediaStatus.Corrupt, OverallSafetyStatus.UnsafeToFormat, SafetyVerdictKind.Unsafe)]
    [InlineData(MediaStatus.Verified, MediaStatus.Missing, OverallSafetyStatus.PartiallyBackedUp, SafetyVerdictKind.Partial)]
    public async Task WhenFilesNeedACopy_ItIsCopy(MediaStatus first, MediaStatus second, OverallSafetyStatus status, SafetyVerdictKind kind)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.StatusOnBackup = (_, backup) => backup == 0 ? first : second;
        app.Engine.SafetyStatus = status;

        await app.VerifyAsync();

        AssertHighlighted(app, kind, COPY);
    }

    // Copying comes first. The check after it then says that the filter left something out.
    [AvaloniaFact]
    public async Task WhenFilesNeedACopyAndTheFilterLeftSomeOut_ItIsCopy()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.StatusOnBackup = (_, backup) => backup == 0 ? MediaStatus.Verified : MediaStatus.Missing;
        app.Engine.SafetyStatus = OverallSafetyStatus.PartiallyBackedUp;
        app.Engine.SkippedFileTypes = [new SkippedFileType(".mp4", 3)];

        await app.VerifyAsync();

        AssertHighlighted(app, SafetyVerdictKind.Partial, COPY);
    }

    [AvaloniaFact]
    public async Task WhenAFolderCouldNotBeReadAndNothingNeedsACopy_ItIsCheck()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.SafetyStatus = OverallSafetyStatus.UnsafeToFormat;
        app.Engine.UnreadableFolders = ["DCIM"];

        await app.VerifyAsync();

        AssertHighlighted(app, SafetyVerdictKind.Unsafe, CHECK_AGAIN);
    }

    [AvaloniaFact]
    public async Task WhenTheFilterLeftFilesOut_ItIsCheck()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [MediaStatus.Verified];
        app.Engine.SafetyStatus = OverallSafetyStatus.NotFullyChecked;
        app.Engine.SkippedFileTypes = [new SkippedFileType(".mp4", 3)];

        await app.VerifyAsync();

        AssertHighlighted(app, SafetyVerdictKind.NotFullyChecked, CHECK_AGAIN);
    }

    [AvaloniaFact]
    public async Task WhenNoMediaWasFound_ItIsCheck()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.SafetyStatus = OverallSafetyStatus.NoMediaFound;

        await app.VerifyAsync();

        AssertHighlighted(app, SafetyVerdictKind.NoMedia, CHECK_AGAIN);
    }

    [AvaloniaTheory]
    [InlineData(MediaStatus.Verified)]
    [InlineData(MediaStatus.Missing)]
    public async Task AfterTheInputsChanged_ItIsCheck(MediaStatus status)
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 2);
        app.Engine.Files = [status];
        await app.VerifyAsync();

        app.ViewModel.Setup.SelectedMode = VerificationMode.Full;
        app.Settle();

        AssertHighlighted(app, SafetyVerdictKind.InputsChanged, CHECK_AGAIN);
        Assert.False(FindCopy(app).IsEffectivelyVisible);
        Assert.False(app.Find<Button>("Export report").IsEffectivelyVisible);
        Assert.Null(app.ViewModel.CheckFacts);
    }

    [AvaloniaFact]
    public async Task ACopyThatWasStopped_CanBeRepeatedButCheckIsHighlighted()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        Task copy = app.ViewModel.CopyMissingCommand.ExecuteAsync(null);
        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await copy;
        app.Settle();

        AssertHighlighted(app, SafetyVerdictKind.InputsChanged, CHECK_AGAIN);
        Assert.True(FindCopy(app).IsEffectivelyVisible);
        Assert.False(app.Find<Button>("Export report").IsEffectivelyVisible);
        Assert.Null(app.ViewModel.CheckFacts);
    }

    // The button hides itself and the one for the check is disabled, so the keyboard focus would be lost.
    [AvaloniaFact]
    public async Task KeyboardFocus_MovesOnWhenAnActionStartsAndEnds()
    {
        MainWindowHarness app = Open(1280, 800, backupCount: 1);
        app.Engine.Files = [MediaStatus.Missing];
        await app.VerifyAsync();
        app.Engine.KeepRunning = true;
        FindCopy(app).Focus(NavigationMethod.Tab);

        app.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        app.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        app.Settle();
        Assert.True(app.ViewModel.IsOperationActive);
        Assert.Same(app.Find<Button>("Pause or Resume"), app.Window.FocusManager.GetFocusedElement());

        app.ViewModel.ConfirmCancelCommand.Execute(null);
        await app.WaitUntilOperationEndsAsync();
        Assert.Same(app.Find<Button>("Check "), app.Window.FocusManager.GetFocusedElement());
    }

    private static Button FindCopy(MainWindowHarness app) => app.Find<Button>("Copy ");

    private static void AssertHighlighted(MainWindowHarness app, SafetyVerdictKind kind, params string[] expected)
    {
        Assert.Equal(kind, app.ViewModel.Verdict.Kind);
        Button[] buttons = app.Window.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible).ToArray();
        Assert.Equal(expected, buttons.Where(button => button.Classes.Contains("primary")).Select(AutomationProperties.GetName));

        // A button must not be both, or neither: it would then look like plain text.
        Assert.All(
            buttons.Where(button => AutomationProperties.GetName(button) is string name &&
                (name.StartsWith("Check ", StringComparison.Ordinal) || name.StartsWith("Copy ", StringComparison.Ordinal))),
            button => Assert.NotEqual(button.Classes.Contains("primary"), button.Classes.Contains("secondary")));
    }
}
