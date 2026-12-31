using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class SetupViewModelTests : IDisposable
{
    private const string OTHER_DRIVE = "/media/other-drive";
    private const string NOT_FOUND = "This folder was not found.";

    private readonly string _rootDir = Path.Combine(Path.GetTempPath(), "ParityProof_Setup_" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedDriveDetector _drives = new();
    private readonly ScriptedVolumeIdentifier _volumes = new();
    private readonly ScriptedFolderPicker _folderPicker = new();
    private readonly SetupViewModel _setup;
    private readonly string _card;
    private readonly string _backup;

    public SetupViewModelTests()
    {
        _setup = new SetupViewModel(_drives, _volumes, _folderPicker);
        _card = CreateDirectory("card");
        _backup = CreateDirectory("ssd");
    }

    public void Dispose()
    {
        _setup.Dispose();
        Directory.Delete(_rootDir, recursive: true);
    }

    [Theory]
    [InlineData("card", "Source path changed", SetupChangeKind.CardPath)]
    [InlineData("mode", "Verification mode changed", SetupChangeKind.Any)]
    [InlineData("filter", "Filter preset changed", SetupChangeKind.Any)]
    [InlineData("add", "Backup destinations changed", SetupChangeKind.Any)]
    [InlineData("remove", "Backup destinations changed", SetupChangeKind.Any)]
    [InlineData("turn off", "Backup destination settings changed", SetupChangeKind.Any)]
    [InlineData("move", "Backup destination settings changed", SetupChangeKind.Any)]
    public void AChangedInput_IsReportedOnceWithItsReasonWhileTheNewInputsCanBeRead(string input, string reason, SetupChangeKind kind)
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            SetupInputs before = _setup.Inputs;
            List<SetupChange> changes = RecordChanges();
            List<SetupInputs> inputs = [];
            List<string?> heardBefore = [];
            _setup.PropertyChanged += (_, e) => heardBefore.Add(e.PropertyName);
            _setup.InputsChanged += (_, _) =>
            {
                inputs.Add(_setup.Inputs);
                Assert.Empty(heardBefore);
            };

            switch (input)
            {
                case "card":
                    _setup.SourcePath = CreateDirectory("card 2");
                    break;
                case "mode":
                    _setup.SelectedMode = VerificationMode.Full;
                    break;
                case "filter":
                    _setup.SelectedPreset = FilterPreset.PhotosAndVideos;
                    break;
                case "add":
                    _setup.AddDestination(CreateDirectory("nas"));
                    break;
                case "remove":
                    _setup.RemoveDestinationCommand.Execute(_setup.Destinations[0]);
                    break;
                case "turn off":
                    _setup.Destinations[0].IsEnabled = false;
                    break;
                default:
                    _setup.Destinations[0].RootPath = CreateDirectory("nas");
                    break;
            }

            Assert.Equal([new SetupChange(reason, kind)], changes);
            Assert.Equal(Describe(_setup.Inputs), Describe(Assert.Single(inputs)));
            Assert.NotEqual(Describe(before), Describe(_setup.Inputs));
        });
    }

    [Fact]
    public void Inputs_AreACopyWithNamesThatTellTheBackupsApart()
    {
        UiThreadSimulator.Run(() =>
        {
            _setup.SourcePath = $"  {_card} ";
            _setup.AddDestination(CreateDirectory("T7/Photos"));
            _setup.AddDestination(CreateDirectory("NAS/Photos"));
            _setup.Destinations[1].IsEnabled = false;
            _setup.ScanDuplicatesDuringVerification = true;

            SetupInputs inputs = _setup.Inputs;
            _setup.SourcePath = string.Empty;
            _setup.Destinations.Clear();
            _setup.SelectedMode = VerificationMode.Full;
            _setup.SelectedPreset = FilterPreset.PhotosAndVideos;
            _setup.ScanDuplicatesDuringVerification = false;

            Assert.Equal(_card, inputs.CardPath);
            Assert.Equal([("T7/Photos", true), ("NAS/Photos", false)], inputs.Backups.Select(backup => (backup.Name, backup.IsEnabled)));
            Assert.Equal((VerificationMode.Quick, FilterPreset.PhotosOnly, true), (inputs.Mode, inputs.FileFilter, inputs.ScansForDuplicates));
        });
    }

    [Fact]
    public void ANewNameOrTheDuplicateOption_IsNoChangedInput()
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            List<SetupChange> changes = RecordChanges();
            int newNames = 0;
            _setup.NamesChanged += (_, _) => newNames++;

            _setup.Destinations[0].Name = "Studio NAS";
            _setup.ScanDuplicatesDuringVerification = true;

            Assert.Empty(changes);
            Assert.Equal(1, newNames);
            Assert.Equal("Studio NAS", _setup.SetupSteps[1].Text);
        });
    }

    [Theory]
    [InlineData(DriveEventType.Removed, "Source drive was removed", "Drive removed: ")]
    [InlineData(DriveEventType.Inserted, "Source drive was remounted", "Removable media detected: OTHER (")]
    public void ADriveEventForTheCard_IsReportedAlsoWhenThePathStaysTheSame(DriveEventType eventType, string reason, string notice)
    {
        UiThreadSimulator.Run(() =>
        {
            string photos = CreateDirectory("card/DCIM");
            _setup.SourcePath = photos;
            List<SetupChange> changes = RecordChanges();
            List<string> notices = [];
            _setup.DriveNoticed += (_, message) => notices.Add(message);

            Raise(_card, eventType);

            Assert.Equal(photos, _setup.SourcePath);
            Assert.Equal([new SetupChange(reason, SetupChangeKind.Any)], changes);
            Assert.StartsWith(notice + (eventType == DriveEventType.Removed ? _card : string.Empty), Assert.Single(notices));
        });
    }

    [Fact]
    public void AnInsertedDrive_BecomesTheCardOnlyWhenThereIsNone()
    {
        UiThreadSimulator.Run(() =>
        {
            Raise(_card, DriveEventType.Inserted);
            Assert.Equal(_card, _setup.SourcePath);

            Raise(OTHER_DRIVE, DriveEventType.Inserted);
            Assert.Equal(_card, _setup.SourcePath);

            Raise(_card, DriveEventType.Removed);
            Assert.Equal(string.Empty, _setup.SourcePath);
        });
    }

    [Theory]
    [InlineData(DriveEventType.Removed, "ssd was disconnected")]
    [InlineData(DriveEventType.Inserted, "ssd was connected again")]
    public void ADriveEventForABackup_NamesTheBackup(DriveEventType eventType, string reason)
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            _setup.AddDestination(CreateDirectory("nas"));
            List<SetupChange> changes = RecordChanges();

            Raise(_backup, eventType);

            Assert.Equal([new SetupChange(reason, SetupChangeKind.BackupConnection, _setup.Destinations[0])], changes);
        });
    }

    [Fact]
    public void AnUnrelatedDriveEvent_IsNoChangedInput()
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            List<SetupChange> changes = RecordChanges();

            Raise(OTHER_DRIVE, DriveEventType.Removed);
            Raise(OTHER_DRIVE, DriveEventType.Inserted);

            Assert.Empty(changes);
        });
    }

    // It can be back for a check and gone again before the next look. Then nothing seems to have changed.
    [Fact]
    public void ACardThatIsNotFound_IsReportedAfterEveryLook()
    {
        UiThreadSimulator.Run(async () =>
        {
            _setup.SourcePath = _card + "2";
            await _setup.LatestCardLook;
            List<SetupChange> changes = RecordChanges();

            _setup.RefreshBackups();
            await _setup.LatestCardLook;
            _setup.RefreshBackups();
            await _setup.LatestCardLook;

            SetupChange expected = new("The card was disconnected", SetupChangeKind.CardNotFound);
            Assert.Equal([expected, expected], changes);
        });
    }

    [Theory]
    [InlineData("card", "This folder is the card itself. Choose a folder on another drive.")]
    [InlineData("card/DCIM", "This folder is on the card. Choose a folder on another drive.")]
    [InlineData("ssd", "This folder is already one of your backups.")]
    [InlineData("ssd/", "This folder is already one of your backups.")]
    [InlineData("ssd/2026", "This folder is inside the backup ssd, so it would not be a second copy. Choose a folder on another drive.")]
    [InlineData("SSD/2026", "This folder is inside the backup ssd, so it would not be a second copy. Choose a folder on another drive.")]
    [InlineData("", "The backup ssd is inside this folder, so it would not be a second copy. Remove ssd first if you want to use this folder.")]
    public void AFolderThatIsNoBackup_IsNotAddedAndTheListSaysWhy(string folder, string problem)
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            if (folder.Length == 0)
            {
                _setup.SourcePath = string.Empty;
            }

            _setup.AddDestination(Path.Combine(_rootDir, folder));

            Assert.Equal(problem, _setup.BackupsProblem);
            Assert.Single(_setup.Destinations);

            _setup.AddDestination(CreateDirectory("ssd 2"));

            Assert.Null(_setup.BackupsProblem);
            Assert.Equal(2, _setup.Destinations.Count);
        });
    }

    // For example an import folder in the photo library. A check does not count its files as a backup.
    [Fact]
    public void ACardInsideABackup_IsAllowed()
    {
        UiThreadSimulator.Run(() =>
        {
            _setup.SourcePath = CreateDirectory("ssd/import");
            _setup.AddDestination(_backup);

            Assert.Null(_setup.BackupsProblem);
            Assert.True(_setup.CanCheck());
            Assert.Null(_setup.Destinations[0].Problem);
        });
    }

    [Fact]
    public void AProblemWithTheCard_GoesAwayWithAnotherPathButNotWithAnotherSetting()
    {
        UiThreadSimulator.Run(() =>
        {
            _setup.AddDestination(_backup);
            Assert.False(_setup.CanCheck());
            Assert.Equal("Choose the card or its folder first.", _setup.CardProblem);

            _setup.SelectedMode = VerificationMode.Full;
            Assert.NotNull(_setup.CardProblem);

            _setup.SourcePath = _card;
            Assert.Null(_setup.CardProblem);
            Assert.True(_setup.CanCheck());
        });
    }

    [Fact]
    public void AMissingCard_IsReportedNextToItsFieldUntilItIsBack()
    {
        UiThreadSimulator.Run(async () =>
        {
            string card = _card + "2";
            _setup.SourcePath = card;
            _setup.AddDestination(_backup);
            await _setup.LatestCardLook;
            Assert.Equal(NOT_FOUND, _setup.SetupSteps[0].Text);
            List<SetupChange> changes = RecordChanges();

            Assert.False(_setup.CanCheck());

            Assert.Equal(NOT_FOUND, _setup.CardProblem);
            Assert.Equal([new SetupChange("Source directory not found", SetupChangeKind.Any)], changes);

            // Not twice on the screen.
            Assert.Equal("Insert it, or browse to its folder.", _setup.SetupSteps[0].Text);

            CreateDirectory("card2");
            _setup.RefreshBackups();
            await _setup.LatestCardLook;
            Assert.Null(_setup.CardProblem);
            Assert.Equal(new SetupStep(1, "Choose the card", card, IsDone: true), _setup.SetupSteps[0]);
        });
    }

    [Theory]
    [InlineData("card moved")]
    [InlineData("backup turned off")]
    [InlineData("backup moved")]
    public void ABackupOnTheCard_SaysSoUntilItIsFixed(string fix)
    {
        UiThreadSimulator.Run(() =>
        {
            UseCardAndBackup();
            _setup.AddDestination(CreateDirectory("library/photos"));
            _setup.SourcePath = Path.Combine(_rootDir, "library");

            Assert.False(_setup.CanCheck());

            Assert.Equal(
                [null, "This folder is on the card. Choose a folder on another drive."],
                _setup.Destinations.Select(backup => backup.Problem));
            Assert.Null(_setup.CardProblem);
            Assert.Null(_setup.BackupsProblem);

            switch (fix)
            {
                case "card moved":
                    _setup.SourcePath = _card;
                    break;
                case "backup turned off":
                    _setup.Destinations[1].IsEnabled = false;
                    break;
                default:
                    _setup.Destinations[1].RootPath = CreateDirectory("nas");
                    break;
            }

            Assert.Null(_setup.Destinations[1].Problem);
            Assert.True(_setup.CanCheck());
        });
    }

    // A folder dialog can return the path with a separator at its end.
    [Theory]
    [InlineData("card removed", null)]
    [InlineData("card and backup swapped", null)]
    [InlineData("backup back", "This folder is the card itself. Choose a folder on another drive.")]
    [InlineData("other drive accepted", "This folder is the card itself. Choose a folder on another drive.")]
    public void ACardAtThePathOfABackup_IsCalledNotConnectedOnlyWhileThatIsTrue(string change, string? problem)
    {
        UiThreadSimulator.Run(async () =>
        {
            BackupDestinationViewModel backup = await RefuseCardAtThePathOfTheBackupAsync();

            switch (change)
            {
                case "card removed":
                    Raise(_backup, DriveEventType.Removed);
                    Assert.Equal(string.Empty, _setup.SourcePath);
                    break;
                case "card and backup swapped":
                    Raise(_backup, DriveEventType.Removed);
                    _volumes.Ids["ssd"] = "SSD-1";
                    Raise(_backup, DriveEventType.Inserted);
                    await BackupReadings.WaitAsync(_setup);
                    Assert.Equal(BackupAvailability.Connected, backup.Availability);
                    break;
                case "backup back":
                    _volumes.Ids["ssd"] = "SSD-1";
                    _setup.RefreshBackups();
                    await BackupReadings.WaitAsync(_setup);
                    Assert.Equal(BackupAvailability.Connected, backup.Availability);
                    break;
                default:
                    backup.UseThisDriveCommand.Execute(null);
                    break;
            }

            Assert.Equal(problem, backup.Problem);
        });
    }

    [Fact]
    public void ACardAtThePathOfABackup_StaysAProblemWhenASlowLookFindsTheSame()
    {
        UiThreadSimulator.Run(async () =>
        {
            BackupDestinationViewModel backup = await RefuseCardAtThePathOfTheBackupAsync();
            string? problem = backup.Problem;
            List<(BackupAvailability, string?)> seen = [];
            _setup.AvailabilityChanged += (_, _) => seen.Add((backup.Availability, backup.Problem));

            using ManualResetEventSlim answer = new();
            _volumes.Slow = ("ssd", answer);
            _setup.AvailabilityChanged += (_, _) => answer.Set();
            _setup.RefreshBackups();
            await BackupReadings.WaitAsync(_setup);

            Assert.Equal([(BackupAvailability.Checking, problem), (BackupAvailability.DifferentDrive, problem)], seen);
        });
    }

    // The path of the card stays, because it is a folder on the drive and not the drive itself.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACardFolderAroundAMissingBackup_IsNoProblemOnceTheCardIsGone(bool hasDriveEvent)
    {
        UiThreadSimulator.Run(async () =>
        {
            string photos = CreateDirectory("card/DCIM");
            _setup.AddDestination(Path.Combine(photos, "Backup"));
            _setup.SourcePath = photos;
            await BackupReadings.WaitAsync(_setup);
            await _setup.LatestCardLook;
            Assert.False(_setup.CanCheck());
            Assert.StartsWith("Backup is not connected, and the card is at its path now.", _setup.Destinations[0].Problem);

            if (hasDriveEvent)
            {
                Raise(_card, DriveEventType.Removed);
            }
            else
            {
                Directory.Delete(photos);
                _setup.RefreshBackups();
                await _setup.LatestCardLook;
            }

            Assert.Null(_setup.Destinations[0].Problem);
            Assert.Equal(photos, _setup.SourcePath);
        });
    }

    [Fact]
    public void OnlyTheFirstProblem_IsShownAndTheViewIsAskedToGoThere()
    {
        UiThreadSimulator.Run(() =>
        {
            int requests = 0;
            _setup.ProblemFocusRequested += (_, _) => requests++;
            _setup.GoToProblem();
            Assert.Equal(0, requests);

            Assert.False(_setup.CanCheck());
            _setup.GoToProblem();
            Assert.Equal(1, requests);
            Assert.NotNull(_setup.CardProblem);
            Assert.Null(_setup.BackupsProblem);

            _setup.SourcePath = _card;
            Assert.False(_setup.CanCheck());
            Assert.Equal("Add at least one backup first.", _setup.BackupsProblem);

            _setup.AddDestination(_backup);
            _setup.Destinations[0].IsEnabled = false;
            Assert.False(_setup.CanScanForDuplicates());
            Assert.Equal("Turn on at least one backup first.", _setup.BackupsProblem);

            _setup.Destinations[0].IsEnabled = true;
            Assert.Null(_setup.BackupsProblem);
            Assert.True(_setup.CanScanForDuplicates());
        });
    }

    [Fact]
    public void ChosenFolders_BecomeTheCardAndABackup()
    {
        UiThreadSimulator.Run(async () =>
        {
            _folderPicker.Answer = _card;
            await _setup.BrowseForCardCommand.ExecuteAsync(null);
            Assert.Equal(_card, _setup.SourcePath);

            _folderPicker.Answer = _backup;
            await _setup.BrowseForBackupCommand.ExecuteAsync(null);
            Assert.Equal(_backup, Assert.Single(_setup.Destinations).RootPath);

            await _setup.BrowseForBackupCommand.ExecuteAsync(null);
            Assert.Equal("This folder is already one of your backups.", _setup.BackupsProblem);
        });
    }

    [Fact]
    public void ADialogThatIsClosed_ChangesNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            UseCardAndBackup();
            List<SetupChange> changes = RecordChanges();

            await _setup.BrowseForCardCommand.ExecuteAsync(null);
            await _setup.BrowseForBackupCommand.ExecuteAsync(null);

            Assert.Equal(2, _folderPicker.Titles.Count);
            Assert.Equal(_card, _setup.SourcePath);
            Assert.Empty(changes);
        });
    }

    // The dialog of a Flatpak returns such a path for a folder that the app has no access to.
    [LinuxFact]
    public void AFolderChosenThroughTheDocumentPortal_IsRefusedNextToItsField()
    {
        UiThreadSimulator.Run(async () =>
        {
            _folderPicker.Answer = "/run/user/1000/doc/1a2b3c4d/Photos";
            await _setup.BrowseForBackupCommand.ExecuteAsync(null);
            Assert.StartsWith("Flatpak blocks direct access to 'Photos'.", _setup.BackupsProblem);
            Assert.Empty(_setup.Destinations);

            await _setup.BrowseForCardCommand.ExecuteAsync(null);
            Assert.False(_setup.CanCheck());
            Assert.StartsWith("Flatpak blocks direct access to 'Photos'.", _setup.CardProblem);
        });
    }

    // Each promise is checked against what the engine does: SuperFastMatchingTests and DeepProbeHasherTests.
    [Fact]
    public void ModeOptions_DoNotPromiseMoreThanTheyDo()
    {
        UiThreadSimulator.Run(() =>
        {
            Assert.Equal(
                [
                    (VerificationMode.SuperFast, "Compares names and sizes only"),
                    (VerificationMode.Quick, "Reads the start and end of every file"),
                    (VerificationMode.Deep, "Reads samples throughout every file"),
                    (VerificationMode.Full, "Reads every file completely")
                ],
                _setup.ModeOptions.Select(option => (option.Mode, option.Summary)));
            Assert.Contains("cannot find damage", _setup.ModeOptions[0].Details);
            Assert.Contains("cannot find damage there", _setup.ModeOptions[1].Details);
            Assert.Contains("can miss damage", _setup.ModeOptions[2].Details);

            _setup.SelectedMode = VerificationMode.SuperFast;
            Assert.Equal("Super-Fast", _setup.SelectedModeOption.Name);
        });
    }

    private static object Describe(SetupInputs inputs) => (
        inputs.CardPath,
        string.Join('|', inputs.Backups.Select(backup => $"{backup.RootPath}:{backup.IsEnabled}")),
        inputs.Mode,
        inputs.FileFilter);

    private void UseCardAndBackup()
    {
        _setup.SourcePath = _card;
        _setup.AddDestination(_backup);
    }

    private async Task<BackupDestinationViewModel> RefuseCardAtThePathOfTheBackupAsync()
    {
        _volumes.Ids["ssd"] = "SSD-1";
        _setup.AddDestination(_backup);
        BackupDestinationViewModel backup = _setup.Destinations[0];
        await BackupReadings.WaitAsync(_setup);
        _volumes.Ids["ssd"] = "CARD-1";
        Raise(_backup, DriveEventType.Inserted);
        await BackupReadings.WaitAsync(_setup);
        _setup.SourcePath = _backup + Path.DirectorySeparatorChar;

        Assert.False(_setup.CanCheck());

        Assert.Equal(
            "ssd is not connected, and the card is at its path now. Clear the checkbox of ssd to check the card without it.",
            backup.Problem);
        return backup;
    }

    private List<SetupChange> RecordChanges()
    {
        List<SetupChange> changes = [];
        _setup.InputsChanged += (_, change) => changes.Add(change);
        return changes;
    }

    private void Raise(string drivePath, DriveEventType eventType)
    {
        _drives.Raise(drivePath, eventType);
        Dispatcher.CurrentDispatcher.RunJobs();
    }

    private string CreateDirectory(string name) => Directory.CreateDirectory(Path.Combine(_rootDir, name)).FullName;
}
