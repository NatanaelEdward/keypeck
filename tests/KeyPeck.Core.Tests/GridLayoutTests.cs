using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class GridLayoutTests
{
    [Fact]
    public void Create_1920x1080_Produces187TwoCharCells()
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, 1920, 1080));

        Assert.Equal(187, cells.Count);
        Assert.Equal(17, cells.Max(c => c.Column) + 1);
        Assert.Equal(11, cells.Max(c => c.Row) + 1);
        Assert.All(cells, cell => Assert.Equal(2, cell.Label.Length));
        Assert.Equal(187, cells.Select(c => c.Label).Distinct().Count());
    }

    [Fact]
    public void Create_3840x2160_Produces187Cells()
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, 3840, 2160));
        Assert.Equal(187, cells.Count);
    }

    [Fact]
    public void Create_1280x1024_Produces195Cells()
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, 1280, 1024));
        Assert.Equal(195, cells.Count);
        Assert.Equal(15, cells.Max(c => c.Column) + 1);
        Assert.Equal(13, cells.Max(c => c.Row) + 1);
        Assert.All(cells, cell => Assert.Equal(2, cell.Label.Length));
    }

    [Fact]
    public void Create_300x200_ProducesAtMost196Cells()
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, 300, 200));
        Assert.Equal(187, cells.Count);
        Assert.InRange(cells.Count, 1, 196);
    }

    [Fact]
    public void Create_TilesMonitorWithoutGapsOrOverlaps()
    {
        var bounds = new PixelRect(100, 50, 1920, 1080);
        var cells = GridLayout.Create(bounds);
        var cols = cells.Max(c => c.Column) + 1;
        var rows = cells.Max(c => c.Row) + 1;
        var byPosition = cells.ToDictionary(c => (c.Column, c.Row));

        Assert.Equal(bounds.X, byPosition[(0, 0)].Bounds.X);
        Assert.Equal(bounds.Y, byPosition[(0, 0)].Bounds.Y);
        Assert.Equal(bounds.Right, byPosition[(cols - 1, 0)].Bounds.Right);
        Assert.Equal(bounds.Bottom, byPosition[(0, rows - 1)].Bounds.Bottom);

        for (var row = 0; row < rows; row++)
        {
            for (var col = 0; col < cols; col++)
            {
                var cell = byPosition[(col, row)];
                Assert.True(cell.Bounds.Width > 0);
                Assert.True(cell.Bounds.Height > 0);
                if (col + 1 < cols)
                {
                    Assert.Equal(cell.Bounds.Right, byPosition[(col + 1, row)].Bounds.X);
                }

                if (row + 1 < rows)
                {
                    Assert.Equal(cell.Bounds.Bottom, byPosition[(col, row + 1)].Bounds.Y);
                }
            }
        }

        Assert.Equal(cells.Count, cells.Select(c => (c.Column, c.Row)).Distinct().Count());
    }

    [Fact]
    public void Create_LabelsAreRowMajorFromHintLabels()
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, 1920, 1080));
        var expected = HintLabels.Generate(cells.Count);

        Assert.Equal(expected, cells.Select(c => c.Label));
        Assert.Equal((0, 0), (cells[0].Column, cells[0].Row));
        Assert.Equal((1, 0), (cells[1].Column, cells[1].Row));
        Assert.Equal((0, 1), (cells[17].Column, cells[17].Row));
    }

    [Fact]
    public void Create_NegativeOriginMonitor_Works()
    {
        var bounds = new PixelRect(-1920, 0, 1920, 1080);
        var cells = GridLayout.Create(bounds);

        Assert.Equal(187, cells.Count);
        Assert.Equal(-1920, cells[0].Bounds.X);
        Assert.Equal(0, cells[0].Bounds.Y);
        Assert.Equal(0, cells.Max(c => c.Bounds.Right));
        Assert.Equal(1080, cells.Max(c => c.Bounds.Bottom));
    }

    [Fact]
    public void Create_InvalidBounds_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.Create(new PixelRect(0, 0, 0, 100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.Create(new PixelRect(0, 0, 100, 0)));
    }

    [Theory]
    [InlineData(1, 50)]
    [InlineData(50, 1)]
    [InlineData(2, 2)]
    public void Create_TinyBounds_NeverProducesZeroSizedCells(int width, int height)
    {
        var cells = GridLayout.Create(new PixelRect(0, 0, width, height));
        Assert.InRange(cells.Count, 1, GridLayout.MaxCells);
        Assert.All(cells, cell =>
        {
            Assert.True(cell.Bounds.Width > 0);
            Assert.True(cell.Bounds.Height > 0);
        });
    }

    [Fact]
    public void PixelRect_BasicGeometry()
    {
        var rect = new PixelRect(10, 20, 100, 50);
        Assert.Equal(110, rect.Right);
        Assert.Equal(70, rect.Bottom);
        Assert.True(rect.Contains(10, 20));
        Assert.True(rect.Contains(109, 69));
        Assert.False(rect.Contains(110, 69));
        Assert.False(rect.Contains(109, 70));

        var overlapping = new PixelRect(100, 60, 20, 20);
        var touching = new PixelRect(110, 20, 20, 20);
        Assert.True(rect.Intersects(overlapping));
        Assert.False(rect.Intersects(touching));

        var intersection = rect.Intersect(overlapping);
        Assert.Equal(new PixelRect(100, 60, 10, 10), intersection);
        Assert.Equal(new PixelRect(0, 0, 0, 0), rect.Intersect(touching));
    }

    [Theory]
    [InlineData(NudgeDirection.Left, false, false, 90, 100)]
    [InlineData(NudgeDirection.Right, false, false, 110, 100)]
    [InlineData(NudgeDirection.Up, false, false, 100, 90)]
    [InlineData(NudgeDirection.Down, false, false, 100, 110)]
    [InlineData(NudgeDirection.Left, true, false, 50, 100)]
    [InlineData(NudgeDirection.Right, false, true, 101, 100)]
    [InlineData(NudgeDirection.Down, true, true, 100, 101)]
    public void PointerNudge_MovesByStep(NudgeDirection direction, bool shift, bool alt, int expectedX, int expectedY)
    {
        var bounds = new PixelRect(0, 0, 500, 500);
        Assert.Equal((expectedX, expectedY), PointerNudge.Move(100, 100, direction, shift, alt, bounds));
    }

    [Fact]
    public void PointerNudge_ClampsToBounds()
    {
        var bounds = new PixelRect(10, 20, 100, 80);

        Assert.Equal((10, 25), PointerNudge.Move(15, 25, NudgeDirection.Left, true, false, bounds));
        Assert.Equal((15, 20), PointerNudge.Move(15, 25, NudgeDirection.Up, true, false, bounds));
        Assert.Equal((109, 95), PointerNudge.Move(105, 95, NudgeDirection.Right, true, false, bounds));
        Assert.Equal((105, 99), PointerNudge.Move(105, 95, NudgeDirection.Down, true, false, bounds));
        Assert.Equal((11, 20), PointerNudge.Move(10, 20, NudgeDirection.Right, false, true, bounds));
    }

    [Fact]
    public void Create_NegativeYOrigin_TilesWithoutGaps()
    {
        var bounds = new PixelRect(-1920, -1080, 1920, 1080);
        var cells = GridLayout.Create(bounds);
        var cols = cells.Max(c => c.Column) + 1;
        var rows = cells.Max(c => c.Row) + 1;
        var byPosition = cells.ToDictionary(c => (c.Column, c.Row));

        Assert.Equal(bounds.X, byPosition[(0, 0)].Bounds.X);
        Assert.Equal(bounds.Y, byPosition[(0, 0)].Bounds.Y);
        Assert.Equal(bounds.Right, byPosition[(cols - 1, 0)].Bounds.Right);
        Assert.Equal(bounds.Bottom, byPosition[(0, rows - 1)].Bounds.Bottom);

        for (var row = 0; row < rows; row++)
        {
            for (var col = 0; col < cols; col++)
            {
                var cell = byPosition[(col, row)].Bounds;
                Assert.True(cell.Width > 0 && cell.Height > 0);
                if (col + 1 < cols)
                {
                    Assert.Equal(cell.Right, byPosition[(col + 1, row)].Bounds.X);
                }

                if (row + 1 < rows)
                {
                    Assert.Equal(cell.Bottom, byPosition[(col, row + 1)].Bounds.Y);
                }
            }
        }
    }
}
