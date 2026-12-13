using AcrylicDesktop.Shell.Core;

namespace AcrylicDesktop.Shell.Grid;

public readonly record struct GridMetrics(
    int MarginPx,
    int GapPx,
    double CellSizePx,
    int Columns,
    int Rows,
    int MaxFittingRows);

/// <summary>
/// Pure square-cell grid coordinate, physical-pixel snapping, and collision-avoidance layout engine.
/// Square cell side length is determined by Columns and horizontal ScreenMargin/CellGap, then combined with Rows.
/// </summary>
public static class GridLayoutEngine
{
    public static GridMetrics ComputeMetrics(MonitorInfoModel monitor, GridConfig grid)
    {
        int cols = Math.Clamp(grid.Columns, 2, 32);
        int requestedRows = Math.Clamp(grid.Rows, 1, 24);
        double scale = monitor.ScaleFactor;

        int marginPx = (int)Math.Round(Math.Max(0, grid.ScreenMargin) * scale);
        int gapPx = (int)Math.Round(Math.Max(0, grid.CellGap) * scale);

        int maxMarginX = Math.Max(0, (monitor.WorkArea.Width - cols * 24) / 2);
        marginPx = Math.Min(marginPx, maxMarginX);

        int usableW = Math.Max(cols * 20, monitor.WorkArea.Width - marginPx * 2);
        double cellSize = Math.Max(16.0, (usableW - gapPx * (cols - 1)) / (double)cols);

        // Compute how many square rows fit vertically within WorkArea respecting top/bottom margins
        int usableH = Math.Max((int)Math.Ceiling(cellSize), monitor.WorkArea.Height - marginPx * 2);
        int maxFittingRows = Math.Max(1, (int)Math.Floor((usableH + gapPx) / (cellSize + gapPx)));
        int effectiveRows = Math.Clamp(requestedRows, 1, maxFittingRows);

        return new GridMetrics(marginPx, gapPx, cellSize, cols, effectiveRows, maxFittingRows);
    }

    public static PixelRect GetCellBoundsPhysical(
        MonitorInfoModel monitor,
        GridConfig grid,
        int column,
        int row,
        int columnSpan,
        int rowSpan)
    {
        var m = ComputeMetrics(monitor, grid);

        int colSpan = Math.Clamp(columnSpan, 1, m.Columns);
        int rowSpanClamped = Math.Clamp(rowSpan, 1, m.Rows);
        int col = Math.Clamp(column, 0, m.Columns - colSpan);
        int rowClamped = Math.Clamp(row, 0, m.Rows - rowSpanClamped);

        int originX = monitor.WorkArea.Left + m.MarginPx;
        int originY = monitor.WorkArea.Top + m.MarginPx;

        int left = originX + (int)Math.Round(col * (m.CellSizePx + m.GapPx));
        int top = originY + (int)Math.Round(rowClamped * (m.CellSizePx + m.GapPx));
        int right = originX + (int)Math.Round((col + colSpan) * m.CellSizePx + (col + colSpan - 1) * m.GapPx);
        int bottom = originY + (int)Math.Round((rowClamped + rowSpanClamped) * m.CellSizePx + (rowClamped + rowSpanClamped - 1) * m.GapPx);

        return new PixelRect(left, top, right, bottom);
    }

    public static (int Column, int Row) SnapDragToGrid(
        MonitorInfoModel monitor,
        GridConfig grid,
        int proposedLeftPx,
        int proposedTopPx,
        int columnSpan,
        int rowSpan)
    {
        var m = ComputeMetrics(monitor, grid);
        int colSpan = Math.Clamp(columnSpan, 1, m.Columns);
        int rowSpanClamped = Math.Clamp(rowSpan, 1, m.Rows);

        double originX = monitor.WorkArea.Left + m.MarginPx;
        double originY = monitor.WorkArea.Top + m.MarginPx;

        int col = (int)Math.Round((proposedLeftPx - originX) / (m.CellSizePx + m.GapPx));
        int row = (int)Math.Round((proposedTopPx - originY) / (m.CellSizePx + m.GapPx));

        col = Math.Clamp(col, 0, m.Columns - colSpan);
        row = Math.Clamp(row, 0, m.Rows - rowSpanClamped);
        return (col, row);
    }

