using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using ParityProof.App.Preferences;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class PreferencesStoreTests : IDisposable
{
    private readonly string _rootDir = Directory.CreateTempSubdirectory("ParityProof_Preferences_").FullName;
    private readonly string _filePath;

    public PreferencesStoreTests()
    {
        _filePath = Path.Combine(_rootDir, "data", "preferences.json");
    }

    [Fact]
    public void Save_ThenLoad_ReturnsEveryValue()
    {
        new PreferencesStore(_filePath).Save(new AppPreferences
        {
            TextScale = 1.25,
            Theme = "Dark",
            VerificationMode = "Deep",
            FileFilter = "PhotosAndVideos",
            ScanForDuplicates = true,
            Columns = new Dictionary<string, bool> { ["Type"] = false, ["Size"] = true },
            PanelWidths = new Dictionary<string, double> { ["Setup"] = 300.5 },
            Window = new WindowPlacement(1200, 800.5, -1800, 40, IsMaximized: true),
        });

        AppPreferences loaded = new PreferencesStore(_filePath).Load();

        Assert.Equal(1, loaded.Version);
        Assert.Equal(1.25, loaded.TextScale);
        Assert.Equal("Dark", loaded.Theme);
        Assert.Equal("Deep", loaded.VerificationMode);
        Assert.Equal("PhotosAndVideos", loaded.FileFilter);
        Assert.True(loaded.ScanForDuplicates);
        Assert.Equal(new Dictionary<string, bool> { ["Type"] = false, ["Size"] = true }, loaded.Columns);
        Assert.Equal(new Dictionary<string, double> { ["Setup"] = 300.5 }, loaded.PanelWidths);
        Assert.Equal(new WindowPlacement(1200, 800.5, -1800, 40, IsMaximized: true), loaded.Window);
        Assert.Equal(["preferences.json"], FileNames());
    }

    [Fact]
    public void Load_WithoutAFile_ReturnsDefaultsAndCreatesNothing()
    {
        AppPreferences loaded = new PreferencesStore(_filePath).Load();

        Assert.Equal(new AppPreferences(), loaded);
        Assert.False(Directory.Exists(Path.Combine(_rootDir, "data")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"textScale\": 1.2")]
    [InlineData("\0\0\0\0")]
    public void DamagedFile_IsKeptAsideAndReplaced(string content)
    {
        WriteFile(content);
        PreferencesStore store = new(_filePath);

        Assert.Equal(new AppPreferences(), store.Load());
        store.Save(new AppPreferences { TextScale = 1.1 });

        Assert.Equal(1.1, new PreferencesStore(_filePath).Load().TextScale);
        Assert.Equal(["preferences.damaged.json", "preferences.json"], FileNames());
        Assert.Equal(content, File.ReadAllText(Path.Combine(_rootDir, "data", "preferences.damaged.json")));
    }

    [Fact]
    public void ValuesOfTheWrongType_AreIgnoredAndTheOthersKept()
    {
        WriteFile("""
            {
              "version": "one",
              "textScale": "large",
              "theme": 1,
              "verificationMode": 2,
              "fileFilter": { "name": "PhotosOnly" },
              "scanForDuplicates": "yes",
              "columns": ["Type"],
              "panelWidths": { "Setup": 320 },
              "window": "large"
            }
            """);

        AppPreferences loaded = new PreferencesStore(_filePath).Load();

        Assert.Null(loaded.Version);
        Assert.Null(loaded.TextScale);
        Assert.Null(loaded.Theme);
        Assert.Null(loaded.VerificationMode);
        Assert.Null(loaded.FileFilter);
        Assert.Null(loaded.ScanForDuplicates);
        Assert.Null(loaded.Columns);
        Assert.Equal(320, loaded.PanelWidths?["Setup"]);
        Assert.Null(loaded.Window);
        Assert.Equal(["preferences.json"], FileNames());
    }

    [Fact]
    public void AWrongValueInAGroup_LeavesTheOthersOfTheGroup()
    {
        WriteFile("""
            {
              "columns": { "Size": false, "Type": "x", "Rating": { "stars": 5 }, "File": null, "Format": true },
              "panelWidths": { "Setup": [320], "Inspector": 400 },
              "window": { "width": 1200, "height": 800, "x": "left", "y": 40.5, "isMaximized": true }
            }
            """);

        AppPreferences loaded = new PreferencesStore(_filePath).Load();

        Assert.Equal(new Dictionary<string, bool> { ["Size"] = false, ["Format"] = true }, loaded.Columns);
        Assert.Equal(new Dictionary<string, double> { ["Inspector"] = 400 }, loaded.PanelWidths);
        Assert.Equal(new WindowPlacement(1200, 800, null, null, IsMaximized: true), loaded.Window);
    }

    // They are read as infinity, which JSON cannot hold.
    [Fact]
    public void NumbersThatAreTooLarge_AreIgnoredAndTheOthersKept()
    {
        WriteFile("""
            {
              "textScale": 1e999,
              "verificationMode": "Full",
              "panelWidths": { "Setup": -1e999, "Inspector": 400 },
              "window": { "width": 1e999, "height": 800, "x": 99999999999 }
            }
            """);
        PreferencesStore store = new(_filePath);

        AppPreferences loaded = store.Load();
        store.Save(new AppPreferences { FileFilter = "PhotosAndVideos" });

        Assert.Null(loaded.TextScale);
        Assert.Equal("Full", loaded.VerificationMode);
        Assert.Equal(new Dictionary<string, double> { ["Inspector"] = 400 }, loaded.PanelWidths);
        Assert.Equal(new WindowPlacement(null, 800, null, null, null), loaded.Window);
        AppPreferences saved = new PreferencesStore(_filePath).Load();
        Assert.Equal(("Full", "PhotosAndVideos"), (saved.VerificationMode, saved.FileFilter));
        Assert.Equal(["preferences.json"], FileNames());
    }

    [Fact]
    public void Load_WaitsForAFileThatIsInUseForAMoment()
    {
        WriteFile("{ \"textScale\": 1.2 }");
        FileStream lockedFile = File.Open(_filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Thread release = new(() =>
        {
            Thread.Sleep(20);
            lockedFile.Dispose();
        });
        release.Start();

        AppPreferences loaded = new PreferencesStore(_filePath).Load();
        release.Join();

        Assert.Equal(1.2, loaded.TextScale);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FileThatCannotBeOpened_IsLeftAloneAndTheChangeIsSavedLater(bool hasChange)
    {
        const string CONTENT = """{ "version": 1, "verificationMode": "Full" }""";
        WriteFile(CONTENT);
        PreferencesStore store = new(_filePath);

        using (File.Open(_filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(new AppPreferences(), store.Load());
            store.Save(hasChange ? new AppPreferences { TextScale = 1.2 } : new AppPreferences());
        }

        Assert.Equal(CONTENT, File.ReadAllText(_filePath));
        Assert.Equal(["preferences.json"], FileNames());

        store.Save(new AppPreferences());
        AppPreferences saved = new PreferencesStore(_filePath).Load();
        Assert.Equal("Full", saved.VerificationMode);
        Assert.Equal(hasChange ? 1.2 : null, saved.TextScale);
    }

    [Fact]
    public void FileFromANewerVersion_KeepsItsVersionAndTheValuesThisVersionDoesNotKnow()
    {
        WriteFile("""
            {
              "version": 7,
              "textScale": 1.2,
              "verificationMode": "Paranoid",
              "columns": { "Rating": false, "Size": true },
              "panelWidths": { "Strip": 80 },
              "theme": "Sepia",
              "layout": { "name": "compact" }
            }
            """);

        new PreferencesStore(_filePath).Save(new AppPreferences
        {
            TextScale = 1.3,
            Columns = new Dictionary<string, bool> { ["Size"] = false },
            PanelWidths = new Dictionary<string, double> { ["Setup"] = 300 },
        });

        AppPreferences saved = new PreferencesStore(_filePath).Load();
        Assert.Equal(7, saved.Version);
        Assert.Equal(1.3, saved.TextScale);
        Assert.Equal("Paranoid", saved.VerificationMode);
        Assert.Equal(new Dictionary<string, bool> { ["Rating"] = false, ["Size"] = false }, saved.Columns);
        Assert.Equal(new Dictionary<string, double> { ["Strip"] = 80, ["Setup"] = 300 }, saved.PanelWidths);
        Assert.Equal("Sepia", saved.Theme);
        Assert.Equal("compact", saved.UnknownValues?["layout"].GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_KeepsWhatAnotherInstanceSaved(bool hasFile)
    {
        if (hasFile)
        {
            new PreferencesStore(_filePath).Save(new AppPreferences { TextScale = 1.0 });
        }

        PreferencesStore first = new(_filePath);
        PreferencesStore second = new(_filePath);
        first.Load();
        second.Load();
        second.Save(new AppPreferences { TextScale = 1.5 });

        first.Save(new AppPreferences());
        Assert.Equal(1.5, new PreferencesStore(_filePath).Load().TextScale);

        first.Save(new AppPreferences { VerificationMode = "Full" });
        second.Save(new AppPreferences { VerificationMode = "SuperFast" });
        first.Save(new AppPreferences { FileFilter = "PhotosAndVideos" });

        AppPreferences saved = new PreferencesStore(_filePath).Load();
        Assert.Equal((1.5, "SuperFast", "PhotosAndVideos"), (saved.TextScale, saved.VerificationMode, saved.FileFilter));
    }

    [Fact]
    public void ARemovedBackup_LeavesTheFileEvenIfTheFirstSaveFails()
    {
        WriteFile("""
            {
              "backups": {
                "/media/nas/": { "name": "NAS", "color": "red" },
                "/media/ssd": { "name": "SSD", "isEnabled": false, "volumeId": "8202-B53A" }
              }
            }
            """);
        PreferencesStore store = new(_filePath);
        AppPreferences loaded = store.Load();
        AppPreferences changes = new AppPreferences
        {
            Backups = new Dictionary<string, SavedBackup> { ["/MEDIA/NAS"] = new() { Name = "Studio NAS", IsEnabled = true } }
        }.ChangesSince(loaded);

        using (File.Open(_filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store.Save(changes);
        }

        store.Save(new AppPreferences { TextScale = 1.2 });

        AppPreferences saved = new PreferencesStore(_filePath).Load();
        KeyValuePair<string, SavedBackup> backup = Assert.Single(saved.Backups!);
        Assert.Equal(("/media/nas/", "Studio NAS", true), (backup.Key, backup.Value.Name, backup.Value.IsEnabled));
        Assert.Equal("red", backup.Value.UnknownValues?["color"].GetString());
        Assert.Equal(1.2, saved.TextScale);
    }

    [Fact]
    public void Save_WithoutChanges_CreatesNothing()
    {
        new PreferencesStore(_filePath).Save(new AppPreferences());

        Assert.False(Directory.Exists(Path.Combine(_rootDir, "data")));
    }

    [FolderPermissionTheory]
    [UnsupportedOSPlatform("windows")]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyFolder_StillLoadsAndDoesNotFailToSave(bool hasFile)
    {
        string folder = Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!).FullName;
        if (hasFile)
        {
            WriteFile("""{ "version": 1, "textScale": 1.2 }""");
        }

        double? expected = hasFile ? 1.2 : null;
        PreferencesStore store = new(_filePath);
        UnixFileMode mode = File.GetUnixFileMode(folder);
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            AppPreferences loaded = store.Load();
            store.Save(loaded with { TextScale = 1.4 });

            Assert.Equal(expected, loaded.TextScale);
        }
        finally
        {
            File.SetUnixFileMode(folder, mode);
        }

        Assert.Equal(expected, new PreferencesStore(_filePath).Load().TextScale);
        store.Save(new AppPreferences { TextScale = 1.4 });
        Assert.Equal(1.4, new PreferencesStore(_filePath).Load().TextScale);
        Assert.Equal(["preferences.json"], FileNames());
    }

    [Fact]
    public void DataFolderThatCannotBeCreated_DoesNotFail()
    {
        File.WriteAllText(Path.Combine(_rootDir, "data"), "A file where the folder should be.");
        PreferencesStore store = new(_filePath);

        Assert.Equal(new AppPreferences(), store.Load());
        store.Save(new AppPreferences { TextScale = 1.4 });

        Assert.Equal("A file where the folder should be.", File.ReadAllText(Path.Combine(_rootDir, "data")));
    }

    public void Dispose() => Directory.Delete(_rootDir, recursive: true);

    private void WriteFile(string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        File.WriteAllText(_filePath, content);
    }

    private string[] FileNames()
    {
        string[] names = Array.ConvertAll(
            Directory.GetFiles(Path.GetDirectoryName(_filePath)!),
            path => Path.GetFileName(path));
        Array.Sort(names, StringComparer.Ordinal);
        return names;
    }
}
