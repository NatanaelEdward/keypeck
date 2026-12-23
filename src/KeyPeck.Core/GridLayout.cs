namespace KeyPeck.Core;

public readonly record struct GridCell(int Column, int Row, PixelRect Bounds, string Label);

public static class GridLayout
{
    public const int MaxCells = 196;
    public const int SubgridRows = 3;
    public const int SubgridCols = 3;
    public const string SubgridAlphabet = "sadfewcpg";

    public static IReadOnlyList<GridCell> Create(PixelRect monitorBounds)
    {
        if (monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monitorBounds), "Monitor bounds must be positive.");
        }

        var rows = (int)Math.Round(
            Math.Sqrt(MaxCells * (double)monitorBounds.Height / monitorBounds.Width),
            MidpointRounding.AwayFromZero);
        rows = Math.Clamp(rows, 1, Math.Min(MaxCells, monitorBounds.Height));
        var cols = Math.Min(MaxCells / rows, Math.Max(1, Math.Min(monitorBounds.Width, MaxCells)));
        cols = Math.Max(1, cols);

        var count = cols * rows;
        var labels = HintLabels.Generate(count);
        var cells = new List<GridCell>(count);
        for (var row = 0; row < rows; row++)
        {
            var y0 = monitorBounds.Y + (int)((long)row * monitorBounds.Height / rows);
            var y1 = monitorBounds.Y + (int)((long)(row + 1) * monitorBounds.Height / rows);
            for (var col = 0; col < cols; col++)
            {
                var x0 = monitorBounds.X + (int)((long)col * monitorBounds.Width / cols);
                var x1 = monitorBounds.X + (int)((long)(col + 1) * monitorBounds.Width / cols);
                var index = row * cols + col;
                cells.Add(new GridCell(
                    col,
                    row,
                    new PixelRect(x0, y0, x1 - x0, y1 - y0),
                    labels[index]));
            }
        }

        return cells;
    }

    public static IReadOnlyList<GridCell> CreateSubgrid(PixelRect cellBounds)
    {
        if (cellBounds.Width <= 0 || cellBounds.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellBounds), "Subgrid bounds must be positive.");
        }

        var cells = new List<GridCell>(SubgridRows * SubgridCols);
        for (var row = 0; row < SubgridRows; row++)
        {
            var y0 = cellBounds.Y + (int)((long)row * cellBounds.Height / SubgridRows);
            var y1 = cellBounds.Y + (int)((long)(row + 1) * cellBounds.Height / SubgridRows);
            for (var col = 0; col < SubgridCols; col++)
            {
                var x0 = cellBounds.X + (int)((long)col * cellBounds.Width / SubgridCols);
                var x1 = cellBounds.X + (int)((long)(col + 1) * cellBounds.Width / SubgridCols);
                cells.Add(new GridCell(
                    col,
                    row,
                    new PixelRect(x0, y0, x1 - x0, y1 - y0),
                    SubgridAlphabet[(row * SubgridCols) + col].ToString()));
            }
        }

        return cells;
    }

    public static (int X, int Y) CenterOf(PixelRect bounds) =>
        (bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
}

public readonly record struct NudgeHud(PixelRect BadgeRect, string Text, int PointerX, int PointerY);

public static class NudgeHudLayout
{
    public const int HudHeight = 22;

    public static NudgeHud Create(
        PixelRect monitorBounds,
        PixelRect cellBounds,
        int pointerX,
        int pointerY,
        string cellLabel,
        int monitorNumber,
        double dpiScaleX = 1,
        double dpiScaleY = 1,
        double badgeScale = 1)
    {
        var scale = OverlayMetrics.NormalizeBadgeScale(badgeScale);
        var dpiX = OverlayMetrics.ValidDpi(dpiScaleX) * scale;
        var dpiY = OverlayMetrics.ValidDpi(dpiScaleY) * scale;
        var text = $"M{monitorNumber} {cellLabel} {pointerX},{pointerY}";
        var width = OverlayMetrics.ToPixels(Math.Max(80, (text.Length * 7) + 12) * dpiX);
        var height = OverlayMetrics.ToPixels(HudHeight * dpiY);

        int x;
        int y;
        if (cellBounds.Y - height - 4 >= monitorBounds.Y)
        {
            x = cellBounds.X;
            y = cellBounds.Y - height - 4;
        }
        else if (cellBounds.Bottom + 4 <= monitorBounds.Bottom - height)
        {
            x = cellBounds.X;
            y = cellBounds.Bottom + 4;
        }
        else
        {
            x = cellBounds.X + 4;
            y = cellBounds.Y + 4;
        }

        var maxX = monitorBounds.Right - width;
        var maxY = monitorBounds.Bottom - height;
        x = maxX < monitorBounds.X ? monitorBounds.X : Math.Clamp(x, monitorBounds.X, maxX);
        y = maxY < monitorBounds.Y ? monitorBounds.Y : Math.Clamp(y, monitorBounds.Y, maxY);

        return new NudgeHud(new PixelRect(x, y, width, height), text, pointerX, pointerY);
    }

    public static PixelRect OverlayBounds(PixelRect cellBounds, PixelRect hudBadgeRect)
    {
        var left = Math.Min(cellBounds.X, hudBadgeRect.X);
        var top = Math.Min(cellBounds.Y, hudBadgeRect.Y);
        var right = Math.Max(cellBounds.Right, hudBadgeRect.Right);
        var bottom = Math.Max(cellBounds.Bottom, hudBadgeRect.Bottom);
        return new PixelRect(left, top, right - left, bottom - top);
    }
}

public enum NudgeDirection
{
    Left,
    Right,
    Up,
    Down,
}

public static class PointerNudge
{
    public static (int X, int Y) Move(
        int x,
        int y,
        NudgeDirection direction,
        bool shift,
        bool alt,
        PixelRect bounds)
    {
        var step = alt ? 1 : shift ? 50 : 10;
        var (dx, dy) = direction switch
        {
            NudgeDirection.Left => (-step, 0),
            NudgeDirection.Right => (step, 0),
            NudgeDirection.Up => (0, -step),
            NudgeDirection.Down => (0, step),
            _ => (0, 0),
        };

        var maxX = Math.Max(bounds.X, bounds.Right - 1);
        var maxY = Math.Max(bounds.Y, bounds.Bottom - 1);
        return (Math.Clamp(x + dx, bounds.X, maxX), Math.Clamp(y + dy, bounds.Y, maxY));
    }
}
