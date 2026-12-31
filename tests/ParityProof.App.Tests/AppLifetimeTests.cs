using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Engine.Tests;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Runs the app as it starts and exits for a user, with a scripted cache and drives.
/// </summary>
public sealed class AppLifetimeTests : IDisposable
{
    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_App_").FullName;
    private readonly List<string> _ended = new();
    private readonly ScriptedIndexCache _cache;
    private readonly ScriptedDriveDetector _drives = new();

    public AppLifetimeTests()
    {
        _cache = new ScriptedIndexCache(_ended);
        _drives.OnDispose = () => _ended.Add(_drives.HasListeners ? "drives, still in use" : "drives");
    }

    [AvaloniaFact]
    public void ClosingTheWindow_DisposesWhatTheAppCreated()
    {
        bool wasDetectingDrives = false;
        string? detectedCard = null;

        RunApp((window, viewModel) =>
        {
            wasDetectingDrives = _drives.IsStarted;
            _drives.Raise("/media/EOS_DIGITAL", DriveEventType.Inserted);
            Dispatcher.UIThread.RunJobs();
            detectedCard = viewModel.Setup.SourcePath;
            Assert.Empty(_ended);

            window.Close();
        });

        Assert.True(wasDetectingDrives);
        Assert.Equal("/media/EOS_DIGITAL", detectedCard);
        Assert.Equal(["drives", "cache"], _ended);
    }

    [AvaloniaFact]
    public void ClosingTheWindowWhileAFileIsLoading_StopsTheLoading()
    {
        InspectorViewModel? inspector = null;

        RunApp((window, viewModel) =>
        {
            inspector = viewModel.Inspector;
            viewModel.SelectedMediaItem = InspectorTests.CreateFileWithEveryBackupResult();
            Assert.Equal(InspectorState.Loading, inspector.State);

            window.Close();
        });

        Assert.Equal(InspectorState.Empty, inspector?.State);
        Assert.Equal(["drives", "cache"], _ended);
    }

    [AvaloniaFact]
    public void DarkLinuxDesktop_ShowsADarkWindowFromTheStart()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux desktops report their theme late.");
        ReportDarkSystemWhenIdle();

        RunApp((window, _) =>
        {
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            window.Close();
        });
    }

    [AvaloniaFact]
    public void SavedTheme_ShowsTheWindowWithoutWaitingForTheSystem()
    {
        File.WriteAllText(Path.Combine(_rootDir, "preferences.json"), """{"theme": "Light"}""");
        ReportDarkSystemWhenIdle();

        RunApp((window, _) =>
        {
            Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
            Assert.Equal(PlatformThemeVariant.Light, Application.Current!.PlatformSettings!.GetColorValues().ThemeVariant);
            window.Close();
        });
    }

    // The system asks the same way when the user logs out or shuts down.
    [AvaloniaFact]
    public void ShutdownWhenNothingRuns_DisposesWhatTheAppCreated()
    {
        RunApp((_, _, desktop) => Assert.True(desktop.TryShutdown()));

        Assert.Equal(["drives", "cache"], _ended);
    }

    [AvaloniaTheory]
    [InlineData("verify", false)]
    [InlineData("verify", true)]
    [InlineData("duplicate-audit", false)]
    public void LeavingDuringAnOperation_KeepsEverythingUntilItHasStopped(string operation, bool isShutdown)
    {
        _cache.KeepReading = true;

        RunApp((window, viewModel, desktop) =>
        {
            StartOperation(viewModel, operation);
            Assert.True(
                SpinWait.SpinUntil(
                    () =>
                    {
                        // The operation first waits until the window knows that the backup is connected.
                        Dispatcher.UIThread.RunJobs();
                        return _cache.Entered.IsSet;
                    },
                    TimeSpan.FromSeconds(10)),
                "The operation did not read the cache.");

            if (isShutdown)
            {
                Assert.False(desktop.TryShutdown());
            }
            else
            {
                window.Close();
            }

            Assert.True(viewModel.ShowCancelConfirmation);
            Assert.True(_drives.IsStarted);
            Assert.Empty(_ended);

            viewModel.ConfirmCancelCommand.Execute(null);
        });

        Assert.Equal(["cache read", "drives", "cache"], _ended);
    }

    // The script of RunApp has a higher priority, so it sees the light theme unless the app waits for the report.
    private static void ReportDarkSystemWhenIdle()
    {
        ScriptedPlatformSettings settings = Assert.IsAssignableFrom<ScriptedPlatformSettings>(Application.Current!.PlatformSettings);
        Dispatcher.UIThread.Post(() => settings.ChangeTheme(PlatformThemeVariant.Dark), DispatcherPriority.Background);
    }

    private void RunApp(Action<Window, MainViewModel> script) => RunApp((window, viewModel, _) => script(window, viewModel));

    private void RunApp(Action<Window, MainViewModel, ClassicDesktopStyleApplicationLifetime> script) =>
        AppRunner.Run(_cache, _drives, new ScriptedVolumeIdentifier(), Path.Combine(_rootDir, "preferences.json"), (window, viewModel, desktop) =>
        {
            script(window, viewModel, desktop);
            return Task.CompletedTask;
        });

    private void StartOperation(MainViewModel viewModel, string operation)
    {
        string card = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        string backup = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
        File.WriteAllBytes(Path.Combine(card, "IMG_0001.JPG"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(backup, "IMG_0001.JPG"), new byte[1024]);
        File.WriteAllBytes(Path.Combine(backup, "IMG_0001 copy.JPG"), new byte[1024]);
        viewModel.Setup.SourcePath = card;
        viewModel.Setup.AddDestination(backup);
        _ = (operation == "verify" ? viewModel.VerifyCommand : viewModel.ScanDuplicatesCommand).ExecuteAsync(null);
    }

    public void Dispose()
    {
        _cache.Entered.Dispose();
        Directory.Delete(_rootDir, recursive: true);
    }

    /// <summary>
    /// Has nothing stored. A read can be kept going until it is cancelled.
    /// </summary>
    private sealed class ScriptedIndexCache : IIndexCache
    {
        private readonly List<string> _ended;

        public ScriptedIndexCache(List<string> ended)
        {
            _ended = ended;
        }

        public bool KeepReading { get; set; }

        public ManualResetEventSlim Entered { get; } = new();

        public async Task<IReadOnlyDictionary<string, MediaFile>> GetBatchAsync(
            IReadOnlyList<MediaFile> files,
            CancellationToken cancellationToken = default)
        {
            Entered.Set();
            if (KeepReading)
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    _ended.Add("cache read");
                }
            }

            return new Dictionary<string, MediaFile>();
        }

        public Task<MediaFile?> GetAsync(
            string filePath,
            long fileLength,
            DateTime lastWriteTimeUtc,
            CancellationToken cancellationToken = default) => Task.FromResult<MediaFile?>(null);

        public Task<IReadOnlyList<MediaFile>> GetByLengthAsync(
            long fileLength,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<MediaFile>>([]);

        public Task UpsertBatchAsync(IEnumerable<MediaFile> files, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task ClearAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            _ended.Add("cache");
            return ValueTask.CompletedTask;
        }
    }
}
