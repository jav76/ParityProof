using System;
using System.Collections;
using ParityProof.App.ViewModels;

namespace ParityProof.App.Controls;

/// <summary>
/// The sort orders of the file list. Sorting by <see cref="Avalonia.Controls.DataGridColumn.SortMemberPath"/> needs
/// reflection, which does not work in native builds.
/// </summary>
public sealed class FileComparer : IComparer
{
    private readonly Comparison<MediaItemViewModel> _compare;

    private FileComparer(Comparison<MediaItemViewModel> compare)
    {
        _compare = compare;
    }

    public static FileComparer Name { get; } =
        new((x, y) => string.Compare(x.FileName, y.FileName, StringComparison.CurrentCulture));

    public static FileComparer Size { get; } = new((x, y) => x.FileLength.CompareTo(y.FileLength));

    /// <summary>
    /// Puts the most serious problems first.
    /// </summary>
    public static FileComparer Status { get; } =
        new((x, y) => x.StatusKind.GetProblemRank().CompareTo(y.StatusKind.GetProblemRank()));

    public static FileComparer Folder { get; } =
        new((x, y) => string.Compare(x.Folder, y.Folder, StringComparison.CurrentCulture));

    public int Compare(object? x, object? y) => _compare((MediaItemViewModel)x!, (MediaItemViewModel)y!);
}
