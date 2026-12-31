using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ParityProof.Core.Interfaces;

namespace ParityProof.App.ViewModels;

/// <summary>
/// Shows the save dialog of the system above a window.
/// </summary>
internal sealed class ReportFilePicker(TopLevel owner) : IReportFilePicker
{
    public async Task<string?> PickReportFileAsync(IReportGenerator generator)
    {
        IStorageFile? file = await owner.StorageProvider.SaveFilePickerAsync(CreateOptions(generator, DateTime.UtcNow));
        return file?.Path.LocalPath;
    }

    internal static FilePickerSaveOptions CreateOptions(IReportGenerator generator, DateTime utcNow) => new()
    {
        Title = $"Save {generator.DisplayName}",
        DefaultExtension = generator.FileExtension.TrimStart('.'),
        SuggestedFileName = $"ParityProof_Audit_{utcNow:yyyyMMdd_HHmm}",
        FileTypeChoices = [new FilePickerFileType(generator.DisplayName) { Patterns = [$"*{generator.FileExtension}"] }]
    };
}
