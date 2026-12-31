using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Interfaces;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;
using ParityProof.Platform;

namespace ParityProof.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            CreateMainWindow(desktop, new SqliteIndexCache(), DriveDetectorFactory.Create());
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Builds everything the app runs on and disposes it when the app exits, including the two parameters. They are
    /// the parts that reach the user's own data and drives, so tests pass others.
    /// </summary>
    internal static void CreateMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop,
        IIndexCache indexCache,
        IDriveDetector driveDetector)
    {
        DuplicateAnalyzer duplicateAnalyzer = new(indexCache);
        MainViewModel viewModel = new(
            new MultiDestinationVerifier(indexCache, duplicateAnalyzer),
            new DuplicateScan(duplicateAnalyzer),
            new MediaCopier(),
            driveDetector,
            new MediaDetailsReader());

        desktop.MainWindow = new MainWindow
        {
            DataContext = viewModel,
        };

        // What uses the others goes first.
        desktop.Exit += (_, _) =>
        {
            viewModel.Dispose();
            driveDetector.Dispose();
            indexCache.DisposeAsync().AsTask().GetAwaiter().GetResult();
        };

        driveDetector.Start();
    }
}
