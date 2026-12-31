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
        while (!viewModel.LatestCardLook.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal("Do not format this card", viewModel.Verdict.Headline);
        Assert.Equal(2, viewModel.Destinations.Count);
        Assert.Equal(
            [FileOverallStatus.Corrupt, FileOverallStatus.Missing, FileOverallStatus.Partial, FileOverallStatus.Verified],
            viewModel.FilteredItems.Select(item => item.OverallStatus).Distinct());
        Assert.False(viewModel.HasNotice);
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
    public void RunningApp_DoesNotShowThePreviewResults()
    {
        MainWindow window = new();

        Assert.Null(window.DataContext);
    }
}
