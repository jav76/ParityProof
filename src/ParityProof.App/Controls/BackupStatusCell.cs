using System;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;

namespace ParityProof.App.Controls;

/// <summary>
/// The status of a file on one backup. The label is hidden when the cell is too narrow for the longest one.
/// </summary>
internal sealed class BackupStatusCell : Border
{
    private const double MINIMUM_LABELED_WIDTH = 100;

    private readonly BackupDestination _backup;
    private readonly StatusMark _mark = new() { Margin = new Thickness(12, 0, 0, 0) };

    public BackupStatusCell(BackupDestination backup)
    {
        _backup = backup;
        _mark.PropertyChanged += OnMarkPropertyChanged;
        Child = _mark;

        // Without a background, only the painted parts of the mark would show the tooltip.
        Background = Brushes.Transparent;
    }

    // The same cell can get another file.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _mark.Status = (DataContext as MediaItemViewModel)?.GetBackupStatus(_backup.Id) ?? StatusKind.NotChecked;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _mark.ShowLabel = availableSize.Width >= MINIMUM_LABELED_WIDTH;
        return base.MeasureOverride(availableSize);
    }

    private void OnMarkPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == StatusMark.LabelProperty)
        {
            string description = $"{_backup.Name}: {_mark.Label}";
            AutomationProperties.SetName(_mark, description);
            ToolTip.SetTip(this, description);
        }
    }
}
