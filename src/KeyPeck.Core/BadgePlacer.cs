namespace KeyPeck.Core;

public static class BadgePlacer
{
    public static PixelRect Place(
        PixelRect target,
        int badgeWidth,
        int badgeHeight,
        PixelRect bounds,
        IReadOnlyList<PixelRect> occupied)
    {
        var centerX = target.X + target.Width / 2;
        var centerY = target.Y + target.Height / 2;
        var candidates = new[]
        {
            new PixelRect(target.X + 2, target.Y + 2, badgeWidth, badgeHeight),
            new PixelRect(target.Right - badgeWidth - 2, target.Y + 2, badgeWidth, badgeHeight),
            new PixelRect(target.X + 2, target.Bottom - badgeHeight - 2, badgeWidth, badgeHeight),
            new PixelRect(target.Right - badgeWidth - 2, target.Bottom - badgeHeight - 2, badgeWidth, badgeHeight),
            new PixelRect(target.X, target.Y - badgeHeight - 2, badgeWidth, badgeHeight),
            new PixelRect(target.X, target.Bottom + 2, badgeWidth, badgeHeight),
            new PixelRect(centerX - badgeWidth / 2, centerY - badgeHeight / 2, badgeWidth, badgeHeight),
        };

        PixelRect? first = null;
        foreach (var candidate in candidates)
        {
            var clamped = Clamp(candidate, bounds);
            first ??= clamped;
            if (!IntersectsAny(clamped, occupied))
            {
                return clamped;
            }
        }

        for (var step = 1; step <= 8; step++)
        {
            var gap = step * 4;
            var extra = new[]
            {
                new PixelRect(target.X, target.Y - badgeHeight - 2 - gap, badgeWidth, badgeHeight),
                new PixelRect(target.X, target.Bottom + 2 + gap, badgeWidth, badgeHeight),
                new PixelRect(target.X - badgeWidth - 2 - gap, target.Y, badgeWidth, badgeHeight),
                new PixelRect(target.Right + 2 + gap, target.Y, badgeWidth, badgeHeight),
            };

            foreach (var candidate in extra)
            {
                var clamped = Clamp(candidate, bounds);
                if (!IntersectsAny(clamped, occupied))
                {
                    return clamped;
                }
            }
        }

        return first!.Value;
    }

    public static bool IntersectsAny(PixelRect candidate, IReadOnlyList<PixelRect> occupied)
    {
        for (var i = 0; i < occupied.Count; i++)
        {
            if (candidate.Intersects(occupied[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static PixelRect Clamp(PixelRect rect, PixelRect bounds)
    {
        var maxX = bounds.Right - rect.Width;
        var maxY = bounds.Bottom - rect.Height;
        var x = maxX < bounds.X ? bounds.X : Math.Clamp(rect.X, bounds.X, maxX);
        var y = maxY < bounds.Y ? bounds.Y : Math.Clamp(rect.Y, bounds.Y, maxY);
        return new PixelRect(x, y, rect.Width, rect.Height);
    }
}
