using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Data.Sqlite;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using ParityProof.Engine.Cache;
using ParityProof.Engine.Tests;
using Xunit;

namespace ParityProof.App.Tests;

/// <summary>
/// Starts and closes the app, with its preferences in a temporary folder. The headless screen is 1920 by 1280.
/// </summary>
public sealed class PreferencesTests : IDisposable
{
    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_Preferences_").FullName;
    private readonly string _preferencesPath;
    private readonly ScriptedDriveDetector _drives = new();
    private readonly ScriptedVolumeIdentifier _volumes = new();

    public PreferencesTests()
    {
        _preferencesPath = Path.Combine(_rootDir, "data", "preferences.json");
    }

    [Fact]
    public async Task EveryPreference_SurvivesARestart()
    {
        await RunAppAsync((window, vm) =>
        {
            vm.TextScale = 1.25;
            vm.Theme = ThemeChoice.Dark;
            vm.Setup.SelectedMode = VerificationMode.Full;
            vm.Setup.SelectedPreset = FilterPreset.AllCameraMediaWithSidecars;
            vm.Setup.ScanDuplicatesDuringVerification = true;
            vm.ShowBackupColumns = false;
            vm.ShowFolderColumn = false;
            vm.SidebarWidth = 320;
            vm.InspectorWidth = 450;
            window.Width = 1200;
            window.Height = 720;
            window.Position = new PixelPoint(150, 90);
        });

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(1.25, vm.TextScale);
            Assert.Equal(ThemeChoice.Dark, vm.Theme);
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            Assert.Equal(VerificationMode.Full, vm.Setup.SelectedMode);
            Assert.Same(FilterPreset.AllCameraMediaWithSidecars, vm.Setup.SelectedPreset);
            Assert.True(vm.Setup.ScanDuplicatesDuringVerification);
            Assert.Equal((false, false), (vm.ShowBackupColumns, vm.ShowFolderColumn));
            Assert.Equal(
                (true, true, true, true),
                (vm.ShowTypeColumn, vm.ShowFileColumn, vm.ShowSizeColumn, vm.ShowStatusColumn));
            Assert.Equal((320, 450), (vm.SidebarWidth, vm.InspectorWidth));
            Assert.Equal(new Size(1200, 720), window.ClientSize);
            Assert.Equal(new PixelPoint(150, 90), window.Position);
            Assert.Equal(WindowState.Normal, window.WindowState);
        });
    }

    [Fact]
    public async Task Choices_AreSavedByName()
    {
        await RunAppAsync((_, vm) =>
        {
            vm.Theme = ThemeChoice.Light;
            vm.Setup.SelectedMode = VerificationMode.SuperFast;
            vm.Setup.SelectedPreset = FilterPreset.PhotosAndVideos;
            vm.ShowFolderColumn = false;
        });

        string saved = File.ReadAllText(_preferencesPath);
        Assert.Contains("\"version\": 1", saved);
        Assert.Contains("\"theme\": \"Light\"", saved);
        Assert.Contains("\"verificationMode\": \"SuperFast\"", saved);
        Assert.Contains("\"fileFilter\": \"PhotosAndVideos\"", saved);
        Assert.Contains("\"Folder\": false", saved);
    }

    // The app can also end without closing its window, for example when the computer loses power.
    [Fact]
    public async Task AChange_IsSavedWhileTheAppRuns()
    {
        await RunAppAsync(async (window, vm) =>
        {
            vm.TextScale = 1.5;
            while (!File.Exists(_preferencesPath))
            {
                await Task.Delay(20);
            }

            Assert.Contains("\"textScale\": 1.5", File.ReadAllText(_preferencesPath));

            File.Delete(_preferencesPath);
            vm.Theme = ThemeChoice.Dark;
            while (!File.Exists(_preferencesPath))
            {
                await Task.Delay(20);
            }

            Assert.Contains("\"theme\": \"Dark\"", File.ReadAllText(_preferencesPath));
            Assert.True(window.IsVisible);
        });
    }

    [Fact]
    public async Task MaximizedWindow_ComesBackMaximizedAndKeepsItsNormalPlacement()
    {
        await RunAppAsync((window, _) =>
        {
            window.Width = 1100;
            window.Height = 720;
            window.Position = new PixelPoint(150, 90);
        });
        await RunAppAsync((window, _) =>
        {
            window.WindowState = WindowState.Maximized;
            window.Width = 1920;
            window.Height = 1280;
            window.Position = new PixelPoint(0, 0);
        });

        await RunAppAsync((window, _) =>
        {
            Assert.Equal(WindowState.Maximized, window.WindowState);
            Assert.Equal(new Size(1100, 720), window.ClientSize);
            Assert.Equal(new PixelPoint(150, 90), window.Position);
        });
    }

    // A position that is not used leaves the window where the system puts it, which is 0,0 here.
    [Theory]
    [InlineData(100, 200, 100, 200)]
    [InlineData(-900, 200, -900, 200)]
    [InlineData(1800, 200, 1800, 200)]
    [InlineData(-950, 200, 0, 0)]
    [InlineData(1850, 200, 0, 0)]
    [InlineData(3000, 200, 0, 0)]
    [InlineData(100, 1300, 0, 0)]
    [InlineData(100, -40, 0, 0)]
    [InlineData(int.MaxValue, int.MinValue, 0, 0)]
    public async Task WindowPosition_IsResetWhenItsTitleBarIsOutOfReach(int x, int y, int expectedX, int expectedY)
    {
        WritePreferences($$"""{ "window": { "width": 1000, "height": 700, "x": {{x}}, "y": {{y}} } }""");

        await RunAppAsync((window, _) =>
        {
            Assert.Equal(new PixelPoint(expectedX, expectedY), window.Position);
            Assert.Equal(new Size(1000, 700), window.ClientSize);
        });
    }

    [Theory]
    [InlineData(3840, 2160, 1920, 1280)]
    [InlineData(200, 100, 960, 650)]
    public async Task WindowSize_FitsTheScreenAndTheSmallestLayout(
        double width,
        double height,
        double expectedWidth,
        double expectedHeight)
    {
        WritePreferences($$"""{ "window": { "width": {{width}}, "height": {{height}} } }""");

        await RunAppAsync((window, _) => Assert.Equal(new Size(expectedWidth, expectedHeight), window.ClientSize));
    }

    [Fact]
    public async Task ValuesTheAppCannotUse_LeaveTheDefaults()
    {
        Size defaultSize = default;
        await RunAppAsync((window, _) => defaultSize = window.ClientSize);
        WritePreferences("""
            {
              "version": 1,
              "textScale": 9,
              "theme": "2",
              "verificationMode": "2",
              "fileFilter": "PhotosAndDrawings",
              "scanForDuplicates": 1,
              "columns": { "Size": false, "Rating": true },
              "panelWidths": { "Setup": -5, "Inspector": 9000, "Strip": 80 },
              "window": { "width": -1, "height": 700, "x": 10 }
            }
            """);

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(1.0, vm.TextScale);
            Assert.Equal(ThemeChoice.System, vm.Theme);
            Assert.Equal(VerificationMode.Quick, vm.Setup.SelectedMode);
            Assert.Same(FilterPreset.PhotosOnly, vm.Setup.SelectedPreset);
            Assert.False(vm.Setup.ScanDuplicatesDuringVerification);
            Assert.False(vm.ShowSizeColumn);
            Assert.True(vm.ShowTypeColumn);
            Assert.Equal((300, 360), (vm.SidebarWidth, vm.InspectorWidth));
            Assert.Equal(defaultSize, window.ClientSize);
        });
    }

    [Fact]
    public async Task DamagedFile_DoesNotStopTheAppAndIsReplaced()
    {
        WritePreferences("{ \"textScale\": 1.");

        await RunAppAsync((window, vm) =>
        {
            Assert.True(window.IsVisible);
            Assert.Equal(1.0, vm.TextScale);
            vm.TextScale = 1.3;
        });

        Assert.Contains("\"textScale\": 1.3", File.ReadAllText(_preferencesPath));
        await RunAppAsync((_, vm) => Assert.Equal(1.3, vm.TextScale));
    }

    // A backup or virus scanner can have the file open for a moment.
    [Fact]
    public async Task FileThatIsInUseAtTheStart_KeepsItsPreferences()
    {
        await RunAppAsync((_, vm) =>
        {
            vm.Setup.SelectedMode = VerificationMode.Full;
            vm.TextScale = 1.2;
        });

        FileStream lockedFile = File.Open(_preferencesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(VerificationMode.Quick, vm.Setup.SelectedMode);
            lockedFile.Dispose();
            vm.TextScale = 1.4;
            window.Position = new PixelPoint(150, 90);
        });

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(VerificationMode.Full, vm.Setup.SelectedMode);
            Assert.Equal(1.4, vm.TextScale);
            Assert.Equal(new PixelPoint(150, 90), window.Position);
        });
    }

    [Fact]
    public async Task FileThatIsInUseTheWholeTime_StaysUnchanged()
    {
        await RunAppAsync((_, vm) => vm.Setup.SelectedMode = VerificationMode.Full);
        string saved = File.ReadAllText(_preferencesPath);

        using (File.Open(_preferencesPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            await RunAppAsync((window, _) => window.Position = new PixelPoint(150, 90));
        }

        Assert.Equal(saved, File.ReadAllText(_preferencesPath));
        Assert.Equal(["preferences.json"], Directory.GetFiles(Path.GetDirectoryName(_preferencesPath)!).Select(Path.GetFileName));
    }

    // A window can move without the user, so only the changed values may be written.
    [Fact]
    public async Task WhatAnotherWindowOfTheAppSaved_IsKeptOnExit()
    {
        await RunAppAsync((window, vm) =>
        {
            WritePreferences("""{ "version": 1, "textScale": 1.5, "columns": { "Size": false } }""");
            window.Position = new PixelPoint(150, 90);
            vm.ShowTypeColumn = false;
        });

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(1.5, vm.TextScale);
            Assert.Equal((false, false), (vm.ShowSizeColumn, vm.ShowTypeColumn));
            Assert.Equal(new PixelPoint(150, 90), window.Position);
        });
    }

    [Fact]
    public async Task ChoicesOfANewerVersion_StayUntilTheUserChangesThem()
    {
        WritePreferences("""
            {
              "version": 2, "verificationMode": "Paranoid", "fileFilter": "Everything",
              "columns": { "Rating": false }, "panelWidths": { "Strip": 80 }, "theme": "Sepia", "density": "compact"
            }
            """);

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(VerificationMode.Quick, vm.Setup.SelectedMode);
            Assert.Equal(ThemeChoice.System, vm.Theme);
            window.Position = new PixelPoint(150, 90);
            vm.Setup.SelectedPreset = FilterPreset.PhotosAndVideos;
        });

        string saved = File.ReadAllText(_preferencesPath);
        Assert.Contains("\"version\": 2", saved);
        Assert.Contains("\"verificationMode\": \"Paranoid\"", saved);
        Assert.Contains("\"fileFilter\": \"PhotosAndVideos\"", saved);
        Assert.Contains("\"Rating\": false", saved);
        Assert.Contains("\"Strip\": 80", saved);
        Assert.Contains("\"theme\": \"Sepia\"", saved);
        Assert.Contains("\"density\": \"compact\"", saved);

        await RunAppAsync((window, _) => ClickReset(window));
        saved = File.ReadAllText(_preferencesPath);
        Assert.Contains("\"verificationMode\": \"Quick\"", saved);
        Assert.Contains("\"theme\": \"System\"", saved);
    }

    [Theory]
    [InlineData(960, false, 360, 360)]
    [InlineData(1300, false, 500, 400)]
    [InlineData(1600, false, 500, 600)]
    [InlineData(960, true, 500, 600)]
    public async Task WidePanels_AreRestoredOnlyAsWideAsTheWindowAllows(
        double windowWidth,
        bool isMaximized,
        double expectedSetup,
        double expectedInspector)
    {
        WritePreferences($$"""
            {
              "panelWidths": { "Setup": 500, "Inspector": 600 },
              "window": { "width": {{windowWidth}}, "height": 650, "isMaximized": {{(isMaximized ? "true" : "false")}} }
            }
            """);

        await RunAppAsync((_, vm) =>
        {
            Assert.Equal((expectedSetup, expectedInspector), (vm.SidebarWidth, vm.InspectorWidth));
            vm.TextScale = 1.1;
        });

        // The next start can be with a larger window.
        string saved = File.ReadAllText(_preferencesPath);
        Assert.Contains("\"Setup\": 500", saved);
        Assert.Contains("\"Inspector\": 600", saved);
    }

    [Fact]
    public async Task RestoredModeAndFilter_AreShownLikeAChoiceMadeByHand()
    {
        WritePreferences("""{ "verificationMode": "SuperFast", "fileFilter": "PhotosAndVideos" }""");

        await RunAppAsync((window, vm) =>
        {
            Dispatcher.UIThread.RunJobs();
            ListBox modes = window.GetVisualDescendants().OfType<ListBox>()
                .Single(list => AutomationProperties.GetName(list) == "Verification Mode");
            ComboBox filter = window.GetVisualDescendants().OfType<ComboBox>()
                .Single(box => box.ItemsSource == vm.Setup.FilterPresets);

            Assert.Equal("Super-Fast", Assert.IsType<VerificationModeOption>(modes.SelectedItem).Name);
            Assert.Contains(filter.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Photos and Videos");
            Assert.Equal(VerificationMode.SuperFast, vm.Setup.SelectedMode);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.HasResults);
            Assert.False(vm.HasNotice);
        });
    }

    // The filter was chosen in an earlier session, so the user may not remember that it leaves out videos.
    [Theory]
    [InlineData("PhotosOnly", SafetyVerdictKind.NotFullyChecked, "Not every file on this card was checked")]
    [InlineData("PhotosAndVideos", SafetyVerdictKind.Safe, "This card is safe to format")]
    public async Task RestoredFilter_DecidesWhetherTheCardWasFullyChecked(
        string filter,
        SafetyVerdictKind expectedKind,
        string expectedHeadline)
    {
        await RunAppAsync((_, vm) => vm.Setup.SelectedPreset = filter == "PhotosOnly" ? FilterPreset.PhotosAndVideos : FilterPreset.PhotosOnly);
        await RunAppAsync((_, vm) => vm.Setup.SelectedPreset = filter == "PhotosOnly" ? FilterPreset.PhotosOnly : FilterPreset.PhotosAndVideos);

        await RunAppAsync(async (_, vm) =>
        {
            await VerifyAsync(vm, "IMG_0001.JPG", "MVI_0002.MP4");

            Assert.Equal(expectedKind, vm.Verdict.Kind);
            Assert.Equal(expectedHeadline, vm.Verdict.Headline);
        });
    }

    [Fact]
    public async Task AVerdict_IsNotRestored()
    {
        await RunAppAsync(async (_, vm) =>
        {
            await VerifyAsync(vm, "IMG_0001.JPG");
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });

        await RunAppAsync((_, vm) =>
        {
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.HasResults);
            Assert.Equal(string.Empty, vm.Setup.SourcePath);
            Assert.Equal(["backup"], vm.Setup.Destinations.Select(backup => backup.Name));
        });
    }

    [Fact]
    public async Task Reset_RestoresTheDefaultsAndSavesThem()
    {
        Size defaultSize = default;
        await RunAppAsync((window, _) => defaultSize = window.ClientSize);
        WritePreferences("""
            {
              "textScale": 1.2, "theme": "Dark", "verificationMode": "Full", "fileFilter": "PhotosAndVideos", "scanForDuplicates": true,
              "columns": { "Size": false }, "panelWidths": { "Setup": 300, "Inspector": 400 },
              "window": { "width": 1000, "height": 700, "x": 60, "y": 50, "isMaximized": true }
            }
            """);

        await RunAppAsync((window, vm) =>
        {
            Assert.Equal(1.2, vm.TextScale);
            Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);
            vm.Setup.SourcePath = _rootDir;
            ClickReset(window);

            AssertDefaults(window, vm);
            Assert.Equal(new PixelPoint(60, 50), window.Position);
            Assert.Equal(_rootDir, vm.Setup.SourcePath);
        });
        await RunAppAsync(AssertDefaults);

        void AssertDefaults(Window window, MainViewModel vm)
        {
            Assert.Equal(1.0, vm.TextScale);
            Assert.Equal(ThemeChoice.System, vm.Theme);
            Assert.Equal(ThemeVariant.Light, window.ActualThemeVariant);
            Assert.Equal(VerificationMode.Quick, vm.Setup.SelectedMode);
            Assert.Same(FilterPreset.PhotosOnly, vm.Setup.SelectedPreset);
            Assert.False(vm.Setup.ScanDuplicatesDuringVerification);
            Assert.True(vm.ShowSizeColumn);
            Assert.Equal((300, 360), (vm.SidebarWidth, vm.InspectorWidth));
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.Equal(defaultSize, window.ClientSize);
        }
    }

    // A verdict stays only while the settings it was made with do.
    [Theory]
    [InlineData(VerificationMode.Quick, SafetyVerdictKind.Safe)]
    [InlineData(VerificationMode.Full, SafetyVerdictKind.InputsChanged)]
    public async Task Reset_KeepsAVerdictOnlyIfTheCheckSettingsStayTheSame(VerificationMode mode, SafetyVerdictKind expected)
    {
        await RunAppAsync(async (window, vm) =>
        {
            vm.Setup.SelectedMode = mode;
            vm.TextScale = 1.2;
            await VerifyAsync(vm, "IMG_0001.JPG");
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);

            ClickReset(window);

            Assert.Equal(1.0, vm.TextScale);
            Assert.Equal(expected, vm.Verdict.Kind);
        });
    }

    [Fact]
    public async Task Backups_ReturnWithTheirNamesAndWhetherTheyAreUsed()
    {
        string archive = CreateFolder("archive");
        _volumes.Ids["archive"] = "8202-B53A";
        await RunAppAsync(async (_, vm) =>
        {
            vm.Setup.AddDestination(archive + Path.DirectorySeparatorChar);
            vm.Setup.AddDestination(CreateFolder("travel"));
            vm.Setup.AddDestination(CreateFolder("old"));
            Rename(vm.Setup.Destinations[0], "Studio NAS");
            vm.Setup.Destinations[1].IsEnabled = false;
            vm.Setup.RemoveDestinationCommand.Execute(vm.Setup.Destinations[2]);
            await WaitForBackupsAsync(vm);
        });

        await RunAppAsync(async (_, vm) =>
        {
            Assert.Equal(
                [("Studio NAS", true), ("travel", false)],
                vm.Setup.Destinations.Select(backup => (backup.Name, backup.IsEnabled)));
            Assert.Equal(archive, Path.TrimEndingDirectorySeparator(vm.Setup.Destinations[0].RootPath));
            Assert.Equal("8202-B53A", vm.Setup.Destinations[0].VolumeId);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.HasNotice);
            await WaitForBackupsAsync(vm);
            Assert.All(vm.Setup.Destinations, backup => Assert.Equal(BackupAvailability.Connected, backup.Availability));
        });
    }

    [Fact]
    public async Task ABackupThatIsGoneAfterARestart_IsShownAndStopsTheCheck()
    {
        await RunAppAsync((_, vm) =>
        {
            vm.Setup.AddDestination(CreateFolder("backup"));
            vm.Setup.AddDestination(CreateFolder("nas"));
        });
        Directory.Delete(Path.Combine(_rootDir, "nas"));

        await RunAppAsync(async (_, vm) =>
        {
            await WaitForBackupsAsync(vm);
            Assert.Equal([null, "Not connected"], vm.Setup.Destinations.Select(backup => backup.UnavailableText));

            await VerifyAsync(vm, "IMG_0001.JPG");

            Assert.Equal("nas is not connected.", vm.BackupQuestion?.Message);
            Assert.Equal(SafetyVerdictKind.NotChecked, vm.Verdict.Kind);
            Assert.False(vm.HasResults);
        });
    }

    [Fact]
    public async Task ADifferentDriveAfterARestart_IsNotUsedWithoutAsking()
    {
        _volumes.Ids["backup"] = "8202-B53A";
        await RunAppAsync(async (_, vm) =>
        {
            vm.Setup.AddDestination(CreateFolder("backup"));
            await WaitForBackupsAsync(vm);
        });
        _volumes.Ids["backup"] = "A6F4-C517";

        await RunAppAsync(async (_, vm) =>
        {
            await VerifyAsync(vm, "IMG_0001.JPG");
            Assert.False(vm.HasResults);
            Assert.True(vm.BackupQuestion?.IsAboutADifferentDrive);
            Assert.Equal("8202-B53A", vm.Setup.Destinations[0].VolumeId);
        });

        await RunAppAsync(async (_, vm) =>
        {
            await VerifyAsync(vm, "IMG_0001.JPG");
            await vm.UseDifferentDriveCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
        await RunAppAsync((_, vm) => Assert.Equal("A6F4-C517", vm.Setup.Destinations[0].VolumeId));
    }

    [Fact]
    public async Task SavedBackupsTheAppCannotUse_AreLeftOut()
    {
        string path = CreateFolder("backup");
        string folder = Encode(path);
        WritePreferences($$"""
            {
              "backups": {
                "{{folder}}": { "name": " \n", "isEnabled": "yes", "volumeId": 5, "color": "red" },
                "{{Encode(path + Path.DirectorySeparatorChar)}}": { "name": "Again" },
                "{{Encode(path.ToUpperInvariant())}}": { "name": "Upper case" },
                "backup": { "name": "Relative" },
                "": { "name": "Empty" },
                "{{folder}}2": 5
              }
            }
            """);

        await RunAppAsync(async (_, vm) =>
        {
            BackupDestinationViewModel backup = Assert.Single(vm.Setup.Destinations);
            await WaitForBackupsAsync(vm);
            Assert.Equal(("backup", true, string.Empty), (backup.Name, backup.IsEnabled, backup.VolumeId));
            backup.IsEnabled = false;
        });

        Assert.Contains("\"color\": \"red\"", File.ReadAllText(_preferencesPath));
        await RunAppAsync((_, vm) => Assert.False(Assert.Single(vm.Setup.Destinations).IsEnabled));
    }

    [Fact]
    public async Task Backups_OfTwoRunningWindowsAreBothKept()
    {
        string first = CreateFolder("first");
        string removed = CreateFolder("removed");
        await RunAppAsync((_, vm) => vm.Setup.AddDestination(removed));

        await RunAppAsync((_, vm) =>
        {
            string saved = File.ReadAllText(_preferencesPath);
            string other = Encode(CreateFolder("other"));
            WritePreferences(saved.Replace("\"backups\": {", $"\"backups\": {{ \"{other}\": {{ \"name\": \"Other\" }},"));
            vm.Setup.AddDestination(first);
            vm.Setup.RemoveDestinationCommand.Execute(vm.Setup.Destinations[0]);
        });

        await RunAppAsync((_, vm) => Assert.Equal(["first", "Other"], vm.Setup.Destinations.Select(backup => backup.Name).Order()));
    }

    [Fact]
    public async Task Reset_KeepsTheBackups()
    {
        await RunAppAsync((window, vm) =>
        {
            vm.Setup.AddDestination(CreateFolder("backup"));
            vm.Setup.Destinations[0].IsEnabled = false;
            ClickReset(window);
            Assert.Single(vm.Setup.Destinations);
        });

        await RunAppAsync((_, vm) => Assert.False(Assert.Single(vm.Setup.Destinations).IsEnabled));
    }

    public void Dispose()
    {
        // Windows cannot delete a database file that a pooled connection still has open.
        SqliteConnection.ClearAllPools();
        Directory.Delete(_rootDir, recursive: true);
    }

    private static void ClickReset(Window window)
    {
        Button textSize = window.GetVisualDescendants().OfType<Button>()
            .Single(button => AutomationProperties.GetName(button) == "Text and Interface Scaling and Theme");
        textSize.Flyout!.ShowAt(textSize);
        Dispatcher.UIThread.RunJobs();
        Button reset = Assert.IsType<Flyout>(textSize.Flyout).Content is Control content
            ? content.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == "Reset all preferences")
            : throw new InvalidOperationException("The text size flyout has no content.");
        reset.Focus();
        reset.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Dispatcher.UIThread.RunJobs();
    }

    private string CreateFolder(string name) => Directory.CreateDirectory(Path.Combine(_rootDir, name)).FullName;

    private static string Encode(string text) => JsonEncodedText.Encode(text).ToString();

    private static void Rename(BackupDestinationViewModel backup, string name)
    {
        backup.StartRenamingCommand.Execute(null);
        backup.NewName = name;
        backup.ApplyNewNameCommand.Execute(null);
    }

    private static async Task WaitForBackupsAsync(MainViewModel vm)
    {
        while (vm.Setup.Destinations.Any(backup => backup.IsBeingRead))
        {
            await Task.Delay(5);
        }
    }

    private async Task VerifyAsync(MainViewModel vm, params string[] fileNames)
    {
        string card = Directory.CreateDirectory(Path.Combine(_rootDir, "card")).FullName;
        string backup = Directory.CreateDirectory(Path.Combine(_rootDir, "backup")).FullName;
        foreach (string fileName in fileNames)
        {
            File.WriteAllBytes(Path.Combine(card, fileName), new byte[1024]);
            File.WriteAllBytes(Path.Combine(backup, fileName), new byte[1024]);
        }

        vm.Setup.SourcePath = card;
        vm.Setup.AddDestination(backup);
        await vm.VerifyCommand.ExecuteAsync(null);
    }

    private void WritePreferences(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_preferencesPath)!);
        File.WriteAllText(_preferencesPath, content);
    }

    private Task RunAppAsync(Action<Window, MainViewModel> script) => RunAppAsync((window, vm) =>
    {
        script(window, vm);
        return Task.CompletedTask;
    });

    // Closing the app ends its UI thread. Dispatch gives each run a new one, so that a test can restart the app.
    private Task RunAppAsync(Func<Window, MainViewModel, Task> script) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(TestAppBuilder).Assembly).Dispatch(
            () =>
            {
                SqliteIndexCache cache = new(Path.Combine(_rootDir, "cache.db"));
                AppRunner.Run(cache, _drives, _volumes, _preferencesPath, async (window, vm, _) =>
                {
                    await script(window, vm);

                    // A window takes on a new size with its next layout.
                    Dispatcher.UIThread.RunJobs();
                    window.Close();
                });
            },
            TestContext.Current.CancellationToken);
}
