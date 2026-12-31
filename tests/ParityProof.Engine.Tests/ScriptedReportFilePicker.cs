using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;
using ParityProof.Core.Interfaces;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Answers at once with the file that the test has set. The window tests use it too.
/// </summary>
internal sealed class ScriptedReportFilePicker : IReportFilePicker
{
    /// <summary>
    /// Null when the user closes the dialog without choosing a file.
    /// </summary>
    public string? Answer { get; set; }

    /// <summary>
    /// What happens while the dialog is open.
    /// </summary>
    public Func<Task>? OnOpen { get; set; }

    public List<string> Extensions { get; } = [];

    public async Task<string?> PickReportFileAsync(IReportGenerator generator)
    {
        Extensions.Add(generator.FileExtension);
        if (OnOpen is not null)
        {
            await OnOpen();
        }

        return Answer;
    }
}
