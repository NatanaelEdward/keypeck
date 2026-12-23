using System.Globalization;
using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class BadgeScaleParserTests
{
    [Fact]
    public void Constants_MatchSpec()
    {
        Assert.Equal(0.8, BadgeScaleParser.Min);
        Assert.Equal(2.0, BadgeScaleParser.Max);
    }

    [Theory]
    [InlineData("0.8", 0.8)]
    [InlineData("2", 2.0)]
    [InlineData("2.0", 2.0)]
    [InlineData("1.25", 1.25)]
    [InlineData(" 1.5 ", 1.5)]
    [InlineData("1", 1.0)]
    public void TryParse_InvariantValidValues_ReturnsTrue(string text, double expected)
    {
        using var _ = new CultureScope(CultureInfo.InvariantCulture);

        Assert.True(BadgeScaleParser.TryParse(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("1,5", 1.5)]
    [InlineData(" 1,25 ", 1.25)]
    [InlineData("0,8", 0.8)]
    [InlineData("2,0", 2.0)]
    [InlineData("1.5", 1.5)]
    public void TryParse_CommaCulture_AcceptsCurrentAndInvariantDecimals(string text, double expected)
    {
        using var _ = new CultureScope(new CultureInfo("de-DE"));

        Assert.True(BadgeScaleParser.TryParse(text, out var value));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void TryParse_CommaDecimal_RejectedUnderInvariantCulture()
    {
        using var _ = new CultureScope(CultureInfo.InvariantCulture);

        Assert.False(BadgeScaleParser.TryParse("1,5", out var value));
        Assert.Equal(1.0, value);
    }

    [Fact]
    public void TryParse_CommaDecimal_RejectedUnderDotCulture()
    {
        using var _ = new CultureScope(new CultureInfo("en-US"));

        Assert.False(BadgeScaleParser.TryParse("1,5", out var value));
        Assert.Equal(1.0, value);
    }

    [Theory]
    [InlineData("0.79")]
    [InlineData("2.01")]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e10")]
    public void TryParse_InvalidOrOutOfRange_ReturnsFalseWithDefault(string? text)
    {
        using var _ = new CultureScope(CultureInfo.InvariantCulture);

        Assert.False(BadgeScaleParser.TryParse(text, out var value));
        Assert.Equal(1.0, value);
    }

    [Fact]
    public void TryParse_OutOfRangeUnderCommaCulture_ReturnsFalseWithDefault()
    {
        using var _ = new CultureScope(new CultureInfo("de-DE"));

        Assert.False(BadgeScaleParser.TryParse("2,01", out var value));
        Assert.Equal(1.0, value);
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _original = CultureInfo.CurrentCulture;

        public CultureScope(CultureInfo culture)
        {
            CultureInfo.CurrentCulture = culture;
        }

        public void Dispose()
        {
            CultureInfo.CurrentCulture = _original;
        }
    }
}
