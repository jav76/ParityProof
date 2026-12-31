using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Enums;
using ParityProof.Core.Models;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class MainViewModelExportStateTests
{
    [Fact]
    public void ExportReport_BeforeAnyVerification_IsRefused()
    {
        using VerdictTestHarness harness = new();

        Assert.False(harness.ViewModel.ExportReportCommand.CanExecute("html"));
    }

    [FolderPermissionTheory]
    [InlineData("html")]
    [InlineData("csv")]
    [InlineData("json")]
    [UnsupportedOSPlatform("windows")]
    public void ExportReport_WhenNothingOnTheCardCouldBeRead_IsOffered(string format)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            UnixFileMode access = File.GetUnixFileMode(harness.CardDir);
            File.SetUnixFileMode(harness.CardDir, UnixFileMode.None);

            await vm.VerifyCommand.ExecuteAsync(null);
            File.SetUnixFileMode(harness.CardDir, access);

            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            Assert.Empty(vm.AllItems);
            Assert.True(vm.ExportReportCommand.CanExecute(format));
        });
    }

    [Fact]
    public void ExportReportCommand_RaisesCanExecuteChanged_WhenVerdictIsSetAndInvalidated()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            List<bool> observedCanExecute = new();
            vm.ExportReportCommand.CanExecuteChanged += (_, _) =>
                observedCanExecute.Add(vm.ExportReportCommand.CanExecute("html"));

            await harness.VerifySafeCardAsync();

            Assert.NotEmpty(observedCanExecute);
            Assert.True(observedCanExecute[^1]);

            observedCanExecute.Clear();
            vm.Setup.SourcePath = harness.CreateDirectory("CARD_B");

            Assert.NotEmpty(observedCanExecute);
            Assert.False(observedCanExecute[^1]);
        });
    }

    [Fact]
    public void ExportReport_WhileReverifyRunsAndAfterItIsCancelled_IsRefused()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");

            harness.Engine.Gate.Close();
            Task run = vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(vm.IsOperationActive);
            Assert.False(vm.ExportReportCommand.CanExecute("html"));
            Assert.Null(vm.LastVerificationSummary);

            vm.ConfirmCancelCommand.Execute(null);
            await run;

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Info, "Verification cancelled by user.");
            harness.AssertVerdictCleared();
        });
    }

    [Fact]
    public void ExportReport_AfterFailedReverify_IsRefused()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");

            harness.Engine.Gate.FailureToThrow = new IOException("Backup destination went offline");
            await vm.VerifyCommand.ExecuteAsync(null);

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Verification failed: ");
            harness.AssertVerdictCleared();
        });
    }

    // The results are kept so the copy can be repeated, but a report would state the withdrawn verdict as current.
    [Theory]
    [InlineData("cancel")]
    [InlineData("fail")]
    public void ExportReport_AfterAStoppedCopy_IsRefusedUntilTheNextVerification(string outcome)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.AddDestination(harness.CreateDirectory("BACKUP_B"));
            await vm.VerifyCommand.ExecuteAsync(null);
            Assert.Equal(SafetyVerdictKind.Partial, vm.Verdict.Kind);
            Assert.True(vm.ExportReportCommand.CanExecute("html"));
            bool? announcedCanExecute = null;
            vm.ExportReportCommand.CanExecuteChanged += (_, _) =>
                announcedCanExecute = vm.ExportReportCommand.CanExecute("html");

            if (outcome == "cancel")
            {
                harness.Copier.Gate.Close();
                Task copy = vm.CopyMissingCommand.ExecuteAsync(null);
                vm.ConfirmCancelCommand.Execute(null);
                await copy;
            }
            else
            {
                harness.Copier.Gate.FailureToThrow = new IOException("Drive went offline");
                await vm.CopyMissingCommand.ExecuteAsync(null);
            }

            Assert.Equal(SafetyVerdictKind.InputsChanged, vm.Verdict.Kind);
            Assert.True(vm.CanStartCopy);
            Assert.False(vm.ExportReportCommand.CanExecute("html"));
            Assert.False(vm.ExportReportCommand.CanExecute("csv"));
            Assert.False(vm.ExportReportCommand.CanExecute("json"));
            Assert.False(announcedCanExecute);

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.Equal(SafetyVerdictKind.Partial, vm.Verdict.Kind);
            Assert.True(vm.ExportReportCommand.CanExecute("html"));
            Assert.True(announcedCanExecute);
        });
    }

    [Fact]
    public void ExportReport_WhileDuplicateAuditRuns_IsRefusedUntilItFinishes()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            List<bool> observedCanExecute = new();
            vm.ExportReportCommand.CanExecuteChanged += (_, _) =>
                observedCanExecute.Add(vm.ExportReportCommand.CanExecute("html"));

            harness.DuplicateAudit.Gate.Close();
            Task run = vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.True(vm.IsOperationActive);
            Assert.NotNull(vm.LastVerificationSummary);
            Assert.False(vm.ExportReportCommand.CanExecute("html"));
            Assert.NotEmpty(observedCanExecute);
            Assert.False(observedCanExecute[^1]);

            harness.DuplicateAudit.Gate.Open();
            await run;

            Assert.False(vm.IsOperationActive);
            Assert.True(vm.ExportReportCommand.CanExecute("html"));
            Assert.True(observedCanExecute[^1]);
        });
    }

    [Theory]
    [InlineData("html", ".html", "<!DOCTYPE html>")]
    [InlineData("csv", ".csv", "IMG_0001.JPG")]
    [InlineData("json", ".json", "{")]
    public void ExportReport_SavesTheChosenFormatInTheChosenFile(string format, string extension, string expectedText)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            string path = Path.Combine(harness.CreateDirectory("reports"), "My report" + extension);
            harness.ReportFilePicker.Answer = path;

            await harness.ViewModel.ExportReportCommand.ExecuteAsync(format);

            Assert.Equal([extension], harness.ReportFilePicker.Extensions);
            Assert.Contains(expectedText, File.ReadAllText(path));
            Assert.Equal(path, harness.ViewModel.LastExportedReportPath);
        });
    }

    [Fact]
    public void ExportReport_WhenNoFileIsChosen_ChangesNothing()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            Notice? notice = vm.Notice;

            await vm.ExportReportCommand.ExecuteAsync("html");

            Assert.Equal([".html"], harness.ReportFilePicker.Extensions);
            Assert.Same(notice, vm.Notice);
            Assert.False(vm.HasExportedReport);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    // The report would state a verdict that no longer applies.
    [Theory]
    [InlineData("other card")]
    [InlineData("new check")]
    public void ExportReport_WhenTheResultsChangeWhileTheDialogIsOpen_SavesNothing(string change)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            string path = Path.Combine(harness.CreateDirectory("reports"), "report.html");
            string otherCard = harness.CreateDirectory("CARD_B");
            harness.ReportFilePicker.Answer = path;
            harness.ReportFilePicker.OnOpen = async () =>
            {
                if (change == "other card")
                {
                    vm.Setup.SourcePath = otherCard;
                    return;
                }

                harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");
                await vm.VerifyCommand.ExecuteAsync(null);
                Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
            };

            await vm.ExportReportCommand.ExecuteAsync("html");

            Assert.False(File.Exists(path));
            Assert.False(vm.HasExportedReport);
            VerdictTestHarness.AssertNotice(
                vm,
                NoticeSeverity.Warning,
                "Verification results changed before the report was saved. Check again, then export.");
        });
    }

    [Fact]
    public void SavedReport_IsAnnouncedWithAnActionThatOpensIt()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            string path = Path.Combine(harness.CreateDirectory("reports"), "report.csv");
            harness.ReportFilePicker.Answer = path;
            await vm.ExportReportCommand.ExecuteAsync("csv");

            Assert.True(File.Exists(path));
            Assert.Equal(
                new Notice(
                    NoticeSeverity.Info,
                    $"Audit report exported to: {path}",
                    "Open report",
                    vm.OpenLastReportCommand),
                vm.Notice);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void ReportThatCannotBeSaved_IsAnErrorAndKeepsTheVerdict()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            string folderInTheWay = harness.CreateDirectory("report.csv");

            harness.ReportFilePicker.Answer = folderInTheWay;
            await vm.ExportReportCommand.ExecuteAsync("csv");

            VerdictTestHarness.AssertNotice(vm, NoticeSeverity.Error, "Export failed: ");
            Assert.False(vm.HasExportedReport);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
        });
    }

    [Theory]
    [InlineData(true, NoticeSeverity.Info)]
    [InlineData(false, NoticeSeverity.Error)]
    public void SavedReport_ReplacesOnlyAProblemThatWasThereBefore(bool isEarlierProblem, NoticeSeverity expected)
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            Notice problem = new(NoticeSeverity.Error, "Verification failed: Drive went offline");
            if (isEarlierProblem)
            {
                vm.Notice = problem;
            }
            else
            {
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.LastExportedReportPath))
                    {
                        vm.Notice = problem;
                    }
                };
            }

            string path = Path.Combine(harness.CreateDirectory("reports"), "report.csv");
            harness.ReportFilePicker.Answer = path;
            await vm.ExportReportCommand.ExecuteAsync("csv");

            Assert.Equal(expected, vm.Notice?.Severity);
        });
    }

    [Fact]
    public void ExportReport_AfterNoMediaVerdict_IsRefused()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            MainViewModel vm = harness.ViewModel;
            vm.Setup.SourcePath = harness.CardDir;
            vm.Setup.AddDestination(harness.BackupDir);

            await vm.VerifyCommand.ExecuteAsync(null);

            VerificationSummary? summary = vm.LastVerificationSummary;
            Assert.NotNull(summary);
            Assert.Equal(OverallSafetyStatus.NoMediaFound, summary.SafetyStatus);
            Assert.False(vm.ExportReportCommand.CanExecute("html"));
        });
    }

    [Fact]
    public void ExportReport_AfterCompletedReverify_UsesNewSummary()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            harness.WritePhoto(harness.CardDir, "IMG_0002.JPG");

            await vm.VerifyCommand.ExecuteAsync(null);

            Assert.True(vm.ExportReportCommand.CanExecute("html"));
            VerificationSummary? summary = vm.LastVerificationSummary;
            Assert.NotNull(summary);
            Assert.Equal(2, summary.TotalFiles);
            Assert.Equal(OverallSafetyStatus.UnsafeToFormat, summary.SafetyStatus);
            Assert.Equal(SafetyVerdictKind.Unsafe, vm.Verdict.Kind);
        });
    }

    [Fact]
    public void DuplicateAudit_AfterVerification_ExportSnapshotMatchesDuplicatesTab()
    {
        UiThreadSimulator.Run(async () =>
        {
            using VerdictTestHarness harness = new();
            await harness.VerifySafeCardAsync();
            MainViewModel vm = harness.ViewModel;
            Assert.Null(vm.LastVerificationSummary?.DuplicateAnalysis);
            File.Copy(
                Path.Combine(harness.BackupDir, "IMG_0001.JPG"),
                Path.Combine(harness.BackupDir, "IMG_0001_copy.JPG"));

            await vm.ScanDuplicatesCommand.ExecuteAsync(null);

            Assert.Equal(DuplicateState.HasGroups, vm.DuplicateState);
            DuplicateAnalysisResult? exported = vm.LastVerificationSummary?.DuplicateAnalysis;
            Assert.NotNull(exported);
            Assert.Equal(vm.AllDuplicateGroups.Count, exported.Groups.Count);
            Assert.Equal(vm.DuplicateFilesCount, exported.TotalDuplicateCopies);
            Assert.Equal(SafetyVerdictKind.Safe, vm.Verdict.Kind);
            Assert.True(vm.ExportReportCommand.CanExecute("html"));
        });
    }
}
