using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using ParityProof.App.ViewModels;
using ParityProof.Core.Models;

namespace ParityProof.App.Controls;

/// <summary>
/// Draws one lane per backup that shows where on the card files are missing or damaged. A part of the card can be
/// selected with the pointer or the keyboard. Shapes and colors come from Themes/StatusMark.axaml.
/// </summary>
[PseudoClasses(PC_EMPTY, PC_INCOMPLETE, PC_COUNTING, PC_COUNTED, PC_RESULT_HIDDEN, PC_MANY)]
public sealed class ParityStrip : TemplatedControl
{
    private const string PC_EMPTY = ":empty";
    private const string PC_INCOMPLETE = ":incomplete";
    private const string PC_COUNTING = ":counting";
    private const string PC_COUNTED = ":counted";
    private const string PC_RESULT_HIDDEN = ":resulthidden";
    private const string PC_MANY = ":many";

    private const int MANY_LANES = 4;

    private const double SHAPE_WIDTH = 10;
    private const double SHAPE_HEIGHT = 16;
    private const double MIN_WIDTH_FOR_SIDES = 8;
    private const double MAX_LABEL_WIDTH = 180;
    private const double MAX_LABEL_SHARE = 0.3;
    private const double LABEL_GAP = 12;
    private const double AXIS_LABEL_GAP = 12;
    private const double TIP_GAP = 6;

    /// <summary>
    /// The more serious statuses are drawn last, so that nothing hides them while the cells do not fit.
    /// </summary>
    private static readonly StatusKind[] DrawOrder =
        [StatusKind.Verified, StatusKind.NotChecked, StatusKind.Missing, StatusKind.Corrupt];

    public static readonly StyledProperty<ParityMap?> MapProperty =
        AvaloniaProperty.Register<ParityStrip, ParityMap?>(nameof(Map));

    public static readonly StyledProperty<IReadOnlyList<ParityStripProgress>?> ProgressProperty =
        AvaloniaProperty.Register<ParityStrip, IReadOnlyList<ParityStripProgress>?>(nameof(Progress));

