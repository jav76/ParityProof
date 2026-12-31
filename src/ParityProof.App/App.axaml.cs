using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using ParityProof.App.Preferences;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Utils;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;
using ParityProof.Platform;
using ParityProof.Platform.Diagnostics;

namespace ParityProof.App;

public partial class App : Application
{
    private static readonly TimeSpan _systemThemeTimeout = TimeSpan.FromMilliseconds(250);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            CreateMainWindow(
                desktop,
                new SqliteIndexCache(),
                DriveDetectorFactory.Create(),
                new VolumeIdentifier(),
                new PreferencesStore(Path.Combine(AppDataFolder.FullPath, PreferencesStore.FILE_NAME)));
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// Builds everything the app runs on and disposes it when the app exits, including the cache and the drive
    /// detector. The parameters are the parts that reach the user's own data and drives, so tests pass others.
    /// </summary>
    internal static void CreateMainWindow(
        IClassicDesktopStyleApplicationLifetime desktop,
        IIndexCache indexCache,
        IDriveDetector driveDetector,
        IVolumeIdentifier volumeIdentifier,
        PreferencesStore preferencesStore)
    {
        DuplicateAnalyzer duplicateAnalyzer = new(indexCache);
        MainWindow window = new();
        SetupViewModel setup = new(driveDetector, volumeIdentifier, new FolderPicker(window));
        MainViewModel viewModel = new(
            new MultiDestinationVerifier(indexCache, duplicateAnalyzer),
            new DuplicateScan(duplicateAnalyzer),
            new MediaCopier(),
            setup,
            new MediaDetailsReader(),
            new ReportFilePicker(window));
        window.DataContext = viewModel;
        PreferencesKeeper preferences = new(preferencesStore, viewModel, window);
        if (OperatingSystem.IsLinux() && viewModel.Theme == ThemeChoice.System)
        {
            WaitForSystemTheme(Current!.PlatformSettings!);
        }

        desktop.MainWindow = window;

        // What uses the others goes first.
        desktop.Exit += (_, _) =>
        {
            preferences.Dispose();
            viewModel.Dispose();
            driveDetector.Dispose();
            indexCache.DisposeAsync().AsTask().GetAwaiter().GetResult();
        };

        driveDetector.Start();
    }

    // A Linux desktop reports its theme only while the app already handles events. Without the wait, the window would
    // be light at first on a dark desktop. A desktop that reports nothing must not keep the app from starting.
    private static void WaitForSystemTheme(IPlatformSettings settings)
    {
        DispatcherFrame frame = new();
        settings.ColorValuesChanged += OnColorValuesChanged;
        using (DispatcherTimer.RunOnce(() => frame.Continue = false, _systemThemeTimeout))
        {
            Dispatcher.UIThread.PushFrame(frame);
        }

        settings.ColorValuesChanged -= OnColorValuesChanged;

        void OnColorValuesChanged(object? sender, PlatformColorValues colors) => frame.Continue = false;
    }
}
