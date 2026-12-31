using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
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
            ReplaceBackupColumns();
        }
        else if (change.Property == ShowBackupsProperty)
        {
            _backupColumns.ForEach(column => column.IsVisible = ShowBackups);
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

    private void ReplaceBackupColumns()
    {
        IReadOnlyList<BackupDestination> backups = Backups ?? [];
        if (_backupColumns.Count == 0 && backups.Count == 0)
        {
            return;
        }

        // The table keeps old rows to use them again. While it has no files, it does not give those rows a cell for a
        // new column, and then fails when files arrive. Setting the files again drops the old rows, but also the sort
        // order.
        IEnumerable? files = ItemsSource;
        DataGridSortDescription[] otherSortDescriptions = (CollectionView?.SortDescriptions ?? [])
            .Where(description => (description as DataGridComparerSortDescription)?.SourceComparer is not BackupStatusComparer)
            .ToArray();
        SetCurrentValue(ItemsSourceProperty, null);

        _backupColumns.ForEach(column => Columns.Remove(column));
        _backupColumns.Clear();
        _backupColumns.AddRange(backups.Select(CreateBackupColumn));
        FitBackupColumns(Bounds.Width);
        for (int index = 0; index < _backupColumns.Count; index++)
        {
            Columns.Insert(FirstBackupColumn + index, _backupColumns[index]);
        }

        SetCurrentValue(ItemsSourceProperty, files);
        CollectionView?.SortDescriptions.AddRange(otherSortDescriptions);
    }

    private DataGridTemplateColumn CreateBackupColumn(BackupDestination backup) => new()
    {
        Header = backup.Name,
        HeaderTemplate = new FuncDataTemplate<string>((_, _) => CreateHeader(backup)),
        CellTemplate = new FuncDataTemplate<MediaItemViewModel>((_, _) => new BackupStatusCell(backup)),
        CustomSortComparer = new BackupStatusComparer(backup.Id),
        CanUserSort = true,
        Width = new DataGridLength(_backupColumnWidth),
        MinWidth = _backupColumnWidth,
        IsVisible = ShowBackups
    };

    private static TextBlock CreateHeader(BackupDestination backup)
    {
        TextBlock header = new()
        {
            Text = backup.Name,
            TextWrapping = TextWrapping.WrapWithOverflow,
            MaxLines = 2
        };
        ToolTip.SetTip(header, $"{backup.Name}\n{backup.RootPath}");
        return header;
    }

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
