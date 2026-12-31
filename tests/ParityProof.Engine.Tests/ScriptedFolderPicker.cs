using System.Collections.Generic;
using System.Threading.Tasks;
using ParityProof.App.ViewModels;

namespace ParityProof.Engine.Tests;

/// <summary>
/// Answers at once with the folder that the test has set. The window tests use it too.
/// </summary>
internal sealed class ScriptedFolderPicker : IFolderPicker
{
    /// <summary>
    /// Null when the user closes the dialog without choosing a folder.
    /// </summary>
    public string? Answer { get; set; }

    public List<string> Titles { get; } = [];

    public Task<string?> PickFolderAsync(string title)
    {
        Titles.Add(title);
        return Task.FromResult(Answer);
    }
}
