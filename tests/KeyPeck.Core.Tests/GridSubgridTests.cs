using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class GridSubgridTests
{
    [Fact]
    public void SubgridConstants_AreThreeByThreeWithCollisionFreeAlphabet()
    {
        Assert.Equal(3, GridLayout.SubgridRows);
        Assert.Equal(3, GridLayout.SubgridCols);
        Assert.Equal("sadfewcpg", GridLayout.SubgridAlphabet);
        Assert.Equal(9, GridLayout.SubgridAlphabet.Length);
        Assert.Equal(9, GridLayout.SubgridAlphabet.Distinct().Count());
        foreach (var reserved in new[] { 'h', 'j', 'k', 'l', 'r', 'm' })
        {
            Assert.DoesNotContain(reserved, GridLayout.SubgridAlphabet);
        }
    }

    [Fact]
    public void CreateSubgrid_ReturnsNineRowMajorCellsWithAlphabetLabels()
    {
        var cells = GridLayout.CreateSubgrid(new PixelRect(100, 200, 300, 150));

        Assert.Equal(9, cells.Count);
        Assert.Equal("sadfewcpg", string.Concat(cells.Select(c => c.Label)));
        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var cell = cells[(row * 3) + col];
                Assert.Equal(col, cell.Column);
                Assert.Equal(row, cell.Row);
                Assert.Equal(GridLayout.SubgridAlphabet[(row * 3) + col].ToString(), cell.Label);
            }
        }
    }

    [Fact]
    public void CreateSubgrid_TilesCellWithoutGapsOrOverlapsUsingExactDivision()
    {
        var bounds = new PixelRect(10, 20, 100, 77);
        var cells = GridLayout.CreateSubgrid(bounds);
        var byPosition = cells.ToDictionary(c => (c.Column, c.Row));

        Assert.Equal(bounds.X, byPosition[(0, 0)].Bounds.X);
        Assert.Equal(bounds.Y, byPosition[(0, 0)].Bounds.Y);
        Assert.Equal(bounds.Right, byPosition[(2, 0)].Bounds.Right);
        Assert.Equal(bounds.Bottom, byPosition[(0, 2)].Bounds.Bottom);
        Assert.Equal(new[] { 33, 33, 34 }, Enumerable.Range(0, 3).Select(c => byPosition[(c, 0)].Bounds.Width));
        Assert.Equal(new[] { 25, 26, 26 }, Enumerable.Range(0, 3).Select(r => byPosition[(0, r)].Bounds.Height));

        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var cell = byPosition[(col, row)].Bounds;
                Assert.True(cell.Width > 0 && cell.Height > 0);
                if (col + 1 < 3)
                {
                    Assert.Equal(cell.Right, byPosition[(col + 1, row)].Bounds.X);
                }

                if (row + 1 < 3)
                {
                    Assert.Equal(cell.Bottom, byPosition[(col, row + 1)].Bounds.Y);
                }
            }
        }
    }

    [Fact]
    public void CreateSubgrid_NegativeOrigin_Works()
    {
        var bounds = new PixelRect(-100, -70, 31, 23);
        var cells = GridLayout.CreateSubgrid(bounds);
        var byPosition = cells.ToDictionary(c => (c.Column, c.Row));

        Assert.Equal(9, cells.Count);
        Assert.Equal(-100, byPosition[(0, 0)].Bounds.X);
        Assert.Equal(-70, byPosition[(0, 0)].Bounds.Y);
        Assert.Equal(bounds.Right, cells.Max(c => c.Bounds.Right));
        Assert.Equal(bounds.Bottom, cells.Max(c => c.Bounds.Bottom));
        Assert.All(cells, cell =>
        {
            Assert.True(cell.Bounds.Width > 0);
            Assert.True(cell.Bounds.Height > 0);
        });

        for (var row = 0; row < 3; row++)
        {
            for (var col = 0; col < 3; col++)
            {
                var cell = byPosition[(col, row)].Bounds;
                if (col + 1 < 3)
                {
                    Assert.Equal(cell.Right, byPosition[(col + 1, row)].Bounds.X);
                }

                if (row + 1 < 3)
                {
                    Assert.Equal(cell.Bottom, byPosition[(col, row + 1)].Bounds.Y);
                }
            }
        }
    }

    [Fact]
    public void CreateSubgrid_InvalidBounds_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.CreateSubgrid(new PixelRect(0, 0, 0, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.CreateSubgrid(new PixelRect(0, 0, 10, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.CreateSubgrid(new PixelRect(0, 0, -1, 10)));
        Assert.Throws<ArgumentOutOfRangeException>(() => GridLayout.CreateSubgrid(new PixelRect(0, 0, 10, -5)));
    }

    [Theory]
    [InlineData(10, 20, 11, 7, 15, 23)]
    [InlineData(10, 20, 10, 6, 15, 23)]
    [InlineData(10, 20, 11, 6, 15, 23)]
    [InlineData(10, 20, 10, 7, 15, 23)]
    [InlineData(-11, -7, 11, 7, -6, -4)]
    [InlineData(-10, -6, 10, 6, -5, -3)]
    public void CenterOf_ReturnsIntegerCenterForOddAndEvenSizes(
        int x,
        int y,
        int width,
        int height,
        int expectedX,
        int expectedY)
    {
        Assert.Equal((expectedX, expectedY), GridLayout.CenterOf(new PixelRect(x, y, width, height)));
    }
}
