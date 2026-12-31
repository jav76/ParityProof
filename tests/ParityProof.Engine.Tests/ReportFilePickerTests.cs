using System;
using Avalonia.Platform.Storage;
using ParityProof.App.ViewModels;
using ParityProof.Engine.Reporting;
using Xunit;

namespace ParityProof.Engine.Tests;

public sealed class ReportFilePickerTests
{
    [Fact]
    public void Dialog_SuggestsANameWithTheTimeAndOnlyTheChosenFormat()
    {
        FilePickerSaveOptions options = ReportFilePicker.CreateOptions(
            new CsvReportGenerator(),
            new DateTime(2026, 3, 9, 7, 5, 0, DateTimeKind.Utc));

        Assert.Equal("ParityProof_Audit_20260309_0705", options.SuggestedFileName);
        Assert.Equal("csv", options.DefaultExtension);
        Assert.Equal("Save CSV Spreadsheet", options.Title);
        FilePickerFileType type = Assert.Single(options.FileTypeChoices!);
        Assert.Equal(["*.csv"], type.Patterns);
    }
}
