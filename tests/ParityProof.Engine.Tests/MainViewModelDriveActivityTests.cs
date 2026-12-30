using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ParityProof.App.Operations;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Interfaces;
using ParityProof.Core.Models;
using ParityProof.Core.Threading;
using ParityProof.Engine.Matching;
using ParityProof.Engine.Transfer;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelDriveActivityTests
{
    [Fact]
    public void Verifying_ShowsTheMeasuredSpeedOfEachDrive()
    {
        RunWithScriptedVerification(async (vm, report) =>
        {
            await report(Report(
                Card("COMPLETE", "HASHING", speed: 206.3),
                Backup("ssd", "Field SSD", "COMPLETE", "VERIFYING", speed: 181.7),
                Backup("nas", "Studio NAS", "COMPLETE", "VERIFYING", speed: 0.0)));

            Assert.Equal(
                new[]
                {
                    ("Card", "Reading", "206.3 MB/s"),
                    ("Field SSD", "Checking", "181.7 MB/s"),
                    ("Studio NAS", "Checking", "0.0 MB/s")
                },
                Rows(vm));
        });
    }

    [Fact]
    public void BackupsScannedAtTheSameTime_KeepTheirOwnRows()
    {
        RunWithScriptedVerification(async (vm, report) =>
        {
            await report(Report(null, Backup("ssd", "Field SSD", "SCANNING", "PENDING", files: 1200, speed: 900)));
            await report(Report(null, Backup("nas", "Studio NAS", "SCANNING", "PENDING", files: 40, speed: 20)));

            Assert.Equal(
                new[]
                {
                    ("Field SSD", "Scanning, 1,200 files found", string.Empty),
                    ("Studio NAS", "Scanning, 40 files found", string.Empty)
                },
                Rows(vm));
        });
    }

    [Fact]
    public void StageWithoutDriveMeasurements_DropsTheOldRows()
    {
        RunWithScriptedVerification(async (vm, report) =>
        {
            await report(Report(
                Card("COMPLETE", "HASHING", speed: 206.3),
                Backup("ssd", "Field SSD", "COMPLETE", "VERIFYING", speed: 181.7)));

            await report(Report(null) with { TotalFiles = 12 });

            Assert.Empty(vm.DriveActivities);
            Assert.False(vm.HasDriveActivity);
        });
    }

    // The duplicate analyzer reports each file as already complete, so its values are not progress.
    [Fact]
    public void Verifying_NeverShowsACurrentFileBar()
    {
        RunWithScriptedVerification(async (vm, report) =>
        {
            await report(Report(null) with { CurrentFileBytes = 5000, CurrentFileProcessedBytes = 5000 });

            Assert.False(vm.HasCurrentFileProgress);
        });
    }

    [Fact]
    public void Copying_ShowsTheCurrentFileBarUntilTheCopyEnds()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0001.JPG");
            vm.SourcePath = harness.CardDir;
            vm.AddDestination(harness.BackupDir);
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.False(vm.HasCurrentFileProgress);

            bool wasShown = false;
            vm.PropertyChanged += (_, _) => wasShown |= vm.HasCurrentFileProgress;
            await vm.CopyMissingCommand.ExecuteAsync(null);

            Assert.True(wasShown);
            Assert.False(vm.HasCurrentFileProgress);
        });
    }

    // The copier has one speed for the whole batch, so repeating it per drive would invent a measurement.
    [Fact]
    public void Copying_ShowsNoPerDriveSpeed()
    {
        DriveActivityViewModel card = new("card", "Card");
        card.Update(new DriveReading("card", "Card", "COMPLETE", 1169, "READING", 90));
        DriveActivityViewModel backup = new("ssd", "Field SSD");
        backup.Update(new DriveReading("ssd", "Field SSD", "COMPLETE", 1169, "WRITING", 90));

        Assert.Equal(("Reading", string.Empty), (card.ActivityText, card.SpeedText));
        Assert.Equal(("Writing", string.Empty), (backup.ActivityText, backup.SpeedText));
    }

    [Fact]
    public void StartingAnotherOperation_ClearsRowsFromTheLastOne()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;

            // Reports are posted to the UI thread, so a short run can return before its last ones are applied.
            await Task.Yield();
            Assert.NotEmpty(vm.DriveActivities);

            harness.DuplicateAudit.Gate.Close();
            Task scan = vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.Empty(vm.DriveActivities);

            harness.DuplicateAudit.Gate.Open();
            await scan;
        });
    }

    private static (string Name, string Activity, string Speed)[] Rows(MainViewModel vm) =>
        vm.DriveActivities.Select(row => (row.Name, row.ActivityText, row.SpeedText)).ToArray();

    private static VerificationProgress Report(SourceTelemetryInfo? card, params DestinationTelemetryInfo[] backups) => new(
        CurrentFile: "DCIM/IMG_0001.JPG",
        ProcessedFiles: 0,
        TotalFiles: 0,
        ProcessedBytes: 0,
        TotalBytes: 0,
        Phase: "Scripted",
        SourceTelemetry: card,
        DestinationTelemetries: backups);

    private static SourceTelemetryInfo Card(string scanStatus, string hashStatus, double speed) => new(
        Path: "/media/card",
        ScanStatus: scanStatus,
        ScanFilesCount: 1169,
        ScanBytesCount: 1,
        ScanSpeed: 0,
        IndexStatus: "INDEXED",
        HashStatus: hashStatus,
        Percentage: 33,
        ProcessedBytes: 1,
        TotalBytes: 3,
        SpeedMbPerSec: speed);

    private static DestinationTelemetryInfo Backup(
        string id,
        string name,
        string scanStatus,
        string verifyStatus,
        double speed,
        int files = 1169) => new(
        DestinationId: id,
        DestinationName: name,
        RootPath: "/mnt/" + id,
        ScanStatus: scanStatus,
        ScanFilesCount: files,
        ScanBytesCount: 1,
        ScanSpeed: 0,
        IndexStatus: "INDEXED",
        VerifyStatus: verifyStatus,
        Percentage: 33,
        VerifiedFiles: 1,
        TotalFiles: 3,
        BytesRead: 1,
        SpeedMbPerSec: speed,
        StatusText: "engine text");

    private static void RunWithScriptedVerification(Func<MainViewModel, Func<VerificationProgress, Task>, Task> script)
    {
        UiThreadSimulator.Run(async () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "ParityProof_DriveActivity_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "card"));
            Directory.CreateDirectory(Path.Combine(root, "backup"));
            try
            {
                HeldVerificationEngine engine = new();
                using MainViewModel vm = new(engine, new DuplicateAnalyzer(), new MediaCopier());
                vm.SourcePath = Path.Combine(root, "card");
                vm.AddDestination(Path.Combine(root, "backup"));
                Task run = vm.VerifyCommand.ExecuteAsync(null);
                IProgress<VerificationProgress> progress = await engine.Started;

                await script(vm, async report =>
                {
                    progress.Report(report);

                    // Reports are posted to the UI thread; yielding there lets this one be applied first.
                    await Task.Yield();
                });

                vm.ConfirmCancelCommand.Execute(null);
                await run;
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        });
    }

    private sealed class HeldVerificationEngine : IVerificationEngine
    {
        private readonly TaskCompletionSource<IProgress<VerificationProgress>> _started =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<IProgress<VerificationProgress>> Started => _started.Task;

        public async Task<(VerificationSummary Summary, IReadOnlyList<VerificationResultItem> Results)> VerifyAsync(
            string sourcePath,
            IReadOnlyList<BackupDestination> destinations,
            VerificationMode mode,
            FilterPreset filterPreset,
            IProgress<VerificationProgress>? progress = null,
            CancellationToken cancellationToken = default,
            PauseToken pauseToken = default,
            bool scanDuplicates = false)
        {
            _started.SetResult(progress!);
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("The scripted verification only ends by being cancelled.");
        }
    }
}
