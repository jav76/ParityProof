using System.Collections.Generic;
using System.Linq;
using ParityProof.App.Operations;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// The problems that are listed while a check runs. They are replaced by all files at its end, and cleared together
/// with every other result.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>
    /// The list has only the problems that were found so far.
    /// </summary>
    public bool IsFileListLive => LastVerificationSummary is null && AllItems.Count > 0;

    public string LiveFileListText => AllItems.Count < LiveResults.MAX_LISTED_PROBLEMS
        ? "Problems found so far. The check is not finished. All files are listed at the end."
        : $"The first {LiveResults.MAX_LISTED_PROBLEMS} problems. The check is not finished. All files are listed at the end.";

    // One by one, because the list then keeps its selection, its scroll position and its sort order.
    private void ListNewProblems()
    {
        // The files of a finished check are never mixed with others.
        if (LastVerificationSummary is not null || Run.LiveResults is not { } results)
        {
            return;
        }

        IReadOnlyList<VerificationResultItem> problems = results.TakeNewProblems();
        if (problems.Count == 0)
        {
            return;
        }

        CheckedBackups = results.Backups;
        List<MediaItemViewModel> items = CreateItems(problems, results.Backups);
        items.ForEach(AllItems.Add);
        foreach (MediaItemViewModel item in _fileFilter.Apply(items))
        {
            FilteredItems.Add(item);
        }

        NotifyFileListChanged();
    }

    private static List<MediaItemViewModel> CreateItems(
        IReadOnlyList<VerificationResultItem> files,
        IReadOnlyList<BackupDestination> backups)
    {
        Dictionary<string, string> names = backups.ToDictionary(backup => backup.Id, backup => backup.Name);
        return files.Select(file => new MediaItemViewModel(file, names)).ToList();
    }

    private void NotifyFileListChanged()
    {
        OnPropertyChanged(nameof(IsFileListEmpty));
        OnPropertyChanged(nameof(AreFileToolsShown));
        OnPropertyChanged(nameof(AreAllFilesHiddenByFilter));
        OnPropertyChanged(nameof(HiddenFilesDetail));
        OnPropertyChanged(nameof(IsFileListLive));
        OnPropertyChanged(nameof(LiveFileListText));
    }
}