    public static (int ColumnSpan, int RowSpan) SnapResizeToGrid(
        MonitorInfoModel monitor,
        GridConfig grid,
        int anchorColumn,
        int anchorRow,
        int proposedWidthPx,
        int proposedHeightPx)
    {
        var m = ComputeMetrics(monitor, grid);
        int maxCols = Math.Max(1, m.Columns - Math.Clamp(anchorColumn, 0, m.Columns - 1));
        int maxRows = Math.Max(1, m.Rows - Math.Clamp(anchorRow, 0, m.Rows - 1));

        int spanW = (int)Math.Round((proposedWidthPx + m.GapPx) / (m.CellSizePx + m.GapPx));
        int spanH = (int)Math.Round((proposedHeightPx + m.GapPx) / (m.CellSizePx + m.GapPx));

        return (Math.Clamp(spanW, 1, maxCols), Math.Clamp(spanH, 1, maxRows));
    }

    public static bool Overlaps(
        int colA, int rowA, int spanColA, int spanRowA,
        int colB, int rowB, int spanColB, int spanRowB)
    {
        return colA < colB + spanColB &&
               colA + spanColA > colB &&
               rowA < rowB + spanRowB &&
               rowA + spanRowA > rowB;
    }

    public static bool HasOverlap(
        int col,
        int row,
        int colSpan,
        int rowSpan,
        IEnumerable<WidgetPlacementConfig> others,
        string? excludeWidgetId = null)
    {
        foreach (var other in others)
        {
            if (excludeWidgetId != null && string.Equals(other.Id, excludeWidgetId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (Overlaps(col, row, colSpan, rowSpan, other.Column, other.Row, other.ColumnSpan, other.RowSpan))
            {
                return true;
            }
        }
        return false;
    }

    public static (int Column, int Row, int ColumnSpan, int RowSpan) FindNearestAvailableSlot(
        GridConfig grid,
        int desiredCol,
        int desiredRow,
        int desiredColSpan,
        int desiredRowSpan,
        IReadOnlyList<WidgetPlacementConfig> others,
        string? excludeWidgetId = null,
        int? effectiveRowsOverride = null)
    {
        int cols = Math.Clamp(grid.Columns, 2, 32);
        int rows = Math.Clamp(effectiveRowsOverride ?? grid.Rows, 1, 24);
        int spanC = Math.Clamp(desiredColSpan, 1, cols);
        int spanR = Math.Clamp(desiredRowSpan, 1, rows);
        int targetC = Math.Clamp(desiredCol, 0, cols - spanC);
        int targetR = Math.Clamp(desiredRow, 0, rows - spanR);

        if (!HasOverlap(targetC, targetR, spanC, spanR, others, excludeWidgetId))
        {
            return (targetC, targetR, spanC, spanR);
        }

        var candidates = new List<(int C, int R, int DistSq)>();
        for (int r = 0; r <= rows - spanR; r++)
        {
            for (int c = 0; c <= cols - spanC; c++)
            {
                int dc = c - targetC;
                int dr = r - targetR;
                candidates.Add((c, r, dc * dc + dr * dr));
            }
        }

        candidates.Sort((a, b) => a.DistSq != b.DistSq ? a.DistSq.CompareTo(b.DistSq) : (a.R != b.R ? a.R.CompareTo(b.R) : a.C.CompareTo(b.C)));

        foreach (var cand in candidates)
        {
            if (!HasOverlap(cand.C, cand.R, spanC, spanR, others, excludeWidgetId))
            {
                return (cand.C, cand.R, spanC, spanR);
            }
        }

        for (int s = Math.Max(spanC, spanR) - 1; s >= 1; s--)
        {
            int sc = Math.Min(spanC, s);
            int sr = Math.Min(spanR, s);
            for (int r = 0; r <= rows - sr; r++)
            {
                for (int c = 0; c <= cols - sc; c++)
                {
                    if (!HasOverlap(c, r, sc, sr, others, excludeWidgetId))
                    {
                        return (c, r, sc, sr);
                    }
                }
            }
        }

        return (targetC, targetR, spanC, spanR);
    }

    public static void RealignWidgetsToGrid(GridConfig grid, IList<WidgetPlacementConfig> widgets, int? effectiveRowsOverride = null)
    {
        var placed = new List<WidgetPlacementConfig>(widgets.Count);
        foreach (var w in widgets)
        {
            var resolved = FindNearestAvailableSlot(
                grid,
                w.Column,
                w.Row,
                w.ColumnSpan,
                w.RowSpan,
                placed,
                excludeWidgetId: null,
                effectiveRowsOverride: effectiveRowsOverride);

            w.Column = resolved.Column;
            w.Row = resolved.Row;
            w.ColumnSpan = resolved.ColumnSpan;
            w.RowSpan = resolved.RowSpan;
            placed.Add(w);
        }
    }
}
