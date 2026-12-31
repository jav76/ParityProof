using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using ParityProof.App.Preferences;
using ParityProof.App.ViewModels;
using ParityProof.Core.Interfaces;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Runs the app from its start to its exit, as a user does.
/// </summary>
internal static class AppRunner
{
    /// <summary>
    /// Returns when the app has exited, which the script has to cause.
    /// </summary>
    public static void Run(
        IIndexCache indexCache,
        IDriveDetector driveDetector,
        IVolumeIdentifier volumeIdentifier,
        string preferencesPath,
        Func<Window, MainViewModel, ClassicDesktopStyleApplicationLifetime, Task> script)
    {
        using ClassicDesktopStyleApplicationLifetime desktop = new();
        App.CreateMainWindow(desktop, indexCache, driveDetector, volumeIdentifier, new PreferencesStore(preferencesPath));
        Window window = desktop.MainWindow!;
        Exception? failure = null;
        Dispatcher.UIThread.Post(async () =>
        {
            try
            {
                await script(window, (MainViewModel)window.DataContext!, desktop);
            }
            catch (Exception ex)
            {
                failure = ex;
                desktop.Shutdown();
            }
        });

        using IDisposable timeout = DispatcherTimer.RunOnce(
            () =>
            {
                failure = new TimeoutException("The app did not exit.");
                desktop.Shutdown();
            },
            TimeSpan.FromSeconds(30));
        desktop.Start([]);

        Assert.Null(failure);
    }
}