    public static readonly StyledProperty<ParityMapRange?> SelectionProperty =
        AvaloniaProperty.Register<ParityStrip, ParityMapRange?>(nameof(Selection), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<VerificationResultItem?> HighlightedFileProperty =
        AvaloniaProperty.Register<ParityStrip, VerificationResultItem?>(nameof(HighlightedFile));

    public static readonly StyledProperty<double> LaneHeightProperty =
        AvaloniaProperty.Register<ParityStrip, double>(nameof(LaneHeight), 32);

    public static readonly DirectProperty<ParityStrip, int> CellCapacityProperty =
        AvaloniaProperty.RegisterDirect<ParityStrip, int>(nameof(CellCapacity), strip => strip.CellCapacity);

    private readonly Dictionary<string, object> _themeResources = [];
    private ParityStripLayout _layout = new(0, 0, 0, 0, 0);
    private int _cellCapacity;
    private int? _highlightedCell;
    private Point? _pointer;
    private bool _isDragging;
    private bool _isCursorVisible;
    private bool _isCursorOnName;
    private int _cursorLane;
    private int _cursorCell;
    private int _anchorCell;

    static ParityStrip()
    {
        AffectsMeasure<ParityStrip>(MapProperty, LaneHeightProperty, FontFamilyProperty, FontSizeProperty, FontWeightProperty);
        AffectsRender<ParityStrip>(MapProperty, ProgressProperty, SelectionProperty, HighlightedFileProperty, ForegroundProperty);
        FocusableProperty.OverrideDefaultValue<ParityStrip>(false);
    }

    public ParityStrip()
    {
        // The strip opens its tip itself, so that the keyboard can show it too.
        ToolTip.SetServiceEnabled(this, false);
        ToolTip.SetPlacement(this, PlacementMode.BottomEdgeAlignedLeft);
        ActualThemeVariantChanged += (_, _) => ForgetThemeResources();
        ResourcesChanged += (_, _) => ForgetThemeResources();
        UpdateState();
    }

    /// <summary>
    /// The results to show. While it has another number of cells than <see cref="CellCapacity"/>, the cells are
    /// stretched or squeezed to the same width.
    /// </summary>
    public ParityMap? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    /// <summary>
    /// One entry per backup while files are only counted. It hides <see cref="Map"/> and never looks verified.
    /// </summary>
    public IReadOnlyList<ParityStripProgress>? Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    /// <summary>
    /// The files that the user selected. The owner clears it when <see cref="Map"/> gets other files.
    /// </summary>
    public ParityMapRange? Selection
    {
        get => GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    /// <summary>
    /// The file whose position is marked. It must be one of <see cref="ParityMap.Files"/>.
    /// </summary>
    public VerificationResultItem? HighlightedFile
    {
        get => GetValue(HighlightedFileProperty);
        set => SetValue(HighlightedFileProperty, value);
    }

    /// <summary>
    /// The shapes are 16 high, so only a multiple of that keeps their edges sharp.
    /// </summary>
    public double LaneHeight
    {
        get => GetValue(LaneHeightProperty);
        set => SetValue(LaneHeightProperty, value);
    }

    /// <summary>
    /// How many cells fit in a lane, or zero before the first layout. Build a new <see cref="Map"/> when it changes.
    /// </summary>
    public int CellCapacity
    {
        get => _cellCapacity;
        private set => SetAndRaise(CellCapacityProperty, ref _cellCapacity, value);
    }

    private int LaneCount => Progress?.Count ?? Map?.Rows.Count ?? 0;

    /// <summary>
    /// The number of cells that can be selected.
    /// </summary>
    private int CellCount => Progress is null && Map is { Rows.Count: > 0 } map ? map.Rows[0].Cells.Count : 0;

    /// <summary>
    /// The keyboard is on the name of a lane, which stands for the whole lane. Without cells there is nothing else.
    /// </summary>
    private bool IsOnLaneName => _isCursorOnName || CellCount == 0;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Background ?? Brushes.Transparent, new Rect(Bounds.Size));
        DrawLabels(context);
        if (Progress is not null)
        {
            DrawProgress(context, Progress);
        }
        else if (CellCount > 0)
        {
            DrawAxis(context, Map!);
            DrawSelection(context);
            DrawCells(context, Map!);
            DrawHighlightedFile(context);
            DrawPointerAndCursor(context);
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MapProperty)
        {
            KeepCursorOnItsFiles((ParityMap?)change.OldValue);
        }

        if (change.Property == MapProperty || change.Property == HighlightedFileProperty)
        {
            _highlightedCell = FindHighlightedCell();
        }

        if (change.Property == ProgressProperty && !HasSameLanes(change.OldValue as IReadOnlyList<ParityStripProgress>))
        {
            InvalidateMeasure();
        }

        if (change.Property == MapProperty || change.Property == ProgressProperty)
        {
            _isDragging &= CellCount > 0;
            _cursorLane = Math.Clamp(_cursorLane, 0, Math.Max(0, LaneCount - 1));

            // The results then start with the totals of the lane, not with one good cell.
            _isCursorOnName |= Progress is not null;
            UpdateState();
            (ControlAutomationPeer.FromElement(this) as ParityStripAutomationPeer)?.UpdateLanes();

            // The number of counted files changes many times per second, too often to read each one out.
            if (Progress is null || change.OldValue is null)
            {
                AnnouncePosition();
            }
        }
        else if (change.Property == SelectionProperty)
        {
            AnnouncePosition();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double labelWidth = MeasureLabels(availableSize.Width);
        ParityStripLayout layout = new(availableSize.Width, labelWidth, LaneHeight, LaneCount, 0);
        Size legend = base.MeasureOverride(availableSize.WithWidth(Math.Max(0, availableSize.Width - labelWidth)));
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : labelWidth + legend.Width;
        return new Size(width, LaneCount == 0 ? 0 : layout.LegendTop + legend.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double labelWidth = MeasureLabels(finalSize.Width);
        _layout = new ParityStripLayout(finalSize.Width, labelWidth, LaneHeight, LaneCount, CellCount);
        CellCapacity = _layout.Capacity;
        Rect legend = new Rect(finalSize).Deflate(new Thickness(labelWidth, _layout.LegendTop, 0, 0));
        foreach (Visual child in VisualChildren)
        {
            ((Control)child).Arrange(legend);
        }

        UpdateTip();
        InvalidateVisual();
        return finalSize;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Point position = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            _layout.FindLane(position) is not int lane ||
            _layout.FindCell(position.X) is not int cell)
        {
            return;
        }

        e.Pointer.Capture(this);
        e.Handled = true;
        Focus(NavigationMethod.Pointer);
        _pointer = position;
        _isDragging = true;
        _isCursorVisible = false;
        _anchorCell = cell;
        MoveCursor(lane, cell, selects: true);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        if (_isDragging)
        {
            int cell = _layout.FindNearestCell(_pointer.Value.X);
            if (cell != _cursorCell)
            {
                MoveCursor(_cursorLane, cell, selects: true);
            }
        }

        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isDragging)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _isDragging = false;
        UpdateTip();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointer = null;
        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod != NavigationMethod.Pointer)
        {
            ShowCursor();
        }
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _isCursorVisible = false;
        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _pointer = null;
        _isCursorVisible = false;
        UpdateTip();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        bool extends = e.KeyModifiers == KeyModifiers.Shift;
        if (e.Handled ||
            LaneCount == 0 ||
            (CellCount == 0 && e.Key is not (Key.Up or Key.Down)) ||
            (e.KeyModifiers != KeyModifiers.None && !extends))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left when IsOnLaneName:
                break;
            case Key.Left when _cursorCell == 0 && !extends:
                MoveToLaneName();
                break;
            case Key.Left:
                MoveByKey(_cursorCell - 1, extends);
                break;
            case Key.Right:
                MoveByKey(IsOnLaneName ? 0 : _cursorCell + 1, extends);
                break;
            case Key.Home:
                MoveByKey(0, extends);
                break;
            case Key.End:
                MoveByKey(CellCount - 1, extends);
                break;
            case Key.Up:
                MoveToLane(Math.Max(0, _cursorLane - 1));
                break;
            case Key.Down:
                MoveToLane(Math.Min(LaneCount - 1, _cursorLane + 1));
                break;
            case Key.F8:
                MoveToNextProblem();
                break;
            case Key.Enter when !IsOnLaneName:
                MoveCursor(_cursorLane, _cursorCell, selects: true);
                break;
            case Key.Escape when Selection is not null:
                _anchorCell = _cursorCell;
                SetCurrentValue(SelectionProperty, null);
                break;
            default:
                return;
        }

        // The pointer may rest on the strip, but the keyboard is in use now.
        _pointer = null;
        e.Handled = true;
        ShowCursor();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new ParityStripAutomationPeer(this);

    /// <summary>
    /// Returns for example "Studio NAS: 992 verified, 176 missing, 1 corrupt".
    /// </summary>
    private string DescribeLane(int lane)
    {
        if (Progress is null)
        {
            ParityMapRow row = Map!.Rows[lane];
            return $"{row.Destination.Name}: {ParityMapText.DescribeCounts(row.Cells)}";
        }

        ParityStripProgress progress = Progress[lane];
        if (progress.IsResultHidden)
        {
            return $"{progress.BackupName}: result not shown during the duplicate scan";
        }

        return progress.FileCount == 0
            ? $"{progress.BackupName}: not checked yet"
            : $"{progress.BackupName}: {progress.CheckedCount:N0} of {progress.FileCount:N0} files checked, results not known yet";
    }

    private string DescribeCells(int lane, int firstCell, int lastCell)
    {
        ParityMapRow row = Map!.Rows[lane];
        string files = ParityMapText.DescribeFiles(Map, GetFiles(firstCell, lastCell));
        string counts = ParityMapText.DescribeCounts(row.Cells.Skip(firstCell).Take(lastCell - firstCell + 1));
        return $"{row.Destination.Name}, {files}: {counts}";
    }

    private string DescribePosition()
    {
        string position = IsOnLaneName ? DescribeLane(_cursorLane) : DescribeCells(_cursorLane, _cursorCell, _cursorCell);
        return Selection is { FileCount: > 0 } selection && FindCells(selection) is not null
            ? $"{position}. Selected: {ParityMapText.DescribeFiles(Map!, selection)}"
            : position;
    }

    private ParityMapRange GetFiles(int firstCell, int lastCell)
    {
        IReadOnlyList<ParityMapCell> cells = Map!.Rows[0].Cells;
        int start = cells[firstCell].FirstFileIndex;
        return new ParityMapRange(start, cells[lastCell].FirstFileIndex + cells[lastCell].FileCount - start);
    }

    /// <summary>
    /// The cells that hold a range of files, or null if the map does not have all of these files.
    /// </summary>
    private (int First, int Last)? FindCells(ParityMapRange range)
    {
        int end = range.FirstFileIndex + range.FileCount;
        return CellCount > 0 && range.FileCount > 0 && range.FirstFileIndex >= 0 && end <= Map!.Files.Count
            ? (FindCellOfFile(Map, range.FirstFileIndex), FindCellOfFile(Map, end - 1))
            : null;
    }

    private static int FindCellOfFile(ParityMap map, int fileIndex)
    {
        IReadOnlyList<ParityMapCell> cells = map.Rows[0].Cells;
        int low = 0;
        int high = cells.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (cells[middle].FirstFileIndex <= fileIndex)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    private int? FindHighlightedCell()
    {
        if (HighlightedFile is null || Map is not { Rows.Count: > 0 } map)
        {
            return null;
        }

        for (int index = 0; index < map.Files.Count; index++)
        {
            if (ReferenceEquals(map.Files[index], HighlightedFile))
            {
                return FindCellOfFile(map, index);
            }
        }

        return null;
    }

    private void KeepCursorOnItsFiles(ParityMap? oldMap)
    {
        if (oldMap is not { Rows.Count: > 0, Files.Count: > 0 } || Map is not { Rows.Count: > 0, Files.Count: > 0 } map)
        {
            _cursorCell = 0;
            _anchorCell = 0;
            return;
        }

        if (IsSelectedToCursor(oldMap))
        {
            // Both ends follow the selected files, or the next Enter would leave some of them out.
            ParityMapRange selection = Selection!.Value;
            int first = FindCellOfFile(map, selection.FirstFileIndex);
            int last = FindCellOfFile(map, selection.FirstFileIndex + selection.FileCount - 1);
            (_anchorCell, _cursorCell) = _cursorCell < _anchorCell ? (last, first) : (first, last);
            return;
        }

        IReadOnlyList<ParityMapCell> oldCells = oldMap.Rows[0].Cells;
        _cursorCell = FindCellOfFile(map, oldCells[_cursorCell].FirstFileIndex);
        _anchorCell = FindCellOfFile(map, oldCells[_anchorCell].FirstFileIndex);
    }

    /// <summary>
    /// The selection covers the cells from the one where it was started to the current one.
    /// </summary>
    private bool IsSelectedToCursor(ParityMap map) =>
        Selection is { FileCount: > 0 } selection &&
        FindCellOfFile(map, selection.FirstFileIndex) == Math.Min(_anchorCell, _cursorCell) &&
        FindCellOfFile(map, selection.FirstFileIndex + selection.FileCount - 1) == Math.Max(_anchorCell, _cursorCell);

    // Only the numbers change many times per second, and they need no new layout.
    private bool HasSameLanes(IReadOnlyList<ParityStripProgress>? oldProgress) =>
        Progress is not null && oldProgress is not null &&
        Progress.Select(lane => lane.BackupName).SequenceEqual(oldProgress.Select(lane => lane.BackupName));

    private void UpdateState()
    {
        _layout = new ParityStripLayout(Bounds.Width, _layout.LanesLeft, LaneHeight, LaneCount, CellCount);
        PseudoClasses.Set(PC_EMPTY, LaneCount == 0);
        PseudoClasses.Set(PC_MANY, LaneCount >= MANY_LANES);
        PseudoClasses.Set(PC_COUNTING, Progress is not null);
        PseudoClasses.Set(PC_COUNTED, Progress?.Any(progress => progress.CheckedCount > 0) == true);
        PseudoClasses.Set(PC_RESULT_HIDDEN, Progress?.Any(progress => progress.IsResultHidden) == true);
        PseudoClasses.Set(
            PC_INCOMPLETE,
            Progress is null
                ? Map?.Rows.Any(row => row.Cells.Any(cell => cell.NotCheckedCount > 0)) == true
                : Progress.Any(progress => !progress.IsResultHidden));
        SetCurrentValue(FocusableProperty, LaneCount > 0);
    }

    private void MoveByKey(int cell, bool extends)
    {
        int target = Math.Clamp(cell, 0, CellCount - 1);
        if (!extends)
        {
            _anchorCell = target;
        }

        MoveCursor(_cursorLane, target, selects: extends);
    }

    private void MoveToLane(int lane)
    {
        _cursorLane = lane;
        AnnouncePosition();
    }

    private void MoveToLaneName()
    {
        _isCursorOnName = true;
        _anchorCell = _cursorCell;
        AnnouncePosition();
    }

    /// <summary>
    /// Goes to the next place where a lane starts to be anything but verified. Starts again at the first one.
    /// </summary>
    private void MoveToNextProblem()
    {
        int positionCount = CellCount * LaneCount;
        int current = IsOnLaneName ? -1 : (_cursorCell * LaneCount) + _cursorLane;
        for (int step = 1; step <= positionCount; step++)
        {
            (int cell, int lane) = Math.DivRem((current + step) % positionCount, LaneCount);
            IReadOnlyList<ParityMapCell> cells = Map!.Rows[lane].Cells;
            StatusKind status = cells[cell].Status.ToStatusKind();
            if (status != StatusKind.Verified && (cell == 0 || cells[cell - 1].Status.ToStatusKind() != status))
            {
                _anchorCell = cell;
                MoveCursor(lane, cell, selects: false);
                return;
            }
        }
    }

    private void MoveCursor(int lane, int cell, bool selects)
    {
        _cursorLane = lane;
        _cursorCell = cell;
        _isCursorOnName = false;
        if (selects)
        {
            SetCurrentValue(
                SelectionProperty,
                GetFiles(Math.Min(_anchorCell, _cursorCell), Math.Max(_anchorCell, _cursorCell)));
        }

        AnnouncePosition();
    }

    private void ShowCursor()
    {
        _isCursorVisible = true;
        this.BringIntoView(_layout.GetLabel(_cursorLane));
        UpdateTip();
        InvalidateVisual();
    }

    private void AnnouncePosition()
    {
        if (IsFocused)
        {
            (ControlAutomationPeer.FromElement(this) as ParityStripAutomationPeer)?.AnnouncePosition();
        }
    }

    private void UpdateTip()
    {
        (string? text, double left) = FindTip();
        ToolTip.SetTip(this, text);
        ToolTip.SetHorizontalOffset(this, left);
        ToolTip.SetVerticalOffset(this, _layout.LanesBottom + TIP_GAP - Bounds.Height);
        ToolTip.SetIsOpen(this, text is not null && this.IsAttachedToVisualTree());
    }

    private (string? Text, double Left) FindTip()
    {
        if (CellCount > 0 && _isDragging)
        {
            return DescribeToCursor();
        }

        if (_pointer is Point pointer && _layout.FindLane(pointer) is int lane)
        {
            if (pointer.X < _layout.LanesLeft)
            {
                return (DescribeLane(lane), 0);
            }

            return _layout.FindCell(pointer.X) is int cell
                ? (DescribeCells(lane, cell, cell), _layout.GetCell(lane, cell).Left)
                : (null, 0);
        }

        if (LaneCount == 0 || !_isCursorVisible)
        {
            return (null, 0);
        }

        if (IsOnLaneName)
        {
            return (DescribeLane(_cursorLane), 0);
        }

        return IsSelectedToCursor(Map!)
            ? DescribeToCursor()
            : (DescribeCells(_cursorLane, _cursorCell, _cursorCell), _layout.GetCell(0, _cursorCell).Left);

        (string Text, double Left) DescribeToCursor()
        {
            int first = Math.Min(_anchorCell, _cursorCell);
            int last = Math.Max(_anchorCell, _cursorCell);
            return (DescribeCells(_cursorLane, first, last), _layout.GetCell(0, _cursorCell).Left);
        }
    }

    private string GetLaneName(int lane) => Progress is null ? Map!.Rows[lane].Destination.Name : Progress[lane].BackupName;

    private double MeasureLabels(double width)
    {
        if (LaneCount == 0)
        {
            return 0;
        }

        double longest = Enumerable.Range(0, LaneCount).Max(lane => CreateLabel(lane).WidthIncludingTrailingWhitespace);
        return Math.Ceiling(Math.Min(longest, Math.Min(MAX_LABEL_WIDTH, width * MAX_LABEL_SHARE)) + LABEL_GAP);
    }

    private FormattedText CreateLabel(int lane) =>
        CreateText(GetLaneName(lane), new Typeface(FontFamily, FontStyle, FontWeight), FontSize, Foreground);

    private void DrawLabels(DrawingContext context)
    {
        for (int lane = 0; lane < LaneCount; lane++)
        {
            Rect area = _layout.GetLabel(lane);
            FormattedText label = CreateLabel(lane);
            label.MaxTextWidth = Math.Max(1, area.Width - LABEL_GAP);
            label.MaxLineCount = 1;
            label.Trimming = TextTrimming.CharacterEllipsis;
            context.DrawText(label, new Point(0, Math.Round(area.Center.Y - (label.Height / 2))));
            if (_isCursorVisible && IsOnLaneName && lane == _cursorLane)
            {
                context.FillRectangle(FindThemeResource<IBrush>("TextPrimary"), _layout.GetLabelMark(lane, label.Width));
            }
        }
    }

    private void DrawAxis(DrawingContext context, ParityMap map)
    {
        Typeface typeface = new(FindThemeResource<FontFamily>("FontData"));
        double fontSize = FindThemeResource<double>("FontSizeCaption");
        IBrush brush = FindThemeResource<IBrush>("TextMuted");
        double freeFrom = 0;
        foreach (ParityMapLabel axisLabel in map.AxisLabels)
        {
            FormattedText text = CreateText(axisLabel.FrameNumber, typeface, fontSize, brush);
            double left = _layout.GetCell(0, axisLabel.CellIndex).Left;
            if (left >= freeFrom && left + text.Width <= Bounds.Width)
            {
                context.DrawText(text, new Point(left, 0));
                freeFrom = left + text.Width + AXIS_LABEL_GAP;
            }
        }
    }

    private void DrawSelection(DrawingContext context)
    {
        if (Selection is ParityMapRange selection && FindCells(selection) is (int first, int last))
        {
            IBrush brush = FindThemeResource<IBrush>("TextPrimary");
            context.FillRectangle(brush, _layout.GetSelectionBarAbove(first, last));
            context.FillRectangle(brush, _layout.GetSelectionBarBelow(first, last));
        }
    }

    private void DrawCells(DrawingContext context, ParityMap map)
    {
        foreach (StatusKind status in DrawOrder)
        {
            CellLook look = FindLook(status);
            for (int lane = 0; lane < map.Rows.Count; lane++)
            {
                IReadOnlyList<ParityMapCell> cells = map.Rows[lane].Cells;
                for (int cell = 0; cell < cells.Count; cell++)
                {
                    if (cells[cell].Status.ToStatusKind() == status)
                    {
                        DrawCell(context, _layout.GetCell(lane, cell), look);
                    }
                }
            }
        }
    }

    private void DrawProgress(DrawingContext context, IReadOnlyList<ParityStripProgress> lanes)
    {
        CellLook notChecked = FindLook(StatusKind.NotChecked);
        CellLook counted = notChecked with { Shape = FindThemeResource<Geometry>("ParityStripShapeCounted") };
        for (int lane = 0; lane < lanes.Count; lane++)
        {
            ParityStripProgress progress = lanes[lane];
            if (progress.FileCount == 0)
            {
                // One long dash, because it is not known how many files the lane stands for.
                Rect area = _layout.GetLane(lane);
                context.FillRectangle(FindThemeResource<IBrush>("SurfaceRaised"), area.Deflate(new Thickness(0, area.Height / 8)));
                if (!progress.IsResultHidden)
                {
                    context.FillRectangle(notChecked.Brush, new Rect(area.X, area.Center.Y - 1, area.Width, 2));
                }

                continue;
            }

            int cellCount = Math.Min(CellCapacity, progress.FileCount);
            ParityStripLayout layout = new(Bounds.Width, _layout.LanesLeft, LaneHeight, lanes.Count, cellCount);
            for (int cell = 0; cell < cellCount; cell++)
            {
                long filesUpToHere = (cell + 1L) * progress.FileCount / cellCount;
                bool isCounted = filesUpToHere <= progress.CheckedCount;
                DrawCell(context, layout.GetCell(lane, cell), isCounted ? counted : notChecked);
            }
        }
    }

    private void DrawCell(DrawingContext context, Rect box, CellLook look)
    {
        using DrawingContext.PushedState _ = context.PushTransform(
            Matrix.CreateScale(box.Width / SHAPE_WIDTH, box.Height / SHAPE_HEIGHT) *
            Matrix.CreateTranslation(box.X, box.Y));
        if (look.HasEmptySlot)
        {
            context.DrawGeometry(
                FindThemeResource<IBrush>("SurfaceRaised"), null, FindThemeResource<Geometry>("StatusShapeVerified"));
        }

        Geometry shape = box.Width < MIN_WIDTH_FOR_SIDES ? look.NarrowShape ?? look.Shape : look.Shape;
        context.DrawGeometry(look.Brush, null, shape);
    }

    private CellLook FindLook(StatusKind status) => new(
        FindThemeResource<IBrush>($"Status{status}"),
        FindThemeResource<Geometry>($"StatusShape{status}"),
        status == StatusKind.Missing ? FindThemeResource<Geometry>("ParityStripShapeMissingNarrow") : null,
        HasEmptySlot: status is StatusKind.Missing or StatusKind.NotChecked);

    private void DrawHighlightedFile(DrawingContext context)
    {
        if (_highlightedCell is not int cell)
        {
            return;
        }

        double center = _layout.GetCell(0, cell).Center.X;
        double top = _layout.MarkerTop;
        StreamGeometry marker = new();
        using (StreamGeometryContext path = marker.Open())
        {
            path.BeginFigure(new Point(center - ParityStripLayout.MARKER_HEIGHT, top), isFilled: true);
            path.LineTo(new Point(center + ParityStripLayout.MARKER_HEIGHT, top));
            path.LineTo(new Point(center, top + ParityStripLayout.MARKER_HEIGHT));
            path.EndFigure(isClosed: true);
        }

        context.DrawGeometry(FindThemeResource<IBrush>("TextPrimary"), null, marker);
    }

    private void DrawPointerAndCursor(DrawingContext context)
    {
        if (_pointer is Point pointer && _layout.FindLane(pointer) is int lane && _layout.FindCell(pointer.X) is int cell)
        {
            DrawOutline(lane, cell, "TextSecondary", 1);
        }

        if (_isCursorVisible && !IsOnLaneName)
        {
            DrawOutline(_cursorLane, _cursorCell, "TextPrimary", 2);
        }

        void DrawOutline(int outlinedLane, int outlinedCell, string brush, double thickness) => context.DrawRectangle(
            null,
            new Pen(FindThemeResource<IBrush>(brush), thickness),
            _layout.GetCell(outlinedLane, outlinedCell).Inflate(thickness / 2));
    }

    private FormattedText CreateText(string text, Typeface typeface, double fontSize, IBrush? brush)
    {
        FormattedText formatted = new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize, brush);
        formatted.SetFontFeatures(FontFeatures);
        return formatted;
    }

    private T FindThemeResource<T>(string key)
    {
        if (!_themeResources.TryGetValue(key, out object? resource))
        {
            resource = this.FindResource(ActualThemeVariant, key)
                ?? throw new InvalidOperationException($"The theme has no resource {key}");
            _themeResources[key] = resource;
        }

        return (T)resource;
    }

    private void ForgetThemeResources()
    {
        _themeResources.Clear();
        InvalidateVisual();
    }

    private readonly record struct CellLook(IBrush Brush, Geometry Shape, Geometry? NarrowShape, bool HasEmptySlot);

    private sealed class ParityStripAutomationPeer(ParityStrip owner) : ControlAutomationPeer(owner)
    {
        private LanePeer[] _lanes = [];
        private string? _name;

        public void UpdateLanes()
        {
            if (_lanes.Length != owner.LaneCount)
            {
                InvalidateChildren();
                return;
            }

            foreach (LanePeer lane in _lanes)
            {
                lane.UpdateName();
            }
        }

        // Name changes of a live region are the only ones that Avalonia announces on every system.
        public void AnnouncePosition()
        {
            string? oldName = _name;
            string? name = GetNameCore();
            if (name != oldName)
            {
                RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, name);
            }
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Polite;

        protected override string? GetNameCore() =>
            _name = owner.LaneCount > 0 ? owner.DescribePosition() : base.GetNameCore() ?? "Files on the card";

        protected override string GetHelpTextCore() => owner switch
        {
            { LaneCount: 0 } => string.Empty,
            { CellCount: 0 } => "Up and Down go to the other backups.",
            _ => "Arrow keys move. Left of the first cell are the totals of the backup. Shift extends the selection. " +
                "Enter selects. Escape clears. F8 goes to the next problem."
        };

        protected override IReadOnlyList<AutomationPeer> GetChildrenCore()
        {
            if (_lanes.Length != owner.LaneCount)
            {
                _lanes = Enumerable.Range(0, owner.LaneCount).Select(lane => new LanePeer(owner, lane)).ToArray();
            }

            return [.. _lanes, .. base.GetChildrenCore() ?? []];
        }
    }

    private sealed class LanePeer(ParityStrip owner, int lane) : UnrealizedElementAutomationPeer
    {
        private AutomationPeer? _parent;
        private string? _name;

        public void UpdateName()
        {
            string? oldName = _name;
            string name = GetNameCore();
            if (name != oldName)
            {
                RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, oldName, name);
            }
        }

        // A screen reader can still hold a lane that no longer exists.
        protected override string GetNameCore() => _name = lane < owner.LaneCount ? owner.DescribeLane(lane) : string.Empty;

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

        protected override string GetClassNameCore() => nameof(ParityStrip);

        protected override string? GetAcceleratorKeyCore() => null;

        protected override string? GetAccessKeyCore() => null;

        protected override string? GetAutomationIdCore() => null;

        protected override AutomationPeer? GetLabeledByCore() => null;

        protected override AutomationPeer? GetParentCore() => _parent;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;

        protected override bool IsOffscreenCore() => _parent?.IsOffscreen() ?? true;

        protected override Rect GetBoundingRectangleCore() =>
            TopLevel.GetTopLevel(owner) is { } root && owner.TransformToVisual(root) is Matrix transform
                ? owner._layout.GetLabel(lane).WithWidth(owner.Bounds.Width).TransformToAABB(transform)
                : default;

        protected override bool TrySetParent(AutomationPeer? parent)
        {
            _parent = parent;
            return true;
        }
    }
}
