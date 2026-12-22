namespace KeyPeck.Core;

public readonly record struct GridCell(int Column, int Row, PixelRect Bounds, string Label);

public static class GridLayout
{
    public const int MaxCells = 196;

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
