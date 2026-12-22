using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class BadgePlacerTests
{
    private static readonly PixelRect Bounds = new(0, 0, 1000, 1000);
    private static readonly PixelRect Target = new(100, 100, 200, 50);
    private const int BadgeW = 30;
    private const int BadgeH = 20;

    private static PixelRect Badge(int x, int y) => new(x, y, BadgeW, BadgeH);

    [Fact]
    public void Place_NoOccupied_ReturnsTopLeftInside()
    {
        var result = BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, Array.Empty<PixelRect>());
        Assert.Equal(Badge(102, 102), result);
    }

    [Fact]
    public void Place_TopLeftOccupied_MovesToTopRight()
    {
        var occupied = new[] { Badge(102, 102) };
        Assert.Equal(Badge(268, 102), BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));
    }

    [Fact]
    public void Place_TopCornersOccupied_MovesToBottomLeft()
    {
        var occupied = new[] { Badge(102, 102), Badge(268, 102) };
        Assert.Equal(Badge(102, 128), BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));
    }

    [Fact]
    public void Place_AllCornersOccupied_MovesToBottomRight()
    {
        var occupied = new[] { Badge(102, 102), Badge(268, 102), Badge(102, 128) };
        Assert.Equal(Badge(268, 128), BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));
    }

    [Fact]
    public void Place_AllInsidePositionsOccupied_MovesAboveThenBelowThenCenter()
    {
        var occupied = new List<PixelRect>
        {
            Badge(102, 102),
            Badge(268, 102),
            Badge(102, 128),
            Badge(268, 128),
        };

        var above = Badge(100, 78);
        Assert.Equal(above, BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));

        occupied.Add(above);
        var below = Badge(100, 152);
        Assert.Equal(below, BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));

        occupied.Add(below);
        var center = Badge(185, 115);
        Assert.Equal(center, BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));
    }

    [Fact]
    public void Place_EveryCandidateOccupied_FallsBackToClampedTopLeft()
    {
        var occupied = new[] { Bounds };
        var result = BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied);
        Assert.Equal(Badge(102, 102), result);
    }

    [Fact]
    public void Place_AllFixedCandidatesOccupied_UsesOutwardSearch()
    {
        var occupied = new List<PixelRect>
        {
            Badge(102, 102),
            Badge(268, 102),
            Badge(102, 128),
            Badge(268, 128),
            Badge(100, 78),
            Badge(100, 152),
            Badge(185, 115),
        };

        var result = BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied);
        Assert.False(BadgePlacer.IntersectsAny(result, occupied));
        Assert.True(result.X >= Bounds.X && result.Y >= Bounds.Y && result.Right <= Bounds.Right && result.Bottom <= Bounds.Bottom);
    }

    [Fact]
    public void Place_TargetAtBottomRight_StaysFullyInsideBounds()
    {
        var bounds = new PixelRect(0, 0, 500, 500);
        var target = new PixelRect(480, 490, 20, 10);
        var result = BadgePlacer.Place(target, BadgeW, BadgeH, bounds, Array.Empty<PixelRect>());

        Assert.InRange(result.X, bounds.X, bounds.Right - BadgeW);
        Assert.InRange(result.Y, bounds.Y, bounds.Bottom - BadgeH);
        Assert.True(result.X >= bounds.X && result.Y >= bounds.Y && result.Right <= bounds.Right && result.Bottom <= bounds.Bottom);
    }

    [Fact]
    public void Place_NegativeOriginBounds_StaysInside()
    {
        var bounds = new PixelRect(-1920, 0, 1920, 1080);
        var target = new PixelRect(-1920, 0, 80, 30);
        var result = BadgePlacer.Place(target, BadgeW, BadgeH, bounds, Array.Empty<PixelRect>());

        Assert.Equal(Badge(-1918, 2), result);
        Assert.True(result.X >= bounds.X && result.Y >= bounds.Y && result.Right <= bounds.Right && result.Bottom <= bounds.Bottom);
    }

    [Fact]
    public void IntersectsAny_UsesHalfOpenRectangles()
    {
        var touching = new[] { new PixelRect(10, 0, 10, 10) };
        Assert.False(BadgePlacer.IntersectsAny(new PixelRect(0, 0, 10, 10), touching));
        Assert.True(BadgePlacer.IntersectsAny(new PixelRect(9, 0, 10, 10), touching));
        Assert.True(BadgePlacer.IntersectsAny(new PixelRect(10, 9, 10, 10), touching));
        Assert.False(BadgePlacer.IntersectsAny(new PixelRect(0, 10, 10, 10), touching));
        Assert.False(BadgePlacer.IntersectsAny(new PixelRect(20, 0, 10, 10), touching));
    }

    [Fact]
    public void Place_WithMultipleOccupied_ChoosesFirstFreeCandidate()
    {
        var occupied = new[]
        {
            Badge(102, 102),
            Badge(268, 102),
            Badge(500, 500),
        };
        Assert.Equal(Badge(102, 128), BadgePlacer.Place(Target, BadgeW, BadgeH, Bounds, occupied));
    }
}
