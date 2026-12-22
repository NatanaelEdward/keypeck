using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class PixelRectTests
{
    [Fact]
    public void Intersects_EmptyRectInsideOther_ReturnsFalse()
    {
        var other = new PixelRect(-10, -10, 20, 20);
        Assert.False(new PixelRect(0, 0, 0, 0).Intersects(other));
        Assert.False(other.Intersects(new PixelRect(0, 0, 0, 0)));
        Assert.False(new PixelRect(0, 0, -5, 5).Intersects(other));
        Assert.False(other.Intersects(new PixelRect(0, 0, 5, -5)));
    }

    [Fact]
    public void Intersects_NegativeOriginAndTouchingEdges()
    {
        var a = new PixelRect(-100, -50, 100, 50);
        Assert.True(a.Intersects(new PixelRect(-1, -1, 10, 10)));
        Assert.False(a.Intersects(new PixelRect(0, -50, 10, 50)));
        Assert.False(a.Intersects(new PixelRect(-100, 0, 100, 10)));
        Assert.False(a.Intersects(new PixelRect(-200, -50, 100, 50)));
    }

    [Fact]
    public void Contains_NegativeOrigin()
    {
        var rect = new PixelRect(-1920, -1080, 1920, 1080);
        Assert.True(rect.Contains(-1920, -1080));
        Assert.True(rect.Contains(-1, -1));
        Assert.False(rect.Contains(0, -1));
        Assert.False(rect.Contains(-1, 0));
    }
}
