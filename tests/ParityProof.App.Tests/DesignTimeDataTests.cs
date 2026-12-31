using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ParityProof.App.ViewModels;
using ParityProof.App.Views;
using ParityProof.Core.Enums;
using Xunit;

namespace ParityProof.App.Tests;

public sealed class DesignTimeDataTests
{
    [AvaloniaFact]
    public void Preview_ShowsResultsWithEveryStatus()
    {
        using MainViewModel viewModel = DesignTimeData.MainViewModel;
        while (!viewModel.Setup.LatestCardLook.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("Do not format this card", viewModel.Verdict.Headline);
        Assert.Equal(2, viewModel.Setup.Destinations.Count);
        Assert.Equal(
            [FileOverallStatus.Corrupt, FileOverallStatus.Missing, FileOverallStatus.Partial, FileOverallStatus.Verified],
            viewModel.FilteredItems.Select(item => item.OverallStatus).Distinct());
        Assert.False(viewModel.HasNotice);
    }

    [AvaloniaTheory]
    [InlineData(nameof(DesignTimeData.Scanning), "Looking for files")]
    [InlineData(nameof(DesignTimeData.Running), "Checking 412 of 1,169 files")]
    [InlineData(nameof(DesignTimeData.Pausing), "Checking 412 of 1,169 files")]
    [InlineData(nameof(DesignTimeData.Paused), "Check paused")]
    [InlineData(nameof(DesignTimeData.Cancelling), "Cancelling the check")]
    [InlineData(nameof(DesignTimeData.Copying), "Copying 12 of 177 files")]
    public void RunPreview_ShowsTheOperation(string state, string headline)
    {
        MainViewModel viewModel = (MainViewModel)typeof(DesignTimeData).GetProperty(state)!.GetValue(null)!;

        Assert.True(viewModel.IsOperationActive);
        Assert.Equal(headline, viewModel.Run.Display.Headline);
        Assert.Equal(3, viewModel.Run.Drives.Count);
    }

    [AvaloniaFact]
    public void InspectorPreview_ShowsACorruptFile()
    {
        using InspectorViewModel inspector = DesignTimeData.Inspector;

        Assert.Equal(FileOverallStatus.Corrupt, inspector.Item?.OverallStatus);
        Assert.True(inspector.Metadata.HasExif);
        Assert.Equal(InspectorState.NoPreview, inspector.State);
    }

    [AvaloniaFact]
    public void SetupPreview_ShowsACardAndTwoBackups()
    {
        using SetupViewModel setup = DesignTimeData.Setup;

        Assert.Equal("/media/EOS_DIGITAL", setup.SourcePath);
        Assert.Equal(["Studio SSD", "Travel drive"], setup.Destinations.Select(backup => backup.Name));
    }

    [AvaloniaFact]
    public void RunningApp_DoesNotShowThePreviewResults()
    {
        MainWindow window = new();

        Assert.Null(window.DataContext);
    }
}
