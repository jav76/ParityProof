using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ParityProof.App.Operations;
using ParityProof.Core.Models;

namespace ParityProof.App.ViewModels;

/// <summary>
/// The problems that are listed while a check runs. They are replaced by all files at its end, and cleared together
/// with every other result.
/// </summary>
public sealed partial class MainViewModel
{
    // Every new row takes a moment, most of all in a sorted list. This many at once do not hold up the window.
    private const int MAX_ROWS_AT_ONCE = 25;

    // Longer than the table needs to draw the new rows. Otherwise the next ones would come before the user's input.
    private static readonly TimeSpan _pauseBetweenRows = TimeSpan.FromMilliseconds(100);

    private bool _isListingProblems;

    /// <summary>
    /// The list has only the problems that were found so far.
    /// </summary>
    public bool IsFileListLive => LastVerificationSummary is null && AllItems.Count > 0;

    public string LiveFileListText =>
        $"Problems found so far{ListLimitText}. The check is not finished. All files are listed at the end.";

    private string LiveFilterDetail => $"Until the check ends, only problems are listed{ListLimitText}.";

    private string ListLimitText => Run.LiveResults?.AreProblemsLeftOut == true
        ? $", at most {LiveResults.MAX_LISTED_PER_STATUS} of each status"
        : string.Empty;

    // Lists everything that was found, a few rows at a time. One is enough, because it sees what is found meanwhile.
    private async Task ListNewProblemsAsync()
    {
        if (_isListingProblems)
        {
            return;
        }

        _isListingProblems = true;
        while (ListSomeProblems())
        {
            await Task.Delay(_pauseBetweenRows).ConfigureAwait(true);
        }

        _isListingProblems = false;
    }

    // One by one, because the list then keeps its selection, its scroll position and its sort order.
    private bool ListSomeProblems()
    {
        // The files of a finished check are never mixed with others.
        if (LastVerificationSummary is not null || Run.LiveResults is not { } results)
        {
            return false;
        }

        IReadOnlyList<VerificationResultItem> problems = results.TakeNewProblems(MAX_ROWS_AT_ONCE);
        if (problems.Count > 0)
        {
            CheckedBackups = results.Backups;
            List<MediaItemViewModel> items = CreateItems(problems, results.Backups);
            items.ForEach(AllItems.Add);
            foreach (MediaItemViewModel item in _fileFilter.Apply(items))
            {
                FilteredItems.Add(item);
            }
        }

        // Also without new rows, because more problems can have been left out.
        NotifyFileListChanged();
        return problems.Count == MAX_ROWS_AT_ONCE;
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
        if (_isReplacingResults)
        {
            return;
        }

        OnPropertyChanged(nameof(IsFileListEmpty));
        OnPropertyChanged(nameof(AreFileToolsShown));
        OnPropertyChanged(nameof(AreAllFilesHiddenByFilter));
        OnPropertyChanged(nameof(HiddenFilesDetail));
        OnPropertyChanged(nameof(IsFileListLive));
        OnPropertyChanged(nameof(LiveFileListText));
    }
}
