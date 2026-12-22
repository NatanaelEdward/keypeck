using KeyPeck.Core;

namespace KeyPeck.Core.Tests;

public class HintLabelsTests
{
    [Fact]
    public void Generate_Zero_ReturnsEmpty()
    {
        Assert.Empty(HintLabels.Generate(0));
    }

    [Fact]
    public void Generate_One_ReturnsFirstAlphabetChar()
    {
        Assert.Equal(new[] { "s" }, HintLabels.Generate(1));
    }

    [Fact]
    public void Generate_Fourteen_ReturnsAllSingleChars()
    {
        var labels = HintLabels.Generate(14);
        Assert.Equal(14, labels.Count);
        Assert.All(labels, label => Assert.Single(label));
        Assert.Equal(HintLabels.Alphabet.Select(c => c.ToString()), labels);
    }

    [Fact]
    public void Generate_Fifteen_ReturnsTwoCharLabelsStartingSsSa()
    {
        var labels = HintLabels.Generate(15);
        Assert.Equal(15, labels.Count);
        Assert.All(labels, label => Assert.Equal(2, label.Length));
        Assert.Equal("ss", labels[0]);
        Assert.Equal("sa", labels[1]);
    }

    [Fact]
    public void Generate_196_ReturnsAllTwoCharLabels()
    {
        var labels = HintLabels.Generate(196);
        Assert.Equal(196, labels.Count);
        Assert.All(labels, label => Assert.Equal(2, label.Length));
        Assert.Equal(196, labels.Distinct().Count());
    }

    [Fact]
    public void Generate_197_ReturnsAllThreeCharLabels()
    {
        var labels = HintLabels.Generate(197);
        Assert.Equal(197, labels.Count);
        Assert.All(labels, label => Assert.Equal(3, label.Length));
        Assert.Equal(197, labels.Distinct().Count());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(196)]
    [InlineData(197)]
    [InlineData(600)]
    public void Generate_LengthIsMinimalBase14Power(int count)
    {
        var labels = HintLabels.Generate(count);
        var expectedLength = 1;
        var capacity = HintLabels.Alphabet.Length;
        while (capacity < count)
        {
            expectedLength++;
            capacity *= HintLabels.Alphabet.Length;
        }

        Assert.All(labels, label => Assert.Equal(expectedLength, label.Length));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(15)]
    [InlineData(196)]
    [InlineData(197)]
    [InlineData(600)]
    public void Generate_AllLabelsUniqueAndUseOnlyAlphabet(int count)
    {
        var labels = HintLabels.Generate(count);
        Assert.Equal(count, labels.Distinct().Count());
        Assert.All(labels, label => Assert.All(label, c => Assert.Contains(c, HintLabels.Alphabet)));
    }

    [Fact]
    public void Generate_NegativeCount_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HintLabels.Generate(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HintLabels.Generate(int.MaxValue));
    }
}
