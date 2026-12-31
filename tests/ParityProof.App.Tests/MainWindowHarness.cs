using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Enums;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Tests;
using ParityProof.Engine.Transfer;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// The real main window and view model, with scripted engines, drives and media details, and without a cache.
/// </summary>
internal sealed class MainWindowHarness : IDisposable
{
    private readonly string _rootDir;

    private OperationSnapshot? _scriptedSnapshot;

    /// <param name="rootDir">A new folder for the card and the backups. Their paths are shown in the window.</param>
    public MainWindowHarness(double width, double height, int backupCount, string? rootDir = null)
    {
        _rootDir = rootDir ?? Path.Combine(Path.GetTempPath(), "ParityProof_Window_" + Guid.NewGuid().ToString("N"));
        CardDir = CreateDirectory("EOS_DIGITAL");
        ViewModel = new MainViewModel(
            Engine,
            new DuplicateScan(DuplicateAnalyzer),
            new MediaCopier(),
            new SetupViewModel(Drives, Volumes, FolderPicker),
            MediaDetails,
            new ScriptedReportFilePicker());
        ViewModel.Setup.SourcePath = CardDir;
        for (int i = 1; i <= backupCount; i++)
        {
            ViewModel.Setup.AddDestination(CreateDirectory($"Backup {i}"));
        }

        Window = new MainWindow { DataContext = ViewModel, Width = width, Height = height };
        Window.Show();
        WaitForBackups();
    }

    public ScriptedVerificationEngine Engine { get; } = new();

    public ScriptedDuplicateAnalyzer DuplicateAnalyzer { get; } = new();

    public ScriptedDriveDetector Drives { get; } = new();

    public ScriptedVolumeIdentifier Volumes { get; } = new();

    public ScriptedFolderPicker FolderPicker { get; } = new();

    public ScriptedMediaDetailsReader MediaDetails { get; } = new();

    public string CardDir { get; }

    public MainViewModel ViewModel { get; }

    public MainWindow Window { get; }

    public async Task VerifyAsync()
    {
        await ViewModel.VerifyCommand.ExecuteAsync(null);
        Settle();
    }

    /// <summary>
    /// Starts a verification that stays in progress. Disposing the harness cancels it.
    /// </summary>
    public async Task StartVerifyingAsync()
    {
        Engine.KeepRunning = true;
        _ = ViewModel.VerifyCommand.ExecuteAsync(null);
        while (ViewModel.Run.Drives.Count == 0)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        Settle();
    }

    /// <summary>
    /// Pauses a verification that stays in progress.
    /// </summary>
    public async Task PauseVerifyingAsync()
    {
        ViewModel.RequestPauseResumeCommand.Execute(null);
        Engine.ReportPause();
        while (!ViewModel.Run.Display.IsPaused)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        Settle();
    }

    /// <summary>
    /// Starts a duplicate scan that stays in progress. Disposing the harness cancels it.
    /// </summary>
    public async Task StartScanningDuplicatesAsync()
    {
        WriteCardPhoto();
        DuplicateAnalyzer.KeepRunning = true;
        _ = ViewModel.ScanDuplicatesCommand.ExecuteAsync(null);
        await DuplicateAnalyzer.Entered;
        Settle();
    }

