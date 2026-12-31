using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;

namespace ParityProof.App.Controls;

/// <summary>
/// The table of files, with one more column for each backup of the last check.
/// </summary>
public sealed class FileTable : DataGrid
{
    private const double LABELED_COLUMN_WIDTH = 108;
    private const double MARK_COLUMN_WIDTH = 39;

    public static readonly StyledProperty<IReadOnlyList<BackupDestination>?> BackupsProperty =
        AvaloniaProperty.Register<FileTable, IReadOnlyList<BackupDestination>?>(nameof(Backups));

    public static readonly StyledProperty<bool> ShowBackupsProperty =
        AvaloniaProperty.Register<FileTable, bool>(nameof(ShowBackups), defaultValue: true);

    private readonly List<DataGridColumn> _backupColumns = new();
    private IReadOnlyList<BackupDestination> _backupsOfColumns = [];
    private double _backupColumnWidth = LABELED_COLUMN_WIDTH;

    public FileTable()
    {
        Columns.CollectionChanged += OnColumnsChanged;
    }

    /// <summary>
    /// The backups that the shown results are about, in the order of their columns.
    /// </summary>
    public IReadOnlyList<BackupDestination>? Backups
    {
        get => GetValue(BackupsProperty);
        set => SetValue(BackupsProperty, value);
    }

    public bool ShowBackups
    {
        get => GetValue(ShowBackupsProperty);
        set => SetValue(ShowBackupsProperty, value);
    }

    /// <summary>
    /// The number of columns before the first backup.
    /// </summary>
    public int FirstBackupColumn { get; set; }

    protected override Type StyleKeyOverride => typeof(DataGrid);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == BackupsProperty)
        {
            UpdateBackupColumns();
        }
        else if (change.Property == ShowBackupsProperty)
        {
            UpdateBackupColumnVisibility();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        FitBackupColumns(availableSize.Width);
        return base.MeasureOverride(availableSize);
    }

    // Template columns copy nothing on their own.
    protected override void OnCopyingRowClipboardContent(DataGridRowClipboardEventArgs e)
    {
        for (int index = 0; index < e.ClipboardRowContent.Count; index++)
        {
            DataGridClipboardCellContent cell = e.ClipboardRowContent[index];
            if (cell.Column.CustomSortComparer is BackupStatusComparer backup && cell.Item is MediaItemViewModel file)
            {
                e.ClipboardRowContent[index] = new(cell.Item, cell.Column, backup.GetStatus(file));
            }
        }

        base.OnCopyingRowClipboardContent(e);
    }

    private void OnColumnsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (DataGridColumn column in e.NewItems?.OfType<DataGridColumn>() ?? [])
        {
            // Without a value, the table looks for a sortable property by reflection. That finds nothing in native builds.
            column.CanUserSort = column.CustomSortComparer is not null;
            column.PropertyChanged += OnColumnPropertyChanged;
        }

        foreach (DataGridColumn column in e.OldItems?.OfType<DataGridColumn>() ?? [])
        {
            column.PropertyChanged -= OnColumnPropertyChanged;
        }
    }

    private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == DataGridColumn.IsVisibleProperty)
        {
            FitBackupColumns(Bounds.Width);
        }
    }

    // New columns need a new list view, and the old one keeps listening to the files as long as they exist. So columns are
    // only hidden while there are no results, and used again for the same backups.
    private void UpdateBackupColumns()
    {
        IReadOnlyList<BackupDestination> backups = Backups ?? [];
        if (backups.Count > 0 && !backups.SequenceEqual(_backupsOfColumns))
        {
            ReplaceBackupColumns(backups);
        }
        else if (CollectionView is { } view)
        {
            view.SortDescriptions.RemoveAll(view.SortDescriptions.Where(IsBackupSort).ToArray());
        }

        UpdateBackupColumnVisibility();
    }

    private void UpdateBackupColumnVisibility()
    {
        bool isVisible = ShowBackups && Backups is { Count: > 0 };
        _backupColumns.ForEach(column => column.IsVisible = isVisible);
    }

    private static bool IsBackupSort(DataGridSortDescription description) =>
        (description as DataGridComparerSortDescription)?.SourceComparer is BackupStatusComparer;

    private void ReplaceBackupColumns(IReadOnlyList<BackupDestination> backups)
    {
        // The table keeps old rows to use them again. While it has no files, it does not give those rows a cell for a
        // new column, and then fails when files arrive. Setting the files again drops the old rows, but also the sort
        // order.
        IEnumerable? files = ItemsSource;
        DataGridSortDescription[] otherSortDescriptions = (CollectionView?.SortDescriptions ?? [])
            .Where(description => !IsBackupSort(description))
            .ToArray();
        SetCurrentValue(ItemsSourceProperty, null);

        _backupColumns.ForEach(column => Columns.Remove(column));
        _backupColumns.Clear();
        _backupColumns.AddRange(backups.Select(backup => CreateBackupColumn(backup, backups)));
        FitBackupColumns(Bounds.Width);
        for (int index = 0; index < _backupColumns.Count; index++)
        {
            Columns.Insert(FirstBackupColumn + index, _backupColumns[index]);
        }

        _backupsOfColumns = backups;
        SetCurrentValue(ItemsSourceProperty, files);
        CollectionView?.SortDescriptions.AddRange(otherSortDescriptions);
    }

    private DataGridTemplateColumn CreateBackupColumn(BackupDestination backup, IReadOnlyList<BackupDestination> all) => new()
    {
        Header = backup.Name,
        HeaderTemplate = new FuncDataTemplate<string>((_, _) => new BackupHeader(backup, all)),
        CellTemplate = new FuncDataTemplate<MediaItemViewModel>((_, _) => new BackupStatusCell(backup)),
        CustomSortComparer = new BackupStatusComparer(backup.Id),
        Width = new DataGridLength(_backupColumnWidth),
        MinWidth = _backupColumnWidth
    };

    // All backup columns get the same share of the space, so that the marks have a label in all of them or in none.
    // The width stays as it is unless that share changes, because the user may have chosen another one.
    private void FitBackupColumns(double tableWidth)
    {
        if (_backupColumns.Count == 0)
        {
            return;
        }

        double otherColumns = Columns
            .Where(column => column.IsVisible && !_backupColumns.Contains(column))
            .Sum(column => column.MinWidth);
        double freeWidth = tableWidth - BorderThickness.Left - BorderThickness.Right - otherColumns;
        double width = Math.Clamp(Math.Floor(freeWidth / _backupColumns.Count), MARK_COLUMN_WIDTH, LABELED_COLUMN_WIDTH);
        if (width == _backupColumnWidth)
        {
            return;
        }

        _backupColumnWidth = width;
        foreach (DataGridColumn column in _backupColumns)
        {
            column.MinWidth = width;
            column.Width = new DataGridLength(width);
        }
    }

    private sealed class BackupStatusComparer(string backupId) : IComparer
    {
        public int Compare(object? x, object? y) => GetRank(x).CompareTo(GetRank(y));

        public StatusKind GetStatus(MediaItemViewModel file) => file.GetBackupStatus(backupId);

        private int GetRank(object? file) => GetStatus((MediaItemViewModel)file!).GetProblemRank();
    }
}
