using System;
using Avalonia;

namespace ParityProof.App.Controls;

/// <summary>
/// Where everything in a <see cref="ParityStrip"/> is. Drawing, the pointer and the selection all use it, so they
/// cannot disagree about where a cell ends.
/// </summary>
internal sealed class ParityStripLayout(double width, double labelWidth, double laneHeight, int laneCount, int cellCount)
{
    public const double SELECTION_BAR_HEIGHT = 3;
    public const double MARKER_HEIGHT = 6;

    private const double MIN_CELL_PITCH = 5;
    private const double MAX_CELL_PITCH = 24;
    private const double CELL_GAP = 1;
    private const double AXIS_HEIGHT = 18;
    private const double LANES_TOP = AXIS_HEIGHT + MARKER_HEIGHT + SELECTION_BAR_HEIGHT + 2;

    private const double LANE_GAP = 2;
    private const double SELECTION_BAR_TOP = 1;
    private const double LEGEND_GAP = 8;
    private const double LABEL_MARK_HEIGHT = 2;

    private readonly double _lanesWidth = Math.Max(0, width - labelWidth);

    /// <summary>
    /// How many cells fit side by side.
    /// </summary>
    public int Capacity => (int)(_lanesWidth / MIN_CELL_PITCH);

    public double LanesLeft => labelWidth;

    public double LanesBottom => LANES_TOP + (laneCount * LanePitch);

    public double LegendTop => LanesBottom + SELECTION_BAR_TOP + SELECTION_BAR_HEIGHT + LEGEND_GAP;

    public double MarkerTop => AXIS_HEIGHT;

    private double LanePitch => laneHeight + LANE_GAP;

    private double Pitch => cellCount == 0 ? 0 : Math.Min(MAX_CELL_PITCH, _lanesWidth / cellCount);

    /// <summary>
    /// The box that the shape of a cell is stretched to.
    /// </summary>
    public Rect GetCell(int lane, int cell)
    {
        double left = GetCellLeft(cell);
        double cellWidth = Math.Max(1, GetCellLeft(cell + 1) - left - CELL_GAP);
        return new Rect(left, LANES_TOP + (lane * LanePitch), cellWidth, laneHeight);
    }

    /// <summary>
    /// The box around all cells of a lane.
    /// </summary>
    public Rect GetLane(int lane) => new(labelWidth, LANES_TOP + (lane * LanePitch), _lanesWidth, laneHeight);

    public Rect GetLabel(int lane) => new(0, LANES_TOP + (lane * LanePitch), labelWidth, laneHeight);

    /// <summary>
    /// The line under a label whose text has this width.
    /// </summary>
    public Rect GetLabelMark(int lane, double textWidth) =>
        new(0, GetLabel(lane).Bottom - LABEL_MARK_HEIGHT, textWidth, LABEL_MARK_HEIGHT);

    public Rect GetSelectionBarAbove(int firstCell, int lastCell) => new(
        GetCellLeft(firstCell),
        LANES_TOP - SELECTION_BAR_TOP - SELECTION_BAR_HEIGHT,
        GetCell(0, lastCell).Right - GetCellLeft(firstCell),
        SELECTION_BAR_HEIGHT);

    public Rect GetSelectionBarBelow(int firstCell, int lastCell) =>
        GetSelectionBarAbove(firstCell, lastCell).WithY(LanesBottom + SELECTION_BAR_TOP);

    /// <summary>
    /// The lane at a position, over its label as well as over its cells.
    /// </summary>
    public int? FindLane(Point position) =>
        position.X >= 0 && position.X < width && position.Y >= LANES_TOP && position.Y < LanesBottom
            ? (int)((position.Y - LANES_TOP) / LanePitch)
            : null;

    public int? FindCell(double x) =>
        cellCount > 0 && x >= GetCellLeft(0) && x < GetCellLeft(cellCount) ? FindNearestCell(x) : null;

    public int FindNearestCell(double x)
    {
        int cell = Math.Clamp((int)((x - labelWidth) / Pitch), 0, cellCount - 1);
        while (cell > 0 && x < GetCellLeft(cell))
        {
            cell--;
        }

        while (cell < cellCount - 1 && x >= GetCellLeft(cell + 1))
        {
            cell++;
        }

        return cell;
    }

    private double GetCellLeft(int cell) => Math.Round(labelWidth + (cell * Pitch));
}