    /// <summary>
    /// Starts a copy with the real copier. The verification after it stays in progress.
    /// </summary>
    public async Task<Task> StartCopyingAsync(Action? beforeCopy = null)
    {
        Engine.Files = [MediaStatus.Missing];
        await VerifyAsync();
        string photo = ViewModel.AllItems.Single().Item.SourceFile.FullPath;
        Directory.CreateDirectory(Path.GetDirectoryName(photo)!);
        File.WriteAllBytes(photo, new byte[1024]);
        Engine.KeepRunning = true;
        beforeCopy?.Invoke();
        return ViewModel.CopyMissingCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// Shows a scripted moment of an operation, without running one. Disposing the harness ends it.
    /// </summary>
    public void ShowSnapshot(OperationSnapshot snapshot)
    {
        _scriptedSnapshot = snapshot;
        ViewModel.ShowOperation(snapshot);
        Settle();
    }

    public void WriteCardPhoto() => File.WriteAllBytes(Path.Combine(CardDir, "IMG_0001.JPG"), new byte[1024]);

    public async Task WaitUntilOperationEndsAsync()
    {
        while (ViewModel.IsOperationActive)
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        Settle();
    }

    /// <summary>
    /// Selects a file that did not come from a verification, and waits until its details are read.
    /// </summary>
    public void ShowInInspector(MediaItemViewModel item)
    {
        ViewModel.FilteredItems.Add(item);
        ViewModel.SelectedMediaItem = item;
        while (ViewModel.Inspector.IsLoading)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Settle();
    }

    /// <summary>
    /// Waits until every backup folder has been looked at.
    /// </summary>
    public void WaitForBackups()
    {
        while (ViewModel.Setup.Destinations.Any(backup => backup.IsBeingRead))
        {
            Dispatcher.UIThread.RunJobs();
        }

        Settle();
    }

    /// <summary>
    /// Waits until the folder of the card has been looked at.
    /// </summary>
    public void WaitForCard()
    {
        while (!ViewModel.Setup.LatestCardLook.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Settle();
    }

    public void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>
    /// Finds a control by the start of its accessible name, so tests keep working when the look changes.
    /// </summary>
    public T Find<T>(string accessibleNamePrefix)
        where T : Control =>
        Window.GetVisualDescendants().OfType<T>().Single(control =>
            AutomationProperties.GetName(control)?.StartsWith(accessibleNamePrefix, StringComparison.Ordinal) == true);

    public void Click(string buttonText)
    {
        Button button = Window.GetVisualDescendants().OfType<Button>()
            .Single(candidate => candidate.Content as string == buttonText && candidate.IsEffectivelyVisible);
        Point center = BoundsInWindow(button).Center;
        Window.MouseDown(center, MouseButton.Left);
        Window.MouseUp(center, MouseButton.Left);
        Settle();
    }

    public void DoubleClick(Visual visual)
    {
        // Near the left edge, because opening the inspector covers the right side of the list.
        Rect bounds = BoundsInWindow(visual);
        DoubleClick(new Point(bounds.Left + Math.Min(80, bounds.Width / 2), bounds.Center.Y));
    }

    public void DoubleClick(Point position)
    {
        for (int i = 0; i < 2; i++)
        {
            Window.MouseDown(position, MouseButton.Left);
            Window.MouseUp(position, MouseButton.Left);
            Settle();
        }
    }

    public Rect BoundsInWindow(Visual visual) =>
        new Rect(visual.Bounds.Size).TransformToAABB(visual.TransformToVisual(Window)!.Value);

    /// <summary>
    /// Fails unless the whole control is shown: not hidden, not empty, and not cut off by the window or by any
    /// container that clips or scrolls.
    /// </summary>
    public void AssertFullyVisible(Control control) => Assert.Null(DescribeCutOff(control));

    /// <summary>
    /// Says why a control is not fully visible, or returns null when it is.
    /// </summary>
    public string? DescribeCutOff(Control control)
    {
        string name = AutomationProperties.GetName(control) ?? control.GetType().Name;
        if (!control.IsEffectivelyVisible)
        {
            return $"{name} is hidden";
        }

        Rect bounds = BoundsInWindow(control);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return $"{name} has no size: {bounds}";
        }

        // Layout rounds edges to whole pixels before text scaling enlarges them.
        double tolerance = ViewModel.TextScale;
        return ClippingContainers(control)
            .Select(container => (Container: container, VisibleArea: BoundsInWindow(container).Inflate(tolerance)))
            .Where(clip => !clip.VisibleArea.Contains(bounds))
            .Select(clip => $"{name} at {bounds} is cut off by {clip.Container.GetType().Name} at {clip.VisibleArea}")
            .FirstOrDefault();
    }

    /// <summary>
    /// The height that is left of a control after its clipping containers have cut it off.
    /// </summary>
    public double VisibleHeight(Control control) =>
        ClippingContainers(control)
            .Aggregate(BoundsInWindow(control), (visible, container) => visible.Intersect(BoundsInWindow(container)))
            .Height;

    public void SaveScreenshot(string path)
    {
        Settle();
        using WriteableBitmap? frame = Window.GetLastRenderedFrame();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        frame?.Save(path, new PngBitmapEncoderOptions());
    }

    public void Dispose()
    {
        if (_scriptedSnapshot?.IsActive == true)
        {
            ShowSnapshot(_scriptedSnapshot with { State = OperationState.Completed });
        }

        if (ViewModel.IsOperationActive)
        {
            ViewModel.ConfirmCancelCommand.Execute(null);
        }

        while (ViewModel.IsOperationActive)
        {
            Dispatcher.UIThread.RunJobs();
        }

        WaitForBackups();
        Window.Close();
        ViewModel.Dispose();
        Directory.Delete(_rootDir, recursive: true);
    }

    private IEnumerable<Visual> ClippingContainers(Control control) =>
        control.GetVisualAncestors().Where(ancestor => ancestor.ClipToBounds || ancestor == Window);

    public string CreateDirectory(string name) => Directory.CreateDirectory(Path.Combine(_rootDir, name)).FullName;
}
